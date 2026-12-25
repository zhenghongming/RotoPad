using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using RotoPad.Core.Models;
using RotoPad.App.ViewModels;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>
/// 上下文右键菜单窗口：光标处的竖向动作列表覆盖层。
/// 不抢占焦点（ShowActivated=false），点击条目执行动作并关闭；点击窗口外由宿主的全局
/// 鼠标钩子关闭（与网格面板 / 轮盘一致）。顶栏显示当前上下文（如「开发 · code」）。
/// </summary>
public partial class ContextMenuWindow : Window
{
   /// <summary>用户点击某个动作条目时触发，参数即该动作。</summary>
    public event EventHandler<ActionBase>? ActionInvoked;

   /// <summary>请求关闭（Esc 等）。</summary>
    public event EventHandler? RequestClose;

    public ContextMenuWindow()
    {
        InitializeComponent();
   // 注：ShowActivated 保持 false（不偷焦点），由宿主在 Show() 后显式 Activate()
   // 以控制是否需要键盘交互（右键触发时不需要，热键触发时需要）。

        PreviewKeyDown += (_, e) =>
        {
            var vm = DataContext as ContextMenuViewModel;
            if (vm is null) return;
            switch (e.Key)
            {
                case Key.Escape:
                    RequestClose?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    break;
                case Key.Down:
                    vm.MoveSelection(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    vm.MoveSelection(-1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    var sel = vm.Selected;
                    if (sel is not null) sel.ExecuteCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        };
    }

   /// <summary>以动作列表与顶栏提示绑定数据上下文。</summary>
    public void Bind(IEnumerable<ActionBase> actions, string header)
    {
        DataContext = new ContextMenuViewModel(actions, header, a => ActionInvoked?.Invoke(this, a));
    }

   /// <summary>
   /// 在光标处定位（偏移 12px，越界则翻转到光标另一侧），并夹在任务栏工作区内。
   /// 全程物理像素计算（光标/工作区/窗口物理尺寸），最后经 DPI 换算为 DIP 赋 Left/Top，
   /// 修复高 DPI 下右/下边缘显示不全（DIP 与物理像素混用导致偏移）。
   /// </summary>
    public void PositionAt()
    {
        UpdateLayout();
   // 用固定宽度 240 约束测量，避免首次布局时内容按自然宽度撑开窗口
        Measure(new System.Windows.Size(240, double.PositiveInfinity));
        Arrange(new System.Windows.Rect(DesiredSize));

        const double wDip = 240;
        double hDip = (DesiredSize.Height > 0 && !double.IsInfinity(DesiredSize.Height)) ? DesiredSize.Height : 120;

        var p = System.Windows.Forms.Cursor.Position; // 物理像素
        var screen = System.Windows.Forms.Screen.FromPoint(p);
        var wa = screen.WorkingArea; // 物理像素

   // 窗口首次 Show 前无 HWND，用光标所在显示器的 DPI 换算
        var (sx, sy) = NativeMethods.GetScaleForPoint(new NativeMethods.POINT { x = p.X, y = p.Y });
        _anchorScaleX = sx;
        _anchorScaleY = sy;
        _anchorWorkingArea = wa;

   // DIP 尺寸 → 物理像素
        double w = wDip * sx;
        double h = hDip * sy;

        double left = p.X + 12;
        double top = p.Y + 12;
        if (left + w > wa.Right) left = p.X - w - 12;
        if (top + h > wa.Bottom) top = p.Y - h - 12;
        if (left < wa.Left) left = wa.Left;
        if (top < wa.Top) top = wa.Top;

   // 物理像素 → DIP
        Left = left / sx;
        Top = top / sy;

   // SizeToContent=Height：内容后续变高时兜底再夹紧，避免底部溢出任务栏。
        SizeChanged -= PositionAt_SizeChanged;
        SizeChanged += PositionAt_SizeChanged;
    }

    private double _anchorScaleX = 1.0;
    private double _anchorScaleY = 1.0;
    private System.Drawing.Rectangle _anchorWorkingArea = System.Drawing.Rectangle.Empty;

    private void PositionAt_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_anchorWorkingArea == System.Drawing.Rectangle.Empty)
        {
            return;
        }

   // 已 Show：优先用窗口自身 DPI；无句柄则回落到光标所在显示器
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var (sx, sy) = hwnd != IntPtr.Zero
            ? NativeMethods.GetScale(hwnd)
            : NativeMethods.GetScaleForPoint(new NativeMethods.POINT { x = System.Windows.Forms.Cursor.Position.X, y = System.Windows.Forms.Cursor.Position.Y });
        double w = ActualWidth * sx;
        double h = ActualHeight * sy;
        double left = Left * sx;
        double top = Top * sy;

        var wa = _anchorWorkingArea;
        if (left + w > wa.Right) left = wa.Right - w;
        if (top + h > wa.Bottom) top = wa.Bottom - h;
        if (left < wa.Left) left = wa.Left;
        if (top < wa.Top) top = wa.Top;

        Left = left / sx;
        Top = top / sy;
    }

   /// <summary>
   /// 覆盖层在屏幕上的实际矩形，供宿主判断「点击是否落在菜单外」。
   /// 优先用 GetWindowRect 物理像素矩形（与钩子物理坐标直接比对，零 DPI 换算）；
   /// 无句柄时回落到 DIP 估算。
   /// </summary>
    public System.Windows.Rect ScreenBounds
    {
        get
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var r))
            {
                return new System.Windows.Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }
            return new System.Windows.Rect(Left, Top, ActualWidth, ActualHeight);
        }
    }
}
