using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// bool → Visibility 转换器：
/// - true → Visible，false → Collapsed
/// - Inverse=true 时翻转：true → Collapsed，false → Visible
/// </summary>
[ValueConversion(typeof(bool), typeof(Visibility))]
public sealed class BoolVisibilityConverter : IValueConverter
{
   /// <summary>是否反转结果（true=隐藏，false=显示）。</summary>
    public bool Inverse { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (parameter is string p && p.Equals("inverse", StringComparison.OrdinalIgnoreCase))
            b = !b;
        if (Inverse) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
