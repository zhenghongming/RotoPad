using System.Windows.Data;
using RotoPad.Core.Models;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把 ActionBase 解析为图标 ImageSource，供面板按钮显示：
/// - 简单动作“启动程序”且未显式设置图标 → 默认使用该程序自身图标；
/// - 其它情况使用 action.Icon（图片路径或 exe/dll 路径）；
/// - 无可用图标 → null（面板回退到首字母头像）。
/// </summary>
[ValueConversion(typeof(ActionBase), typeof(System.Windows.Media.ImageSource))]
public sealed class ActionIconConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        if (value is SimpleAction sa && sa.Simple.Type == SimpleActionType.LaunchApp)
        {
            if (string.IsNullOrWhiteSpace(sa.Icon) && !string.IsNullOrWhiteSpace(sa.Simple.Exe))
            {
                return IconLoader.Load(sa.Simple.Exe);
            }

            return IconLoader.Load(sa.Icon);
        }

        if (value is ActionBase ab)
        {
            return IconLoader.Load(ab.Icon);
        }

        return null;
    }

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new System.NotSupportedException();

   /// <summary>静态版：供代码后台直接把动作解析为图标源。</summary>
    public static System.Windows.Media.ImageSource? ConvertStatic(ActionBase? a)
    {
        if (a is SimpleAction sa && sa.Simple.Type == SimpleActionType.LaunchApp)
        {
            if (string.IsNullOrWhiteSpace(sa.Icon) && !string.IsNullOrWhiteSpace(sa.Simple.Exe))
            {
                return IconLoader.Load(sa.Simple.Exe);
            }

            return IconLoader.Load(sa.Icon);
        }

        if (a is ActionBase ab)
        {
            return IconLoader.Load(ab.Icon);
        }

        return null;
    }
}
