using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RotoPad.Core.Input;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 获取前台窗口信息（进程名 / 标题 / 是否全屏），用于黑名单判断。
/// </summary>
public static class ForegroundWindowHelper
{
    public static (string ProcessName, string Title, bool IsFullscreen) GetForeground()
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            return GetInfo(hwnd);
        }
        catch
        {
            return Empty;
        }
    }

   /// <summary>
   /// 取光标所在位置的窗口信息。鼠标移到某程序上但尚未左键点击聚焦时，
   /// 前台（焦点）窗口仍是上一个程序，此时应以“光标下的窗口”判定黑名单/全屏，
   /// 否则会出现“移到 chrome 上第一次中键仍能弹出面板”的漏判。
   /// </summary>
    public static (string ProcessName, string Title, bool IsFullscreen) GetWindowAtPoint(Point screenPoint)
    {
        try
        {
            var hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT
            {
                x = (int)screenPoint.X,
                y = (int)screenPoint.Y
            });
            if (hwnd == IntPtr.Zero)
            {
                return Empty;
            }

   // 取到顶层根窗口，便于拿到正确的标题。
            var root = NativeMethods.GetAncestor(hwnd, 2 /* GA_ROOT */);
            if (root != IntPtr.Zero)
            {
                hwnd = root;
            }

            return GetInfo(hwnd);
        }
        catch
        {
            return Empty;
        }
    }

    private static readonly (string, string, bool) Empty = (string.Empty, string.Empty, false);

    private static (string ProcessName, string Title, bool IsFullscreen) GetInfo(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return Empty;
        }

   // 跳过 RotoPad 自身的窗口。
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return Empty;
        }

        string title = GetWindowText(hwnd);
        string name = string.Empty;
        try
        {
            var proc = Process.GetProcessById((int)pid);
            name = proc.ProcessName;
        }
        catch
        {
   // 进程可能已退出
        }

        bool full = IsFullscreen(hwnd);
        return (name, title, full);
    }

    private static bool IsFullscreen(IntPtr hwnd)
    {
   // 桌面壳窗口（Progman/WorkerW 等）与任务栏会铺满整屏，但它们不是“全屏应用”，
   // 必须排除，否则在桌面上会被误判为全屏而禁用面板。
        if (IsShellWindow(hwnd))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rect))
        {
            return false;
        }

        var bounds = new Rectangle(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        var screen = Screen.FromHandle(hwnd);
        var sb = screen.Bounds;

   // 窗口几乎铺满整块显示器（含任务栏区域）即视为“几何上铺满整屏”。
   // 必须与窗口所在显示器的 bounds 比较：此前写死与 (0,0) 比，排在左方/上方的副屏坐标为负，
   // 那上面的全屏窗口永远判为非全屏（判定在 Core 的 ScreenCoverage，可离线测试）。
        if (!ScreenCoverage.CoversScreen(
                bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                sb.Left, sb.Top, sb.Right, sb.Bottom))
        {
            return false;
        }

   // 关键修正：普通“最大化”窗口（含任务栏自动隐藏时也会铺满整屏）带 WS_MAXIMIZE
   // 样式，不应当作全屏应用而禁用面板；只有“真·全屏”（游戏/视频，通常为 WS_POPUP
   // 且无 WS_MAXIMIZE）才视为全屏。否则中键手势在任意最大化程序上都会被吞掉。
        int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_MAXIMIZE) != 0)
        {
            return false;
        }

        return true;
    }

   /// <summary>已知的 Windows 桌面壳/任务栏窗口类，不应被视为“全屏应用”。</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",   // 传统桌面窗口
        "WorkerW",   // 桌面壁纸/图标层（现代桌面）
        "Shell_TrayWnd",   // 任务栏
        "Shell_SecondaryTrayWnd",
        "SysListView32",   // 桌面图标容器
        "SysPager",
        "TrayNotifyWnd",   // 托盘通知区
        "DV2ControlHost",   // 任务栏上的小组件/天气宿主
    };

    private static bool IsShellWindow(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(256);
        if (NativeMethods.GetClassName(hwnd, sb, sb.Capacity) <= 0)
        {
            return false;
        }

        var cls = sb.ToString();
        foreach (var shell in ShellClasses)
        {
            if (cls.Equals(shell, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetWindowText(IntPtr hwnd)
    {
        int len = NativeMethods.GetWindowTextLength(hwnd);
        if (len <= 0)
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(len + 1);
        NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
