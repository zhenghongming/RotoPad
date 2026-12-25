using System;
using System.Windows;
using System.Windows.Interop;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;
using Point = System.Windows.Point;

namespace RotoPad.App.Views;

/// <summary>
/// 拖拽过程中的半透明跟随图标（单例复用，不抢焦点、鼠标穿透）。
/// 用于「Alt + 拖动悬浮按钮移出分组」和「Alt + 从动作面板拖出创建悬浮按钮」：
/// 拖动期间只显示本幽灵图标，原按钮/分组保持原位，松手后才创建按钮或更新合并状态。
/// </summary>
public partial class DragGhostWindow : Window
{
    private static DragGhostWindow? _instance;

    private DragGhostWindow()
    {
        InitializeComponent();
    }

    /// <summary>显示（或更新）半透明跟随图标，左上角定位到 <paramref name="boundsDip"/>。</summary>
    public static void ShowGhost(ActionBase action, Rect boundsDip)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        _instance ??= new DragGhostWindow();
        if (!_instance.IsVisible)
        {
            _instance.Show();
        }

        _instance.ApplyContent(action);
        _instance.Left = boundsDip.Left;
        _instance.Top = boundsDip.Top;
    }

    /// <summary>按 DIP 增量移动幽灵图标。</summary>
    public static void MoveGhostBy(double dx, double dy)
    {
        if (_instance is null || !_instance.IsVisible) return;
        _instance.Left += dx;
        _instance.Top += dy;
    }

    /// <summary>隐藏幽灵图标（松手 / 取消拖拽时调用）。</summary>
    public static void HideGhost()
    {
        if (_instance is not null && _instance.IsVisible)
        {
            _instance.Hide();
        }
    }

    private void ApplyContent(ActionBase action)
    {
        var icon = ActionIconConverter.ConvertStatic(action);
        if (icon is not null)
        {
            IconImage.Source = icon;
            IconImage.Visibility = Visibility.Visible;
            FallbackText.Visibility = Visibility.Collapsed;
        }
        else
        {
            IconImage.Visibility = Visibility.Collapsed;
            FallbackText.Visibility = Visibility.Visible;
            FallbackText.Text = string.IsNullOrWhiteSpace(action.Name)
                ? "?"
                : action.Name.Trim()[..1].ToUpperInvariant();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
            ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT);
    }
}
