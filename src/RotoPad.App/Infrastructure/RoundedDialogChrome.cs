using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Application = System.Windows.Application;
using Border = System.Windows.Controls.Border;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Control = System.Windows.Controls.Control;
using FontFamily = System.Windows.Media.FontFamily;
using Grid = System.Windows.Controls.Grid;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using TextBlock = System.Windows.Controls.TextBlock;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 代码构建的无边框圆角弹框统一外壳（进度条弹框 / 自定义表单弹框）。
/// 与设置、分组管理、图标库等窗口一致：圆角 12、标题栏（强调色竖条 + 标题 + 关闭按钮）、
/// 背景走主题语义画笔（BgAppBrush / BgSurfaceBrush / TextPrimaryBrush），深浅主题即时跟随。
/// </summary>
public static class RoundedDialogChrome
{
   /// <summary>
   /// 给窗口套上无边框圆角外壳，返回内容区域 Grid（已位于标题栏下方）。
   /// <paramref name="titleText"/> 返回标题栏文本，便于运行中更新标题（如进度条 update）。
   /// </summary>
    public static Grid Attach(Window window, string title, out TextBlock titleText, bool showInTaskbar = false)
    {
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = Brushes.Transparent;
        window.ResizeMode = ResizeMode.NoResize;
        window.ShowInTaskbar = showInTaskbar;
        window.FontFamily = new FontFamily("Microsoft YaHei UI");
        window.FontSize = 13;
        window.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            UseAeroCaptionButtons = false
        });

        var frame = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12)
        };
        frame.SetResourceReference(Border.BackgroundProperty, "BgAppBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderStrongBrush");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

   // 标题栏
        var titleBar = new Border
        {
            CornerRadius = new CornerRadius(12, 12, 0, 0),
            Padding = new Thickness(14, 8, 10, 6)
        };
        titleBar.SetResourceReference(Border.BackgroundProperty, "BgSurfaceBrush");

        var titleGrid = new Grid { Background = Brushes.Transparent };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var accent = new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0) };
        accent.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        titleText = new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        left.Children.Add(accent);
        left.Children.Add(titleText);
        titleGrid.Children.Add(left);

        var close = new Button
        {
            Content = "\uE8BB",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "关闭"
        };
        if (Application.Current?.TryFindResource("WindowCaptionCloseButtonStyle") is Style closeStyle)
        {
            close.Style = closeStyle;
        }
        titleGrid.Children.Add(close);
        titleBar.Child = titleGrid;
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        var content = new Grid();
        Grid.SetRow(content, 1);
        root.Children.Add(content);

        frame.Child = root;
        window.Content = frame;

        RoundedWindowHelper.Enable(window, titleBar, frame, closeButton: close, allowMaximize: false);
        return content;
    }
}
