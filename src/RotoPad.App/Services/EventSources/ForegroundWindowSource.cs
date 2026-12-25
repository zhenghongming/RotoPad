using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 前台窗口变化事件源（设计文档 §23.7 / ）：用 Win32 <c>SetWinEventHook</c> 监听
/// <c>EVENT_SYSTEM_FOREGROUND</c>（前台窗口切换）。使用 <c>WINEVENT_OUTOFCONTEXT</c> 标志：
/// 回调在系统 RPC 线程执行，不依赖本线程消息泵，即使 RotoPad 处于托盘/非活跃态也能收到。
/// 输出：<c>processName</c>（进程名，已去 .exe，便于条件匹配）、<c>windowTitle</c>（窗口标题）、<c>hwnd</c>。
/// 启动失败会被外层 EventTriggerEngine 捕获并降级。
/// </summary>
public sealed class ForegroundWindowSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.ForegroundWindow;

    private IntPtr _hook;
    private WinEventDelegate? _proc;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private const uint EVENT_SYSTEM_FOREGROUND = 3;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    public override void Start()
    {
        try
        {
            _proc = OnWinEvent;
            _hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            if (_hook == IntPtr.Zero)
            {
                Logger.Warn("ForegroundWindowSource：SetWinEventHook 返回 0（可能无权限或被拦截）");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "ForegroundWindowSource 启动失败");
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
   // 仅关心窗口对象本身（OBJID_WINDOW == 0），忽略子元素/客户区事件。
        if (idObject != 0 || idChild != 0) return;

        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            string processName = string.Empty;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                processName = p.ProcessName;
            }
            catch { /* 进程已退出或无权限读取 */ }

            string title = GetWindowTitle(hwnd);

            Raise(ctx =>
            {
                ctx.Output["processName"] = processName;
                ctx.Output["windowTitle"] = title;
                ctx.Output["hwnd"] = ((long)hwnd).ToString();
            });
        }
        catch
        {
   // 单个事件解析失败不影响监听
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        try
        {
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return string.Empty;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    public override void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_hook); }
            catch { /* ignore */ }
            _hook = IntPtr.Zero;
        }

        _proc = null;
        base.Dispose();
    }
}
