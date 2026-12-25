using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 字符串非空（非 null 且去掉空白后长度 &gt; 0）→ Visible，否则 Collapsed（默认）。
/// ConverterParameter 传 "inverse" 时翻转。
/// 用于面板按钮上的快捷键提示：仅当动作已绑定快捷键时才显示提示文字。
/// </summary>
public sealed class StringVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, CultureInfo culture)
    {
        bool has = value is string s && !string.IsNullOrWhiteSpace(s);
        bool inverse = parameter is string p && p.Equals("inverse", System.StringComparison.OrdinalIgnoreCase);
        if (inverse)
        {
            return has ? Visibility.Collapsed : Visibility.Visible;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, CultureInfo culture)
        => throw new System.NotSupportedException();
}
