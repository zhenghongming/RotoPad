using System.Windows;
using System.Windows.Data;
using RotoPad.Core.Models;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 判断动作是否有可用图标，转换为可见性（供面板在“图标 / 首字母头像”间切换）：
/// - 默认：有图标 → Visible，无图标 → Collapsed；
/// - ConverterParameter 传 "inverse" 时翻转（用于首字母头像：有图标时隐藏）。
/// </summary>
[ValueConversion(typeof(ActionBase), typeof(Visibility))]
public sealed class ActionHasIconConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        bool has = HasIcon(value);
        bool inverse = parameter is string s && s.Equals("inverse", System.StringComparison.OrdinalIgnoreCase);
        if (inverse)
        {
            return has ? Visibility.Collapsed : Visibility.Visible;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new System.NotSupportedException();

    private static bool HasIcon(object? value)
    {
        if (value is SimpleAction sa)
        {
   // 启动程序：未设置图标但有程序路径时，默认取程序图标。
            if (sa.Simple.Type == SimpleActionType.LaunchApp)
            {
                return !string.IsNullOrWhiteSpace(sa.Icon) || !string.IsNullOrWhiteSpace(sa.Simple.Exe);
            }

            return !string.IsNullOrWhiteSpace(sa.Icon);
        }

        if (value is ActionBase ab)
        {
            return !string.IsNullOrWhiteSpace(ab.Icon);
        }

        return false;
    }

   /// <summary>静态版：供代码后台判断动作是否有图标。</summary>
    public static bool HasIconStatic(ActionBase? a) => HasIcon(a);
}
