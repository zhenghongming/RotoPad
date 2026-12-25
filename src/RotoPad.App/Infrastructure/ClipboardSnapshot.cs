using System;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 剪贴板快照：在执行「写剪贴板 → Ctrl+V → 还原」这套粘贴流程前，
/// 把用户原有的剪贴板内容保存下来，粘贴完成后原样放回去 —— 不破坏用户剪贴板。
///
/// 只覆盖最常见的三种形态（文本 / 图片 / 文件列表）：
/// 其它自定义格式（如 Office 富文本）无法可靠克隆（OLE 延迟渲染的代理对象在剪贴板被覆盖后即失效），
/// 遇到这类内容时 <see cref="Capture"/> 返回只带 <see cref="HadUnknownData"/> 的空快照，
/// 还原时只做 <c>Clear</c>，避免把「我们写进去的文本」留在用户剪贴板里。
/// </summary>
internal sealed class ClipboardSnapshot
{
    private ClipboardSnapshot()
    {
    }

   /// <summary>纯文本内容（含 UnicodeText 之外的普通 Text 格式）。</summary>
    public string? Text { get; private init; }

   /// <summary>图片内容（截图等）。</summary>
    public BitmapSource? Image { get; private init; }

   /// <summary>文件拖放列表（在资源管理器里复制文件）。</summary>
    public string[]? Files { get; private init; }

   /// <summary>原剪贴板里只有我们不认识的格式。</summary>
    public bool HadUnknownData { get; private init; }

   /// <summary>快照是否为空（原剪贴板本来就是空的）。</summary>
    public bool IsEmpty => Text is null && Image is null && Files is null;

   /// <summary>
   /// 抓取当前剪贴板。任何异常都返回 null（调用方按「无法还原」处理，宁可不粘也不破坏用户数据）。
   /// </summary>
    public static ClipboardSnapshot? Capture()
    {
        try
        {
            return OnUi(() =>
            {
                var data = System.Windows.Clipboard.GetDataObject();
                if (data is null)
                {
                    return new ClipboardSnapshot();
                }

                string? text = null;
                if (System.Windows.Clipboard.ContainsText())
                {
                    text = System.Windows.Clipboard.GetText();
                }

                BitmapSource? image = null;
                if (System.Windows.Clipboard.ContainsImage())
                {
                    image = System.Windows.Clipboard.GetImage();
                }

                string[]? files = null;
                if (System.Windows.Clipboard.ContainsFileDropList())
                {
                    var list = System.Windows.Clipboard.GetFileDropList();
                    files = new string[list.Count];
                    list.CopyTo(files, 0);
                }

                bool unknown = text is null && image is null && files is null;
                return new ClipboardSnapshot
                {
                    Text = text,
                    Image = image,
                    Files = files,
                    HadUnknownData = unknown
                };
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取剪贴板快照失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>把快照放回剪贴板（尽力而为，失败只写日志）。</summary>
    public void Restore()
    {
        try
        {
            OnUi<object?>(() =>
            {
   // 标记为自己写入：否则这次还原会被「剪贴板变化」事件规则当成用户复制了东西
                ClipboardSelfWrite.Mark();
                var data = new System.Windows.DataObject();
                if (Files is { Length: > 0 })
                {
                    var list = new System.Collections.Specialized.StringCollection();
                    list.AddRange(Files);
                    data.SetFileDropList(list);
                }

                if (Image is not null)
                {
                    data.SetImage(Image);
                }

                if (Text is not null)
                {
                    data.SetText(Text);
                }

                if (data.GetFormats().Length == 0)
                {
                    System.Windows.Clipboard.Clear();
                }
                else
                {
                    System.Windows.Clipboard.SetDataObject(data, true);
                }

                return null;
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"还原剪贴板失败：{ex.Message}");
        }
    }

   /// <summary>
   /// 把文本写入剪贴板（带重试）。剪贴板被剪贴板管理器 / 刚被置前台的编辑器短暂锁定时
   /// 会抛 CLIPBRD_E_CANT_OPEN，重试若干次；始终失败返回 false，调用方据此回退逐字符键入。
   /// </summary>
    public static bool TrySetText(string text)
    {
        const int RetryCount = 6;
        const int RetryDelayMs = 25;

        for (int attempt = 0; attempt < RetryCount; attempt++)
        {
            try
            {
                bool ok = OnUi(() =>
                {
                    try
                    {
                        ClipboardSelfWrite.Mark();
                        System.Windows.Clipboard.SetText(text);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                });

                if (ok)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"写入剪贴板失败（第 {attempt + 1} 次）：{ex.Message}");
            }

            if (attempt < RetryCount - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
        }

        Logger.Warn($"写入剪贴板失败（已重试 {RetryCount} 次）");
        return false;
    }

   /// <summary>在 UI 线程执行（剪贴板是 STA 独占资源）。</summary>
    private static T OnUi<T>(Func<T> func)
    {
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess())
        {
            return func();
        }

        return disp.Invoke(func);
    }
}
