using System;
using System.Globalization;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>取名称首字符作为占位图标文字。</summary>
[ValueConversion(typeof(string), typeof(string))]
public class FirstCharConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = value as string;
        return string.IsNullOrEmpty(s) ? "·" : s.Substring(0, 1);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

   /// <summary>静态版：供代码后台直接取名称首字符。</summary>
    public static string GetFirstChar(string? name)
        => string.IsNullOrEmpty(name) ? "·" : name.Substring(0, 1);
}
