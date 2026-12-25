using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Modules;

namespace RotoPad.Tests;

/// <summary>
/// 进程级 C# 脚本宿主回归：协议往返、变量/日志回传，以及同步死循环能被取消杀掉。
/// </summary>
public static class ScriptWorkerRegressionTests
{
    public static async Task Run()
    {
        Console.WriteLine("C# 脚本宿主回归:");
        EngineSmokeTests.Assert("脚本宿主：默认引用包含 globals 所在的 RotoPad 程序集",
            RoslynScriptHelper.DefaultReferenceNames.Contains("RotoPad"));
        string host = Path.Combine(AppContext.BaseDirectory, "RotoPad.exe");
        if (!File.Exists(host))
        {
            EngineSmokeTests.Assert("脚本宿主：测试输出中存在 RotoPad.exe", false, host);
            return;
        }

        var vars = new Dictionary<string, object?> { ["a"] = 2, ["b"] = 3 };
        var logs = new List<string>();
        var (result, error) = await CSharpScriptWorker.InvokeAsync(
            host,
            "Vars[\"sum\"] = (int)Vars[\"a\"] + (int)Vars[\"b\"]; Log(\"hi-worker\"); return Vars[\"sum\"];",
            vars, null, logs.Add, IntPtr.Zero, null, CancellationToken.None);
        EngineSmokeTests.Assert("脚本宿主：返回值和错误传播",
            error is null && result is int i && i == 5, $"result={result}, error={error}");
        EngineSmokeTests.Assert("脚本宿主：Vars 写回父进程",
            vars.TryGetValue("sum", out var sum) && sum is int s && s == 5);
        EngineSmokeTests.Assert("脚本宿主：日志回放", logs.Count == 1 && logs[0] == "hi-worker",
            string.Join("|", logs));

        using var cts = new CancellationTokenSource(600);
        var sw = Stopwatch.StartNew();
        bool canceled = false;
        try
        {
            await CSharpScriptWorker.InvokeAsync(
                host, "while (true) { }", new Dictionary<string, object?>(), null, null,
                IntPtr.Zero, null, cts.Token);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        sw.Stop();
        EngineSmokeTests.Assert("脚本宿主：同步死循环可被取消并结束",
            canceled && sw.ElapsedMilliseconds < 4000, $"canceled={canceled}, elapsed={sw.ElapsedMilliseconds}ms");
    }
}
