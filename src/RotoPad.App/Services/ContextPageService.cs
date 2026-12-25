using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 上下文动作页服务：用 Win32 <c>SetWinEventHook</c> 监听前台窗口切换
/// （<c>EVENT_SYSTEM_FOREGROUND</c>），同时用低频率定时器轮询光标下的窗口
/// （<c>GetCursorPos</c> + <c>WindowFromPoint</c>），两者均提取进程名后与
/// <see cref="ContextPageRule"/> 匹配，命中则触发 <see cref="ContextChanged"/>
/// （携带目标分组名，null=默认分组）。
/// 这样即使目标进程窗口未获得焦点、仅是鼠标悬停其上，也能即时切换上下文页。
/// 与 ForegroundWindowSource（事件触发用）相互独立、互不干扰，可共存。
/// </summary>
public sealed class ContextPageService : IDisposable
{
    private readonly List<ContextPageRule> _rules = new();
    private IntPtr _hook;
    private WinEventDelegate? _proc;
    private System.Threading.Timer? _hoverTimer;
    private uint _lastHoverPid;
    private readonly string _ownProcessName = string.Empty;
    private bool _disposed;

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
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const uint EVENT_SYSTEM_FOREGROUND = 3;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

   /// <summary>上下文变化：携带应切换到的分组名（null=默认分组）。</summary>
    public event EventHandler<string?>? ContextChanged;

   /// <summary>当前前台进程名（供面板显示上下文提示用）。</summary>
    public string? CurrentProcessName { get; private set; }

    public ContextPageService()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            _ownProcessName = self.ProcessName;
        }
        catch
        {
            _ownProcessName = string.Empty;
        }
    }

   /// <summary>用配置中的规则初始化（运行时可多次调用以热更新）。</summary>
    public void SetRules(IEnumerable<ContextPageRule> rules)
    {
        _rules.Clear();
        _rules.AddRange(rules);
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        try
        {
            _proc = OnWinEvent;
            _hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            if (_hook == IntPtr.Zero)
            {
                Logger.Warn("ContextPageService：SetWinEventHook 返回 0（可能无权限或被拦截）");
            }

   // 悬停检测：每 250ms 轮询一次光标下的窗口，鼠标移到目标进程窗口即切换上下文。
            _hoverTimer ??= new System.Threading.Timer(_ => PollHover(), null, 250, 250);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "ContextPageService 启动失败");
        }
    }

   /// <summary>
   /// 后台轮询：取光标下窗口的进程名；与当前上下文进程不同（且非本程序窗口）时切换。
   /// 在 ThreadPool 线程执行，仅更新状态与触发事件，UI 操作由订阅方封送到 UI 线程。
   /// </summary>
    private void PollHover()
    {
        if (_disposed) return;
        try
        {
            if (!GetCursorPos(out POINT pt)) return;
            IntPtr hwnd = WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero) return;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _lastHoverPid) return; // 同一窗口/进程，无需重复检测
            _lastHoverPid = pid;

            string processName;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                processName = p.ProcessName;
            }
            catch
            {
                return; // 进程已退出或无权限读取
            }

   // 悬停在本程序面板/窗口上时不切换，保持当前上下文。
            if (string.Equals(processName, _ownProcessName, StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(processName, CurrentProcessName, StringComparison.OrdinalIgnoreCase))
                return; // 与上一次上下文进程相同

            CurrentProcessName = processName;
            string? group = ContextPageMatcher.Match(processName, _rules);
            ContextChanged?.Invoke(this, group);
        }
        catch
        {
   // 单次轮询失败不影响后续
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
   // 仅关心窗口对象本身（OBJID_WINDOW == 0）。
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

            if (string.Equals(processName, CurrentProcessName, StringComparison.OrdinalIgnoreCase))
                return; // 同一进程内窗口切换，无需重复切换

            CurrentProcessName = processName;
            string? group = ContextPageMatcher.Match(processName, _rules);
            ContextChanged?.Invoke(this, group);
        }
        catch
        {
   // 单个事件解析失败不影响监听
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hoverTimer?.Dispose();
        _hoverTimer = null;
        if (_hook != IntPtr.Zero)
        {
            try { UnhookWinEvent(_hook); }
            catch { /* ignore */ }
            _hook = IntPtr.Zero;
        }
        _proc = null;
        ContextChanged = null;
    }
}
