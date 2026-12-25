using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services;

/// <summary>
/// 低级鼠标钩子（WH_MOUSE_LL），侦听鼠标按键按下。
/// 钩子回调在安装的 UI 线程上执行，仅做轻量判断并尽快放行，避免阻塞系统。
/// </summary>
public class LowLevelMouseHook : IMouseHookService, IDisposable
{
    private NativeMethods.LowLevelMouseProc _proc = null!;
    private IntPtr _hookId = IntPtr.Zero;

   /// <summary>
   /// 最近一次钩子回调被调用（任意鼠标事件，含移动与注入事件）的时间戳（Stopwatch ticks）。
   /// 用于宿主的「钩子失效看门狗」：若系统有鼠标输入（光标移动）但长期没回调，
   /// 说明 Windows 因回调超时（冷启动卡顿等）静默卸载了钩子，需要重新安装。
   /// </summary>
    public long LastEventTick { get; private set; }

    public long LastInstallFailTick { get; private set; }

    public event Func<MouseHookEventArgs, bool>? MouseEvent;

    public void Start()
    {
        if (_hookId != IntPtr.Zero)
        {
            return;
        }

        _proc = HookCallback;
        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule!;
        _hookId = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_MOUSE_LL,
            _proc,
            NativeMethods.GetModuleHandle(module.ModuleName!),
            0);
        if (_hookId == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            LastInstallFailTick = Stopwatch.GetTimestamp();
            Logger.Warn($"鼠标钩子安装失败（SetWindowsHookEx 错误 {err}），鼠标手势/轮盘暂不可用");
            return;
        }

   // 从安装时刻起算存活；否则首次看门狗检查会把「还没动过鼠标」误判成钩子失效
        LastEventTick = Stopwatch.GetTimestamp();
    }

    public void Stop()
    {
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
        if (nCode >= 0)
        {
            LastEventTick = Stopwatch.GetTimestamp();
            var msll = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

   // 忽略由本程序通过 SendInput 注入的事件（如“短按重放”）。否则注入的
   // down/up 会被再次捕获 → 再次重放 → 无限循环，且会不断重置 200ms 按住计时器，
   // 导致之后真实长按再也弹不出面板。flags 非零即表示注入事件（0x01/0x02）。
            MouseButton? button = (int)wParam switch
            {
                NativeMethods.WM_LBUTTONDOWN => MouseButton.Left,
                NativeMethods.WM_RBUTTONDOWN => MouseButton.Right,
                NativeMethods.WM_MBUTTONDOWN => MouseButton.Middle,
                NativeMethods.WM_LBUTTONUP => MouseButton.Left,
                NativeMethods.WM_RBUTTONUP => MouseButton.Right,
                NativeMethods.WM_MBUTTONUP => MouseButton.Middle,
                NativeMethods.WM_XBUTTONDOWN or NativeMethods.WM_XBUTTONUP =>
                    ((msll.mouseData >> 16) & 0xFFFF) == 1 ? MouseButton.X1 : MouseButton.X2,
                _ => null
            };

   // 仅忽略“本程序自己的重放”（注入事件且带 ROTOPAD_REPLAY_MAGIC 标记）。
   // 驱动/宏软件注入的侧键事件（WM_XBUTTON*，带 LLMHF_INJECTED 但无 magic）必须正常处理，
   // 否则侧键手势会被误判为注入而完全失效（表现为：系统/浏览器能收到 X 键，
   // 但 RotoPad 不触发手势）。带 magic 的重放被忽略可避免“重放→再捕获→再重放”死循环。
            bool isOwnReplay = msll.flags != 0 && msll.dwExtraInfo == NativeMethods.ROTOPAD_REPLAY_MAGIC;
            if (isOwnReplay)
            {
                return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            if (button is not null)
            {
                bool isDown = (int)wParam is
                    NativeMethods.WM_LBUTTONDOWN or
                    NativeMethods.WM_RBUTTONDOWN or
                    NativeMethods.WM_MBUTTONDOWN or
                    NativeMethods.WM_XBUTTONDOWN;

                var args = new MouseHookEventArgs
                {
                    Button = button.Value,
                    Point = new Point(msll.pt.x, msll.pt.y),
                    IsDown = isDown
                };

                bool suppress = MouseEvent?.Invoke(args) ?? false;
                if (suppress)
                {
                    return new IntPtr(1); // 吞掉事件，其它程序不响应
                }
            }
        }
        }
        catch (Exception ex)
        {
   // 回调中绝不能让异常外泄，否则 Windows 会卸载低级钩子，导致后续所有鼠标事件失效。
            Logger.Error(ex, "鼠标钩子回调异常（已忽略，钩子保持有效）");
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}
