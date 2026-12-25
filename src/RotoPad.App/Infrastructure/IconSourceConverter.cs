using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把动作 Icon 字符串（builtin:&lt;名称&gt; / 文件路径 / base64）转为 WPF ImageSource，
/// 供示例动作库卡片等场景在 XAML 中绑定 Icon 字符串显示图标。
/// 解析失败安全返回 null（调用方回退到首字母头像）。
/// </summary>
[ValueConversion(typeof(string), typeof(ImageSource))]
public sealed class IconSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s))
        {
            return null;
        }
        return IconLoader.Load(s);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
