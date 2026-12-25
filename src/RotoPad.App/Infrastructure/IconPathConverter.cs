using System.Windows.Data;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把图标路径字符串解析为 ImageSource，供简单动作编辑器预览。
/// 委托给 IconLoader（自动处理 exe/dll 关联图标与图片文件；空/无效 → null）。
/// </summary>
[ValueConversion(typeof(string), typeof(System.Windows.Media.ImageSource))]
public sealed class IconPathConverter : IValueConverter
{
    public object? Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => IconLoader.Load(value as string);

    public object? ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new System.NotSupportedException();
}
