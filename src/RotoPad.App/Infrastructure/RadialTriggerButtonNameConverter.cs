using System;
using System.Globalization;
using System.Windows.Data;
using RotoPad.Core.Models;

namespace RotoPad.App.Infrastructure;

/// <summary>把 RadialTriggerButton 枚举转为中文显示名（设置页下拉用）。</summary>
[ValueConversion(typeof(RadialTriggerButton), typeof(string))]
public sealed class RadialTriggerButtonNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return (value as RadialTriggerButton?) switch
        {
            RadialTriggerButton.None => "无（仅热键/菜单触发）",
            RadialTriggerButton.Left => "鼠标左键",
            RadialTriggerButton.Right => "鼠标右键",
            RadialTriggerButton.Middle => "鼠标中键",
            RadialTriggerButton.X1 => "鼠标侧键 X1",
            RadialTriggerButton.X2 => "鼠标侧键 X2",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
   // 仅用于显示，不需要反向转换
        return value;
    }
}
