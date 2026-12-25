using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 统一的无边框圆角窗体：设置 / 分组与动作管理 与组合编辑器同风格。
/// 提供：标题栏拖动、双击最大化/还原、移动超阈值才还原、按钮绑定、按所在显示器工作区自管最大化。
/// </summary>
public static class RoundedWindowHelper
{
    private sealed class State
    {
        public bool IsMaximized;
        public bool PendingRestoreDrag;
        public bool HasRestore;
        public RECT RestoreRect;
        public Border? Frame;
        public Button? MaxButton;
        public bool AllowMaximize;
        public double CornerRadius = 12;
        public Point DragStart;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, State> States = new();

   /// <summary>为目标窗口挂上无边框标题栏交互与窗口控制按钮。</summary>
    public static void Enable(Window window, FrameworkElement titleBar, Border frame,
        Button? minimizeButton = null, Button? maxButton = null, Button? closeButton = null,
        bool allowMaximize = true, double cornerRadius = 12, bool fitToWorkAreaOnLoad = false,
        bool maximizeOnLoad = false)
    {
        var st = new State
        {
            Frame = frame,
            MaxButton = maxButton,
            AllowMaximize = allowMaximize,
            CornerRadius = cornerRadius
        };
        States.AddOrUpdate(window, st);

        if (minimizeButton is not null)
        {
            minimizeButton.Click += (_, _) => window.WindowState = WindowState.Minimized;
        }
        if (maxButton is not null)
        {
            maxButton.Click += (_, _) => ToggleMaximize(window, st);
        }
        if (closeButton is not null)
        {
            closeButton.Click += (_, _) => window.Close();
        }

        titleBar.MouseLeftButtonDown += (s, e) => OnTitleBarDown(window, st, s, e);
        titleBar.MouseMove += (s, e) => OnTitleBarMove(window, st, s, e);
        titleBar.MouseLeftButtonUp += (s, e) =>
        {
            st.PendingRestoreDrag = false;
            if (s is UIElement u && u.IsMouseCaptured) u.ReleaseMouseCapture();
        };
        titleBar.LostMouseCapture += (_, _) => st.PendingRestoreDrag = false;

        if (allowMaximize)
        {
            window.StateChanged += (_, _) =>
            {
                if (window.WindowState == WindowState.Maximized)
                {
   // 系统级最大化 → 转成按工作区自管，避免无边框+透明窗盖住任务栏
                    window.WindowState = WindowState.Normal;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!st.IsMaximized) MaximizeToWorkArea(window, st);
                    }), DispatcherPriority.Loaded);
                }
            };
        }

        if (maximizeOnLoad)
        {
            window.Loaded += (_, _) =>
            {
   // 首次显示即铺满所在显示器工作区（仍保留窗口还原尺寸，可点最大化按钮还原）
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!st.IsMaximized)
                    {
                        MaximizeToWorkArea(window, st);
                    }
                }), DispatcherPriority.Loaded);
            };
        }
        else if (fitToWorkAreaOnLoad)
        {
            window.Loaded += (_, _) =>
            {
   // 默认尺寸超过当前显示器工作区时，直接自管最大化（顶到任务栏上方）
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
   // 最小尺寸本身超过工作区时（如 1080p@150% 工作区约 1280×680，而旧 MinHeight=720），
   // 必须先夹到工作区上限，否则下面 Math.Max(MinHeight, waH) 会反而把窗口顶出屏幕。
                window.MinWidth = Math.Min(window.MinWidth, waW);
                window.MinHeight = Math.Min(window.MinHeight, waH);
                if (window.Width > waW - 20 || window.Height > waH - 20)
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = SystemParameters.WorkArea.Left;
                    window.Top = SystemParameters.WorkArea.Top;
                    window.Width = Math.Max(window.MinWidth, waW);
                    window.Height = Math.Max(window.MinHeight, waH);
                    st.IsMaximized = true;
                    ApplyMaximizedVisuals(window, st, true);
                }
            };
        }
    }

    private static void OnTitleBarDown(Window window, State st, object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            st.PendingRestoreDrag = false;
            if (sender is UIElement bar0 && bar0.IsMouseCaptured) bar0.ReleaseMouseCapture();
            if (st.AllowMaximize) ToggleMaximize(window, st);
            return;
        }

        if (IsInteractiveElement(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        if (st.IsMaximized)
        {
   // 最大化下单次按下不恢复：移动超阈值才还原并拖动（避免双击最大化后轻点就还原）
            st.PendingRestoreDrag = true;
            st.DragStart = e.GetPosition((IInputElement)sender);
            (sender as UIElement)?.CaptureMouse();
            return;
        }

        try { window.DragMove(); } catch { /* 忽略 */ }
    }

    private static void OnTitleBarMove(Window window, State st, object sender, WpfMouseEventArgs e)
    {
        if (!st.PendingRestoreDrag || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition((IInputElement)sender);
        if (Math.Abs(pos.X - st.DragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - st.DragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        st.PendingRestoreDrag = false;
        if (sender is UIElement bar && bar.IsMouseCaptured) bar.ReleaseMouseCapture();
        RestoreFromMaximized(window, st);
        try { window.DragMove(); } catch { /* 忽略 */ }
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase ||
                source is System.Windows.Controls.Primitives.TextBoxBase ||
                source is System.Windows.Controls.ComboBox ||
                source is System.Windows.Controls.CheckBox ||
                source is System.Windows.Controls.Primitives.ScrollBar)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private static void ToggleMaximize(Window window, State st)
    {
        if (st.IsMaximized)
        {
            RestoreFromMaximized(window, st);
        }
        else
        {
            MaximizeToWorkArea(window, st);
        }
    }

    private static void MaximizeToWorkArea(Window window, State st)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!st.IsMaximized && GetWindowRect(hwnd, out RECT cur))
        {
            st.RestoreRect = cur;
            st.HasRestore = true;
        }

        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return;

        RECT work = mi.rcWork;
        SetWindowPos(hwnd, IntPtr.Zero, work.Left, work.Top,
            Math.Max(1, work.Right - work.Left), Math.Max(1, work.Bottom - work.Top),
            SWP_NOZORDER | SWP_NOACTIVATE);

        st.IsMaximized = true;
        ApplyMaximizedVisuals(window, st, true);
    }

    private static void RestoreFromMaximized(Window window, State st)
    {
        st.IsMaximized = false;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero && st.HasRestore)
        {
            SetWindowPos(hwnd, IntPtr.Zero, st.RestoreRect.Left, st.RestoreRect.Top,
                Math.Max(1, st.RestoreRect.Right - st.RestoreRect.Left),
                Math.Max(1, st.RestoreRect.Bottom - st.RestoreRect.Top),
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        ApplyMaximizedVisuals(window, st, false);
    }

    private static void ApplyMaximizedVisuals(Window window, State st, bool maximized)
    {
        if (st.Frame is not null)
        {
            st.Frame.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(st.CornerRadius);
        }

        if (st.MaxButton is not null)
        {
            st.MaxButton.Content = maximized ? "\uE923" : "\uE922";
        }
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);
}
