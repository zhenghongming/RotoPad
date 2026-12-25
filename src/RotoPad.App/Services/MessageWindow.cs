using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RotoPad.App.Services;

/// <summary>
/// 隐藏的消息窗口，用于承载全局热键的 WM_HOTKEY 消息循环。
/// 不显示、不在任务栏出现，仅为获得一个可用于 RegisterHotKey 的窗口句柄。
/// </summary>
public class MessageWindow : Window
{
    public MessageWindow()
    {
        Width = 0;
        Height = 0;
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Visibility = Visibility.Hidden;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
    }

    public IntPtr GetHandle() => new WindowInteropHelper(this).EnsureHandle();
}
