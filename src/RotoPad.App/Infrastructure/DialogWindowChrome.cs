using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 统一对话框外壳（AppDialogWindowStyle）的交互配套：
/// 标题栏拖动、关闭按钮命令。模板里标题栏命名 PART_TitleBar。
/// </summary>
public static class DialogWindowChrome
{
    /// <summary>关闭当前对话框；CommandParameter 传入 Window。</summary>
    public static readonly ICommand CloseCommand = new CloseCommandImpl();

    /// <summary>在 Window 上设为 True 时挂接模板内 PART_TitleBar 的拖动行为。</summary>
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DialogWindowChrome), new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window && e.NewValue is true)
        {
            window.Loaded += OnWindowLoaded;
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        window.Loaded -= OnWindowLoaded;
        window.ApplyTemplate();
        var titleBar = window.Template?.FindName("PART_TitleBar", window) as FrameworkElement
                       ?? FindChildByName(window, "PART_TitleBar");
        if (titleBar is null)
        {
            return;
        }

        titleBar.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (args.LeftButton != MouseButtonState.Pressed || IsInteractive(args.OriginalSource as DependencyObject))
            {
                return;
            }

            try { window.DragMove(); } catch { /* 忽略非交互状态 */ }
        };
    }


    private static FrameworkElement? FindChildByName(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name)
            {
                return fe;
            }

            var found = FindChildByName(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsInteractive(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.ComboBox)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private sealed class CloseCommandImpl : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) => parameter is Window;

        public void Execute(object? parameter)
        {
            if (parameter is Window window)
            {
                window.Close();
            }
        }
    }
}
