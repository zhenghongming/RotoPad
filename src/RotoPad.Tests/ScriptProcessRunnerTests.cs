using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Scripting;

namespace RotoPad.Tests;

/// <summary>
/// 脚本进程执行器 ScriptProcessRunner 的离线验证。
///
/// 背景：旧实现把「捕获输出」做成同步等待——
///     var stdout = p.StandardOutput.ReadToEnd();
///     var stderr = p.StandardError.ReadToEnd();
///     p.WaitForExit();
/// 由 UI 线程调用时，若脚本同步向本程序窗口发消息（关屏脚本广播 WM_SYSCOMMAND），
/// 会与 UI 线程互等，整个程序假死（中键、托盘全失效）。
/// 这里验证两件事：
///   1) 新实现**不阻塞调用线程**（立即返回 Task，子进程在后台跑完）；
///   2) 新实现**并发读两个流**，大输出不会死锁；而旧的顺序读法必定死锁（根因证明）。
/// </summary>
internal static class ScriptProcessRunnerTests
{
    public static void Run()
    {
        Console.WriteLine("脚本进程执行器（ScriptProcessRunner）:");

   // 1) 参数校验（async 方法的异常封送在 Task 里，需显式等待才会抛出）
        bool threw = false;
        try
        {
            ScriptProcessRunner.RunAsync(null!).GetAwaiter().GetResult();
        }
        catch (ArgumentNullException)
        {
            threw = true;
        }
        EngineSmokeTests.Assert("null 参数抛 ArgumentNullException", threw);

   // 2) 退出码捕获
        var exitRun = ScriptProcessRunner.RunAsync(NewPsi("/c exit 3")).GetAwaiter().GetResult();
        EngineSmokeTests.AssertEq("退出码捕获", exitRun.ExitCode, 3);

   // 3) 基础输出捕获
        var echoRun = ScriptProcessRunner.RunAsync(NewPsi("/c echo hello")).GetAwaiter().GetResult();
        EngineSmokeTests.Assert("标准输出捕获", echoRun.StdOut.Trim() == "hello", echoRun.StdOut.Trim());
        EngineSmokeTests.AssertEq("无错误时 StdErr 为空", echoRun.StdErr.Trim(), string.Empty);

   // 4) 不阻塞调用线程契约：子进程约 1 秒，调用方必须立刻拿到未完成的 Task
        var sw = Stopwatch.StartNew();
        var slowTask = ScriptProcessRunner.RunAsync(NewPsi("/c ping -n 2 127.0.0.1 >nul"));
        long callMs = sw.ElapsedMilliseconds;
        bool completedInstantly = slowTask.IsCompleted;
        EngineSmokeTests.Assert("调用方不被阻塞（立即返回未完成的 Task）", !completedInstantly && callMs < 400,
            $"耗时 {callMs}ms, IsCompleted={completedInstantly}");
        slowTask.GetAwaiter().GetResult();
        EngineSmokeTests.Assert("后台等待仍能正常结束", slowTask.IsCompletedSuccessfully);

   // 5) 大输出（stdout + stderr 各约 200KB）不死锁 —— 这是并发读的关键验证
        string bigCmd = WriteTempCmd("big",
            "@echo off\r\n" +
            "for /L %%i in (1,1,4000) do echo OOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOOO\r\n" +
            "for /L %%i in (1,1,4000) do echo EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE 1>&2\r\n");

        var bigTask = ScriptProcessRunner.RunAsync(NewPsi("/c \"" + bigCmd + "\""));
        bool bigDone = bigTask.Wait(30000);
        EngineSmokeTests.Assert("大输出双流不死锁（30s 内完成）", bigDone);
        if (bigDone)
        {
            var big = bigTask.Result;
            EngineSmokeTests.Assert("stdout 完整捕获（>200KB）", big.StdOut.Length > 200_000, $"len={big.StdOut.Length}");
            EngineSmokeTests.Assert("stderr 完整捕获（>200KB）", big.StdErr.Length > 200_000, $"len={big.StdErr.Length}");
            EngineSmokeTests.Assert("stdout 内容正确", big.StdOut.Contains("OOOO"));
            EngineSmokeTests.Assert("stderr 内容正确", big.StdErr.Contains("EEEE"));
        }

   // 6) 根因证明：同样的大输出脚本，旧的"先读完 stdout 再读 stderr"写法必定死锁
        EngineSmokeTests.Assert("根因证明：旧的顺序读法在同脚本上死锁", LegacySequentialReadDeadlocks(bigCmd, 5000));

        try { File.Delete(bigCmd); } catch { /* 忽略 */ }
    }

    private static ProcessStartInfo NewPsi(string arguments) => new("cmd.exe", arguments)
    {
        UseShellExecute = false,
        CreateNoWindow = true
    };

    private static string WriteTempCmd(string tag, string content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"rotopad_runner_{tag}_{Guid.NewGuid():N}.cmd");
   // 纯 ASCII + 显式 CRLF：cmd.exe 的批处理解析器要求 CRLF（详见项目环境坑三）。
        File.WriteAllText(path, content, Encoding.ASCII);
        return path;
    }

   /// <summary>
   /// 复刻旧实现（顺序读 stdout 再读 stderr）。返回 true 表示在超时内**没有**完成（即死锁）。
   /// 子进程写 stderr 超过管道缓冲区（约 4KB）后阻塞，而父线程仍卡在读 stdout 上 → 互等。
   /// </summary>
    private static bool LegacySequentialReadDeadlocks(string cmdFile, int timeoutMs)
    {
        Process? child = null;
        using var done = new ManualResetEventSlim(false);

        var t = new Thread(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmdFile + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                child = Process.Start(psi);
                if (child is null)
                {
                    done.Set();
                    return;
                }

                _ = child.StandardOutput.ReadToEnd(); // 先把 stdout 读完
                _ = child.StandardError.ReadToEnd();   // 再读 stderr ← 死锁点
                child.WaitForExit();
            }
            catch
            {
   // 忽略
            }
            finally
            {
                done.Set();
            }
        })
        { IsBackground = true };

        t.Start();
        bool finished = done.Wait(timeoutMs);
        if (!finished)
        {
            try { child?.Kill(true); } catch { /* 忽略 */ }
        }

        return !finished;
    }
}
