using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 应用统一的确认 / 提示弹框：外观与 <c>AppDialogWindowStyle</c> 一致（圆角 12、无边框自绘标题栏），
/// 替代系统 <see cref="System.Windows.MessageBox"/>，随浅色 / 深色主题切换。
/// 方法签名与 MessageBox.Show 对齐，调用方只需替换类名。
/// </summary>
public static class AppMessageBox
{
    public static MessageBoxResult Show(string messageBoxText)
        => ShowCore(null, messageBoxText, "RotoPad", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption)
        => ShowCore(null, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
        => ShowCore(null, messageBoxText, caption, button, icon, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button,
        MessageBoxImage icon, MessageBoxResult defaultResult)
        => ShowCore(null, messageBoxText, caption, button, icon, defaultResult);

    public static MessageBoxResult Show(Window? owner, string messageBoxText)
        => ShowCore(owner, messageBoxText, "RotoPad", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption)
        => ShowCore(owner, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption,
        MessageBoxButton button, MessageBoxImage icon)
        => ShowCore(owner, messageBoxText, caption, button, icon, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption,
        MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult)
        => ShowCore(owner, messageBoxText, caption, button, icon, defaultResult);

    private static MessageBoxResult ShowCore(Window? owner, string text, string caption,
        MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        // 后台线程（如动作执行器）调用时切回 UI 线程，保持与 MessageBox 一样的阻塞语义
        if (Application.Current is { } app && !app.Dispatcher.CheckAccess())
        {
            return app.Dispatcher.Invoke(() => ShowCore(owner, text, caption, button, icon, defaultResult));
        }

        if (Application.Current?.TryFindResource("AppDialogWindowStyle") is not Style dialogStyle)
        {
            return owner is not null
                ? System.Windows.MessageBox.Show(owner, text, caption, button, icon, defaultResult)
                : System.Windows.MessageBox.Show(text, caption, button, icon, defaultResult);
        }

        var result = ResolveNegative(button);
        var window = new Window
        {
            Title = string.IsNullOrWhiteSpace(caption) ? "RotoPad" : caption,
            Style = dialogStyle,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };

        var visibleWindows = Application.Current.Windows.OfType<Window>()
            .Where(w => w.IsVisible && !ReferenceEquals(w, window))
            .ToList();
   // 只挂到当前激活窗口；不再盲目回退到“任意置顶窗口”——悬浮按钮/离屏轮盘等也是置顶窗口，
   // 拿它们当 Owner 会把确认框定位到屏幕角落或悬浮按钮附近（显示在屏幕最左上）。
   // 需要以面板为 Owner 的调用方（如面板删除确认）会显式传入 owner。
        var targetOwner = owner
            ?? visibleWindows.FirstOrDefault(w => w.IsActive && w.ActualWidth > 0 && w.ActualHeight > 0);
        if (targetOwner is not null && targetOwner.IsVisible && !ReferenceEquals(targetOwner, window))
        {
            window.Owner = targetOwner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

   // 只要当前存在置顶的 RotoPad 浮层（动作面板始终置顶、列表浮层等），确认框也必须临时置顶，
   // 否则 Windows 会把非置顶的模态框排到置顶面板后面（表现为“删除确认框出现在面板后面”）。
        if (targetOwner?.Topmost == true || visibleWindows.Any(w => w.Topmost))
        {
   // 用 TransientTopmost：抢到焦点/失活/关闭时清除，避免确认框切到其它应用后仍永久压在最上层
            TransientTopmost.Apply(window, targetOwner);
        }

        var root = new Grid
        {
            Margin = new Thickness(22, 16, 22, 16),
            MinWidth = 360,
            MaxWidth = 470,
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var messageRow = new Grid();
        messageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        messageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (icon != MessageBoxImage.None)
        {
            var badge = CreateIconBadge(icon);
            messageRow.Children.Add(badge);
        }

        var message = new TextBlock
        {
            Text = text ?? string.Empty,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            MaxWidth = 390,
            VerticalAlignment = VerticalAlignment.Center,
        };
        message.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        if (icon == MessageBoxImage.None)
        {
            Grid.SetColumn(message, 0);
            Grid.SetColumnSpan(message, 2);
        }
        else
        {
            Grid.SetColumn(message, 1);
        }

        messageRow.Children.Add(message);
        Grid.SetRow(messageRow, 0);
        root.Children.Add(messageRow);

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0),
        };

        foreach (var spec in BuildButtons(button, defaultResult))
        {
            var btn = new Button
            {
                Content = spec.Label,
                MinWidth = 86,
                Height = 30,
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = spec.IsDefault,
                IsCancel = spec.IsCancel,
            };
            if (Application.Current.TryFindResource(spec.Primary ? "UiPrimaryButtonStyle" : "UiButtonStyle") is Style btnStyle)
            {
                btn.Style = btnStyle;
            }

            var captured = spec.Result;
            btn.Click += (_, _) =>
            {
                result = captured;
                window.Close();
            };
            buttonsPanel.Children.Add(btn);
        }

        Grid.SetRow(buttonsPanel, 1);
        root.Children.Add(buttonsPanel);

        window.Content = root;
        window.ShowDialog();
        return result;
    }

    private static FrameworkElement CreateIconBadge(MessageBoxImage icon)
    {
        var (glyph, brushKey) = icon switch
        {
            MessageBoxImage.Error => ("\uE783", "DangerBrush"),
            MessageBoxImage.Warning => ("\uE7BA", "WarningBrush"),
            MessageBoxImage.Question => ("\uE897", "AccentBrush"),
            _ => ("\uE946", "AccentBrush"),
        };

        var badge = new Grid
        {
            Width = 34,
            Height = 34,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 14, 0),
        };

        var circle = new Border
        {
            CornerRadius = new CornerRadius(17),
            Opacity = 0.16,
        };
        circle.SetResourceReference(Border.BackgroundProperty, brushKey);

        var glyphText = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyphText.SetResourceReference(TextBlock.ForegroundProperty, brushKey);

        badge.Children.Add(circle);
        badge.Children.Add(glyphText);
        return badge;
    }

