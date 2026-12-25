using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 加载窗口图标。图标以**清单资源**嵌在程序集里（LogicalName =
/// <c>RotoPad.Resources.icon.ico</c>），发布目录不再需要 <c>Resources\icon.ico</c> 散文件；
/// 单文件发布同样可用。仍保留「读 exe 旁 Resources/icon.ico」的回退，兼容升级前的旧发布目录。
/// </summary>
public static class AppIcon
{
    private const string ResourceName = "RotoPad.Resources.icon.ico";

    private static ImageSource? _cached;
    private static bool _loaded;

    public static ImageSource? WpfIcon
    {
        get
        {
            if (_loaded)
            {
                return _cached;
            }

            _loaded = true;

   // 1) 首选：程序集内嵌清单资源（不依赖发布目录里的散文件）
            try
            {
                using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
                if (stream is not null)
                {
                    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    if (frame.CanFreeze)
                    {
                        frame.Freeze(); // 多窗口共用，冻结后不必每次解码
                    }

                    _cached = frame;
                    return _cached;
                }
            }
            catch
            {
   // 资源缺失/损坏时走下面的回退
            }

   // 2) 回退：旧布局下 exe 旁的 Resources\icon.ico
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Resources", "icon.ico");
                if (File.Exists(path))
                {
                    _cached = BitmapFrame.Create(new Uri(path, UriKind.Absolute));
                }
            }
            catch
            {
   // 图标缺失时忽略，使用默认
            }

            return _cached;
        }
    }
}
