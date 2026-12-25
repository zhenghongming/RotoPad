using System;
using System.Globalization;
using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把动作分组名转换为展示文本：空/ null 显示为“默认”，其余原样显示。
/// 用于搜索启动器结果按分组展示时的组头。
/// </summary>
public class GroupNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = value as string;
        return string.IsNullOrEmpty(s) ? "默认" : s!;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
