using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把图片写入系统剪贴板（截图/二维码模块复用）。
/// 剪贴板写入必须在 STA（UI）线程执行，这里统一走 Dispatcher 兜底；
/// 同时 Freeze 位图源，避免 Clipboard.SetImage 因源未冻结而抛异常。
/// </summary>
internal static class ClipboardImageHelper
{
    public static void SetBitmapSource(BitmapSource? src)
    {
        var app = System.Windows.Application.Current;
        if (app is null || src is null)
        {
            return;
        }

        void Do()
        {
            try
            {
                if (!src.IsFrozen)
                {
                    src.Freeze();
                }

                System.Windows.Clipboard.SetImage(src);
            }
            catch (System.Exception ex)
            {
                Logger.Warn($"写入剪贴板图片失败：{ex.Message}");
            }
        }

        if (app.Dispatcher.CheckAccess())
        {
            Do();
        }
        else
        {
            app.Dispatcher.Invoke(Do);
        }
    }

    public static void SetPngBytes(byte[] png)
    {
        try
        {
            using var ms = new MemoryStream(png);
            var decoder = PngBitmapDecoder.Create(
                ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count > 0)
            {
                SetBitmapSource(decoder.Frames[0]);
            }
        }
        catch (System.Exception ex)
        {
            Logger.Warn($"PNG 解码失败：{ex.Message}");
        }
    }
}
