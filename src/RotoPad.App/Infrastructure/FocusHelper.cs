using System;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 焦点助手：把指定窗口可靠地设为前台并聚焦，使随后发送的按键 / 文本落到正确的程序。
///
/// 关键点（之前版本在记事本等程序中失效的根因）：
/// 1) SetForegroundWindow 从“非前台进程”调用会被系统前台锁拦截（仅闪烁任务栏），
///    必须把【本线程】附加到【当前前台线程】的输入队列，而非相反方向；
/// 2) 前台锁超时（SPI_GETFOREGROUNDLOCKTIMEOUT）也会阻止置前，必要时临时置 0 再还原；
/// 3) 置前后需轮询验证前台窗口确实切换过来，避免“刚发完键目标还没拿到焦点”的竞态。
///
/// 注意：若面板本身是非激活窗口（WS_EX_NOACTIVATE），目标程序本来就没丢焦点，
/// 此处的 early-return 会直接命中，几乎不触发下面的“三板斧”，因此最稳定。
/// </summary>
internal static class FocusHelper
{
    public static bool TrySetForeground(IntPtr hwnd, int timeoutMs = 300)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

   // 目标**已经**是前台窗口时，什么都不做。
   // 旧代码在这里调 SetFocus(顶层窗口)：Chrome/Edge 收到顶层窗口的 SetFocus 后会把键盘焦点
   // 挪到地址栏 —— 于是「在网页里选中文字 → 按热键跑动作」取到的始终是地址栏 URL。
   // 窗口既然已是前台，真正的键盘焦点本来就在正确的子控件上（网页正文），不能动它。
        if (NativeMethods.GetForegroundWindow() == hwnd)
        {
            return true;
        }

   // 1) 关闭前台锁超时（系统级设置，操作结束后立即还原）。
        bool lockSaved = false;
        int prevLock = 0;
        if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETFOREGROUNDLOCKTIMEOUT, 0, ref prevLock, 0))
        {
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETFOREGROUNDLOCKTIMEOUT, 0, IntPtr.Zero, NativeMethods.SPIF_SENDCHANGE);
            lockSaved = true;
        }

   // 2) 把本线程附加到“当前前台线程”的输入队列，使接下来的 SetForegroundWindow
   //    被视为来自前台线程，从而绕过前台锁。
        IntPtr fg = NativeMethods.GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;
        uint curThread = NativeMethods.GetCurrentThreadId();
        bool attached = false;
        if (fgThread != 0 && fgThread != curThread)
        {
            attached = NativeMethods.AttachThreadInput(fgThread, curThread, true);
        }

        bool result = false;
        try
        {
            if (NativeMethods.IsIconic(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            }

            NativeMethods.SetForegroundWindow(hwnd);
            NativeMethods.SetFocus(hwnd);

   // 3) 轮询验证前台确实切换过来（最多 ~timeoutMs）。
            int waited = 0;
            while (waited < timeoutMs && NativeMethods.GetForegroundWindow() != hwnd)
            {
                System.Threading.Thread.Sleep(20);
                waited += 20;
                NativeMethods.SetForegroundWindow(hwnd);
                NativeMethods.SetFocus(hwnd);
            }

            result = NativeMethods.GetForegroundWindow() == hwnd;
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(fgThread, curThread, false);
            }

            if (lockSaved)
            {
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETFOREGROUNDLOCKTIMEOUT, 0, (IntPtr)prevLock, NativeMethods.SPIF_SENDCHANGE);
            }
        }

        return result;
    }
}
