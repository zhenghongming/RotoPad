using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 整数 &gt; 阈值（默认 1）→ Visible，否则 Collapsed。
/// ConverterParameter 可传阈值（如 "1" 表示大于 1 才显示）。
/// 用于面板分组标签栏：仅存在“默认”一个分组时隐藏标签栏。
/// </summary>
public sealed class CountVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, CultureInfo culture)
    {
        int count = value is int c ? c : 0;
        int threshold = 1;
        if (parameter is string p && int.TryParse(p, out int t))
        {
            threshold = t;
        }

        bool visible = count > threshold;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, CultureInfo culture)
        => throw new System.NotSupportedException();
}
