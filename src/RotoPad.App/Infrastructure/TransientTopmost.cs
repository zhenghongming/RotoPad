using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 「暂时置顶」窗口辅助：
/// 显示时先强制 Topmost，保证在非激活面板/托盘场景也能被看到；
/// 抢到前台后立即释放，用户切到其他进程（Deactivated）也释放，避免设置类弹框长期遮挡。
/// 子窗口通过 Owner 关系保持在父窗口之上，不依赖永久 Topmost。
/// </summary>
public static class TransientTopmost
{
   /// <summary>把已打开窗口再次带到最前：临时置顶 + Activate，抢到焦点后释放。</summary>
    public static void BringToFront(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!window.IsVisible)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Topmost = true;
        window.Activate();

        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() == hwnd)
                {
                    window.Topmost = false;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[窗口] 置前释放 Topmost 失败：{ex.Message}");
            }
        }));
    }

    public static void Apply(Window window, Window? owner = null)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (owner is not null && !ReferenceEquals(window, owner))
        {
            try
            {
                window.Owner = owner;
            }
            catch (Exception ex)
            {
   // 极少数窗口在已显示/已有 Owner 时不能改；保持原样，不影响后续置顶逻辑。
                Logger.Warn($"[窗口] 设置 Owner 失败：{ex.Message}");
            }
        }

        window.Topmost = true;

        void OnLoaded(object? sender, RoutedEventArgs e)
        {
            window.Loaded -= OnLoaded;

   // ApplicationIdle 比 Loaded 更晚，等窗口完成首帧绘制后再抢焦点。
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(window).Handle;
                    if (hwnd == IntPtr.Zero)
                    {
                        return;
                    }

                    FocusHelper.TrySetForeground(hwnd);
                    if (NativeMethods.GetForegroundWindow() == hwnd)
                    {
                        window.Topmost = false;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"[窗口] 释放 Topmost 失败：{ex.Message}");
                }
            }));
        }

        void OnDeactivated(object? sender, EventArgs e)
        {
   // 用户切到其他进程：立即取消置顶。owned window 仍会保持在 Owner 之上。
            window.Topmost = false;
        }

        void OnClosed(object? sender, EventArgs e)
        {
            window.Loaded -= OnLoaded;
            window.Deactivated -= OnDeactivated;
            window.Closed -= OnClosed;
        }

        window.Loaded += OnLoaded;
        window.Deactivated += OnDeactivated;
        window.Closed += OnClosed;
    }
}