    private static System.Collections.Generic.IEnumerable<(string Label, MessageBoxResult Result, bool Primary, bool IsDefault, bool IsCancel)>
        BuildButtons(MessageBoxButton button, MessageBoxResult defaultResult)
    {
        // 主按钮 = 默认按钮（回车触发），与用户按 Enter 的结果保持一致
        var defaultChoice = button switch
        {
            MessageBoxButton.YesNo => defaultResult == MessageBoxResult.No ? MessageBoxResult.No : MessageBoxResult.Yes,
            MessageBoxButton.YesNoCancel => defaultResult is MessageBoxResult.Yes or MessageBoxResult.No or MessageBoxResult.Cancel
                ? defaultResult : MessageBoxResult.Yes,
            MessageBoxButton.OKCancel => defaultResult == MessageBoxResult.Cancel ? MessageBoxResult.Cancel : MessageBoxResult.OK,
            _ => MessageBoxResult.OK,
        };

        switch (button)
        {
            case MessageBoxButton.YesNo:
                yield return ("是(Y)", MessageBoxResult.Yes, defaultChoice == MessageBoxResult.Yes, defaultChoice == MessageBoxResult.Yes, false);
                yield return ("否(N)", MessageBoxResult.No, defaultChoice == MessageBoxResult.No, defaultChoice == MessageBoxResult.No, true);
                break;
            case MessageBoxButton.YesNoCancel:
                yield return ("是(Y)", MessageBoxResult.Yes, defaultChoice == MessageBoxResult.Yes, defaultChoice == MessageBoxResult.Yes, false);
                yield return ("否(N)", MessageBoxResult.No, defaultChoice == MessageBoxResult.No, defaultChoice == MessageBoxResult.No, false);
                yield return ("取消", MessageBoxResult.Cancel, defaultChoice == MessageBoxResult.Cancel, defaultChoice == MessageBoxResult.Cancel, true);
                break;
            case MessageBoxButton.OKCancel:
                yield return ("确定", MessageBoxResult.OK, defaultChoice == MessageBoxResult.OK, defaultChoice == MessageBoxResult.OK, false);
                yield return ("取消", MessageBoxResult.Cancel, defaultChoice == MessageBoxResult.Cancel, defaultChoice == MessageBoxResult.Cancel, true);
                break;
            default:
                yield return ("确定", MessageBoxResult.OK, true, true, true);
                break;
        }
    }

    private static MessageBoxResult ResolveNegative(MessageBoxButton button)
    {
        return button switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK,
        };
    }
}
