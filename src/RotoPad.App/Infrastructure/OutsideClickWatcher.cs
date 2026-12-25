using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 浮层「点击外部关闭」兜底监听。
///
/// 背景：<c>PathListPopupWindow</c> / <c>TextListPopupWindow</c> 原先只依赖
/// <c>Window.Deactivated</c> 来关闭。但若浮层是从非激活窗口（轮盘菜单 / 动作面板，经全局鼠标钩子触发）
/// 呼出的，<c>Show()/Activate()</c> 可能被 Windows 前台锁拦截（程序刚启动、尚未取得前台权限时最明显）：
/// 此时浮层可见（Topmost）但从未处于激活态，用户点击外部不会产生 Deactivated，表现为
/// “第一次点外面不消失，先点一下界面内部再点外面才消失，之后再触发又正常”。
///
/// 做法：浮层显示期间临时挂一个 WH_MOUSE_LL 低级鼠标钩子，任意鼠标按下点落在窗口矩形之外时
/// 回调通知浮层取消；始终 CallNextHookEx 放行，不吞点击，目标窗口照常响应。
/// 安装/卸载均在 UI 线程完成，与浮层生命周期一致。
/// </summary>
internal sealed class OutsideClickWatcher : IDisposable
{
    private readonly Window _window;
    private readonly Action _onOutsideClick;
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private readonly IntPtr _hwnd;
    private IntPtr _hookId;
    private bool _disposed;
    private bool _signaled;

    private OutsideClickWatcher(Window window, Action onOutsideClick, IntPtr hwnd)
    {
        _window = window;
        _onOutsideClick = onOutsideClick;
        _hwnd = hwnd;
        _proc = HookCallback;
    }

   /// <summary>在浮层 Show 之后调用；安装失败返回 null（不影响浮层本身与 Deactivated 兜底）。</summary>
    public static OutsideClickWatcher? Attach(Window window, Action onOutsideClick)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            var watcher = new OutsideClickWatcher(window, onOutsideClick, hwnd);
            watcher.Install();
            return watcher._hookId != IntPtr.Zero ? watcher : null;
        }
        catch (Exception ex)
        {
            Logger.Warn($"浮层外部点击监听安装失败：{ex.Message}");
            return null;
        }
    }

    private void Install()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var module = process.MainModule;
        _hookId = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_MOUSE_LL,
            _proc,
            NativeMethods.GetModuleHandle(module?.ModuleName),
            0);
        if (_hookId == IntPtr.Zero)
        {
            Logger.Warn($"浮层外部点击监听安装失败（SetWindowsHookEx 错误 {Marshal.GetLastWin32Error()}），仅保留失焦关闭");
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_disposed && !_signaled)
        {
            try
            {
                int msg = wParam.ToInt32();
                bool isButtonDown = msg is
                    NativeMethods.WM_LBUTTONDOWN or
                    NativeMethods.WM_RBUTTONDOWN or
                    NativeMethods.WM_MBUTTONDOWN or
                    NativeMethods.WM_XBUTTONDOWN;

                if (isButtonDown)
                {
                    var msll = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    if (!IsInsideWindow(msll.pt))
                    {
                        _signaled = true;
                        _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        {
                            if (!_disposed)
                            {
                                _onOutsideClick();
                            }
                        }));
                    }
                }
            }
            catch
            {
   // 钩子回调内绝不能抛异常（否则系统可能卸载钩子）；忽略并继续放行事件
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private bool IsInsideWindow(NativeMethods.POINT pt)
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect))
        {
            return false;
        }

        return pt.x >= rect.Left && pt.x < rect.Right
            && pt.y >= rect.Top && pt.y < rect.Bottom;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
