using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RotoPad.Core.Models;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 动作基类 → 可见性：仅当动作是 SimpleAction（简单动作）时返回 Visible，否则 Collapsed。
/// 供面板右键菜单只对简单动作显示“编辑动作”。
/// </summary>
public sealed class IsSimpleToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is SimpleAction ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
