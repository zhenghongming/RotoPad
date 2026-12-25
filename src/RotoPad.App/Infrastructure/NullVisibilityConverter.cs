using System.Windows;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把任意对象转换为可见性：对象非空 → Visible，空（null）→ Collapsed（默认）。
/// ConverterParameter 传 "inverse" 时翻转（非空 → Collapsed，空 → Visible）。
/// 用于编辑器图标预览：有预览路径时显示，无时隐藏。
/// </summary>
public sealed class NullVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        bool has = value is not null;
        bool inverse = parameter is string s && s.Equals("inverse", System.StringComparison.OrdinalIgnoreCase);
        if (inverse)
        {
            return has ? Visibility.Collapsed : Visibility.Visible;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new System.NotSupportedException();
}
