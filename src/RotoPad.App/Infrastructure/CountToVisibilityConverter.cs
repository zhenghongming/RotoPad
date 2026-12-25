using System;
using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>集合/计数 &gt; 0 时可见，否则折叠（用于"有内容才显示"的区域，如空引用 chip）。</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int count = 0;
        if (value is int i)
        {
            count = i;
        }
        else if (value is ICollection col)
        {
            count = col.Count;
        }

        return count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
