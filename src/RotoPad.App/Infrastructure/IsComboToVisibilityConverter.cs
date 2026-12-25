using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RotoPad.Core.Models;

namespace RotoPad.App.Infrastructure;

/// <summary>仅当绑定的动作是组合动作（ComboAction）时返回 Visible，否则 Collapsed。
/// 用于在面板右键菜单中隐藏“编辑组合动作”（非组合动作不应可编辑组合）。</summary>
[ValueConversion(typeof(ActionBase), typeof(Visibility))]
public class IsComboToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ComboAction ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
