using System.Diagnostics;

namespace RotoPad.Core.Scripting;

/// <summary>脚本进程执行结果。</summary>
public sealed class ScriptRunResult
{
    public string StdOut { get; init; } = string.Empty;

    public string StdErr { get; init; } = string.Empty;

    public int ExitCode { get; init; }
}

/// <summary>
/// 脚本进程执行器。
///
/// 【为什么不能用同步 ReadToEnd / WaitForExit】
/// 旧实现把「捕获输出」的等待做在**调用线程**上：
///     var p = Process.Start(psi);
///     var stdout = p.StandardOutput.ReadToEnd();   // ← 阻塞调用线程
///     var stderr = p.StandardError.ReadToEnd();
///     p.WaitForExit();
/// 由此产生两个致命问题：
///
/// 1) **整程序假死（用户实测根因）**。该分支由 UI 线程调用时，UI 线程阻塞在"等子进程退出"。
///    若脚本同步向其它窗口发消息——典型如关屏脚本
///    `SendMessage(HWND_BROADCAST /* -1 */, WM_SYSCOMMAND, SC_MONITORPOWER, 2)`——
///    广播要等**所有顶层窗口**处理完才会返回，其中就包含 RotoPad 自己的窗口；
///    而它的 UI 线程正卡在读管道上，永远无法处理该消息 → 双方互等。
///    表现：关屏后唤醒屏幕，中键呼不出面板、托盘右键也无反应（整个消息泵死了）。
///    取消勾选「捕获输出」时不走这条分支，所以现象消失——正是根因所在。
///
/// 2) **管道缓冲区写满死锁**。先读完 stdout 再读 stderr，若子进程往 stderr 写入超过管道
///    缓冲区（约 4KB），它会阻塞等待父进程读取，而父进程还在等 stdout 结束 → 同样互等。
///    读两个流必须**并发**。
///
/// 因此：凡需捕获输出的地方一律走本类，调用方 `await` 即可，绝不阻塞调用线程。
/// 注意：调用方必须已设置 psi.UseShellExecute = false（重定向的前提）。
/// </summary>
public static class ScriptProcessRunner
{
   /// <summary>
   /// 异步启动进程并捕获标准输出 / 标准错误 / 退出码。
   /// 全程 await，调用线程在任何时刻都不会被阻塞。
   /// 传入 <paramref name="ct"/> 后，取消（紧急停止）时会结束整个子进程树——
   /// 否则脚本 pause、等待输入或死循环时这一步会永远等不到退出。
   /// </summary>
    public static async Task<ScriptRunResult> RunAsync(
        ProcessStartInfo psi, CancellationToken ct = default, Action? onProcessExited = null)
    {
        ArgumentNullException.ThrowIfNull(psi);

   // 重定向要求 UseShellExecute=false；这里强制一次，避免调用方漏设导致运行期抛错。
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;

        using var p = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动进程：" + psi.FileName);

        using var killOnCancel = ct.Register(() =>
        {
            try
            {
                p.Kill(entireProcessTree: true);
            }
            catch
            {
                // 进程已退出 / 无权限：忽略
            }
        });

   // ★ 必须并发读取两个流：顺序 ReadToEnd 会在任一流写满管道缓冲区时死锁。
        Task<string> outTask = p.StandardOutput.ReadToEndAsync();
        Task<string> errTask = p.StandardError.ReadToEndAsync();

        bool notified = false;
        void NotifyProcessExited()
        {
            if (notified) return;
            notified = true;
            try { onProcessExited?.Invoke(); }
            catch { /* 清理回调失败不影响脚本结果 */ }
        }

        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            NotifyProcessExited();

            // 捕获输出仍要等管道 EOF（后台子进程可能继承句柄）；但 onProcessExited
            // 已在 cmd 真正退出后立即执行，临时 .bat 不再被无关的子进程拖住。
            return new ScriptRunResult
            {
                StdOut = await outTask.ConfigureAwait(false),
                StdErr = await errTask.ConfigureAwait(false),
                ExitCode = p.ExitCode
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Kill 是异步完成的；WaitForExitAsync(ct) 抛取消时进程可能还在退出。
            // 删除临时文件前短暂等待真实退出，避免“删除太早→脚本读不到文件/残留”。
            try
            {
                await p.WaitForExitAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch
            {
                // 超时或进程已释放：仍走清理回调，由系统临时目录兜底。
            }

            NotifyProcessExited();
            throw;
        }
        finally
        {
            NotifyProcessExited();
        }
    }
}
