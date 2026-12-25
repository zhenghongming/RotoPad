using System;
using System.Globalization;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>把 null / 空字符串显示为「(无)」，反向把「(无)」还原为 null（文本指令动作下拉用）。</summary>
public sealed class NullToNoneConverter : IValueConverter
{
    private const string None = "(无)";

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.IsNullOrEmpty(value as string) ? None : value;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string s && s == None ? null : value;
    }
}
