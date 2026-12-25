using System;
using System.Globalization;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>列数 → 最小宽度（列数 × (按钮宽+margin) + padding）。</summary>
public class ColumnWidthConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int cols && cols > 0)
   // 64(按钮) + 2(margin*2) = 66 per column + 16(padding) = ~cols * 66 + 24
            return cols * 66 + 24;
        return 300; // fallback
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
