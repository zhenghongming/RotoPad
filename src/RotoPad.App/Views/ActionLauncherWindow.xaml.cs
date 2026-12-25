using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
// 本工程启用 Windows Forms（UseWindowsForms），SDK 全局导入 System.Windows.Forms，
// 导致 Button 与 WPF 同名类型冲突；这里显式别名指向 WPF。
using Button = System.Windows.Controls.Button;
using System.Windows.Input;
using System.Windows.Media;
using RotoPad.Core.Models;
using RotoPad.Core.ViewModels;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>
/// 全局动作搜索启动器窗口（增强）：无边框置顶、自动聚焦搜索框、
/// ↑↓ 导航、Enter 执行、Esc 关闭、跟随光标定位；顶部过滤标签栏；结果以扁平顺序展示（最近使用置顶）。
/// 点击/回车选中动作通过 <see cref="ActionInvoked"/> 抛给宿主执行（目标窗口由宿主在呼出前捕获）。
/// </summary>
public partial class ActionLauncherWindow : Window
{
   /// <summary>用户选中某动作时触发（点击或回车），参数即该动作。</summary>
    public event EventHandler<ActionBase>? ActionInvoked;

   /// <summary>请求关闭（Esc）。</summary>
    public event EventHandler? RequestClose;

    public ActionLauncherWindow(IEnumerable<ActionBase> actions, IReadOnlyList<string>? recentIds = null)
    {
        InitializeComponent();

        var vm = new ActionLauncherViewModel(actions, a => ActionInvoked?.Invoke(this, a), recentIds);
        DataContext = vm;

   // 结果以 VM 扁平顺序直接展示（空查询时按最近使用置顶）；不再按分组（页）重排，
   // 以免最近使用的动作被埋没在所属分组的区块中（用户期望第二项即最近动作）。
        ResultList.ItemsSource = vm.Results;

        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        };

   // 失焦即关闭（点击窗口外 / 切换到其它程序），避免搜索框残留。
        Deactivated += (_, _) => RequestClose?.Invoke(this, EventArgs.Empty);

        PreviewKeyDown += (_, e) =>
        {
            if (vm is null)
            {
                return;
            }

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
                    vm.ExecuteSelected();
                    e.Handled = true;
                    break;
            }
        };
    }

   /// <summary>过滤标签点击：根据 DataContext 的 FilterChip 切换激活状态。</summary>
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.DataContext is not FilterChip chip)
        {
            return;
        }

        if (DataContext is ActionLauncherViewModel vm)
        {
            vm.ToggleFilter(chip);
        }

        e.Handled = true;
    }

   /// <summary>
   /// 在光标处定位（偏移 12px，越界则翻转到光标另一侧），并夹在屏幕工作区内。
   /// 全程物理像素计算（光标/工作区/窗口物理尺寸），最后经 DPI 换算为 DIP 赋 Left/Top，
   /// 修复高 DPI 下右/下边缘显示不全（DIP 与物理像素混用导致偏移）。
   /// </summary>
    public void PositionAt()
    {
        UpdateLayout();
        Measure(new System.Windows.Size(Width, double.PositiveInfinity));
        Arrange(new System.Windows.Rect(DesiredSize));

        double wDip = (DesiredSize.Width > 0 && !double.IsInfinity(DesiredSize.Width)) ? DesiredSize.Width : 400;
        double hDip = (DesiredSize.Height > 0 && !double.IsInfinity(DesiredSize.Height)) ? DesiredSize.Height : 120;

        var p = System.Windows.Forms.Cursor.Position; // 物理像素
        var screen = System.Windows.Forms.Screen.FromPoint(p);
        var wa = screen.WorkingArea; // 物理像素

   // 窗口尚未 Show（无 HWND），用光标所在显示器的 DPI 换算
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

    private void ResultList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not ActionLauncherViewModel vm)
        {
            return;
        }

   // 只有抬起落在某个列表项上才算「点了这一项」：此前拖动滚动条后松手也会走到这里，
   // 此时 SelectedIndex 仍是之前选中的项，松手就直接执行了它。
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(ResultList, source) is not ListBoxItem)
        {
            return;
        }

   // 在按下/抬起过程中 ListBox 已先完成选中，SelectedIndex 即被点项
        vm.ExecuteSelected();
        e.Handled = true;
    }
}
