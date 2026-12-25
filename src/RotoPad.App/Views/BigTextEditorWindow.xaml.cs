using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>
/// 多行文本编辑对话框（用于编辑 JSON / 脚本等长文本参数）。
/// ShowDialog 返回 true 时，ResultText 为编辑后的文本。
/// 布局：根 Grid 两行——上行 * 用尽剩余空间给可滚动文本框（随窗口最大化自适应高度），
/// 下行 Auto 固定放确定/取消按钮并贴底；文本超长行/超长列时自动出现滚动条。
/// </summary>
internal sealed class BigTextEditorWindow : Window
{
    private readonly TextBox _box;

    public string ResultText { get; private set; } = string.Empty;

    public BigTextEditorWindow(string title, string initial)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "编辑文本" : $"编辑：{title}";
        if (System.Windows.Application.Current?.TryFindResource("AppDialogWindowStyle") is Style dialogStyle)
            Style = dialogStyle;
        Width = 1200;
        Height = 900;
        MinWidth = 600;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Icon = AppIcon.WpfIcon;
        ShowInTaskbar = false;

   // 根容器用 Grid（而非 StackPanel）：Star 行让文本框占据全部剩余高度，
   // 文本框被约束后才会出现垂直滚动条；按钮行贴底，避免其下方出现空白。
        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });

        _box = new TextBox
        {
            Text = initial,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas, Menlo, Monaco, monospace"),
            FontSize = 13,
   // 全局 TextBox 样式把 VerticalContentAlignment 设为 Center，长文本弹框需显式改为左上对齐
            VerticalContentAlignment = System.Windows.VerticalAlignment.Top,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(_box, 0);
        grid.Children.Add(_box);

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        var ok = new Button { Content = "确定", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "取消", Width = 80, IsCancel = true };
        ok.Click += (_, _) => { ResultText = _box.Text; DialogResult = true; };
        cancel.Click += (_, _) => { DialogResult = false; };
        btnPanel.Children.Add(ok);
        btnPanel.Children.Add(cancel);
        Grid.SetRow(btnPanel, 1);
        grid.Children.Add(btnPanel);

        Content = grid;
        UiTheme.Enable(this);   // 弹框主题底色/文字色（深浅随主题）

        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.Select(_box.Text.Length, 0);
        };
    }
}
