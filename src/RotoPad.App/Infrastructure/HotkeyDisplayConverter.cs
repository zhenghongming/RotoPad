using System;
using System.Globalization;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>把热键/位置键组合字符串转为易读显示（"D1"→"1"、"Escape"→"Esc"）。空值返回空串。</summary>
public sealed class HotkeyDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string s ? HotkeyParser.FormatForDisplay(s) : string.Empty;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value;
    }
}
