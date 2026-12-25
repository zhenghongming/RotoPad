using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RotoPad.Storage.Json;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 把“图标路径”解析为 WPF 可用的 ImageSource：
/// - 路径为空 → null（调用方回退到首字母头像）；
/// - 图片文件（png/jpg/ico/bmp/gif/webp…）→ 作为图片加载；
/// - 快捷方式（.lnk）→ 优先按 IconLocation + 索引提取自定义图标，否则按目标文件/文件夹取图标
///   （避免直接取 .lnk 的 Shell 图标带上快捷方式小箭头）；
/// - 其它（exe/dll/pdf/任意扩展名）→ 抽取其在资源管理器中显示的“文件关联图标”
///   （即系统为该类型注册的图标，PDF 等也适用）；文件不存在时按扩展名取类型图标。
/// 任何异常都安全返回 null，避免单个坏路径影响整个面板渲染。
/// 相对路径（如 Data/icons/xxx.png）会基于 exe 所在目录解析，保证便携。
/// </summary>
public static class IconLoader
{
    public static ImageSource? Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

   // 内置矢量图标：builtin:<名称> → 矢量 DrawingImage，全 UI 自动支持。
        if (path!.StartsWith(BuiltinIcons.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = path.Substring(BuiltinIcons.Prefix.Length).Trim();
            return BuiltinIcons.GetDrawingImage(name);
        }

        path = ResolvePath(path);

        try
        {
            // 快捷方式（.lnk）：自定义 IconLocation 优先，其次实际目标文件/文件夹。
            // 直接对 .lnk 调 SHGetFileInfo 得到的是带「快捷方式小箭头」的合成图标。
            if (ShortcutResolver.IsShortcut(path))
            {
                var source = ShortcutResolver.ResolveIconSource(path);
                if (source?.HasCustomIcon == true)
                {
                    var custom = LoadIconLocation(source.IconPath!, source.IconIndex);
                    if (custom is not null) return custom;
                }

                if (!string.IsNullOrWhiteSpace(source?.TargetPath)
                    && (File.Exists(source.TargetPath) || Directory.Exists(source.TargetPath)))
                {
                    path = source.TargetPath!;
                }
                else
                {
                    // UWP / shell:AppsFolder 等没有 TargetPath/IconLocation 的快捷方式：
                    // 从 Shell Link 目标 PIDL 取图标，避免回退到带小箭头的 .lnk 合成图标。
                    var shellItemIcon = ShortcutCom.LoadShellItemIcon(path);
                    if (shellItemIcon is not null) return shellItemIcon;
                }
            }

            // SVG 矢量图标：.svg 文件原样解析为矢量 DrawingImage，跨分辨率清晰。
            if (SvgIconLoader.IsSvgFile(path))
            {
                return SvgIconLoader.LoadFromFile(path);
            }

            if (IsImageFile(path))
            {
                return LoadImageFile(path);
            }

   // 任意文件：抽取资源管理器关联图标（比仅 exe/dll 的 ExtractAssociatedIcon 更通用）
            return ExtractShellIcon(path);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 按指定图标索引从 exe/dll/ico 提取图标（快捷方式自定义 IconLocation 用）。
    /// 提取不到时回退到普通 Load(path)。
    /// </summary>
    public static ImageSource? LoadIconLocation(string? path, int iconIndex)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string resolved = ResolvePath(path);
        try
        {
            if (File.Exists(resolved))
            {
                var extracted = ExtractIconAtIndex(resolved, iconIndex);
                if (extracted is not null) return extracted;
            }

            return Load(resolved);
        }
        catch
        {
            return null;
        }
    }

    public static bool IsImageFile(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".png", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpg", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ico", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bmp", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".gif", System.StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webp", System.StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>导出分享包用：把图标引用解析为绝对路径（公开封装内部 ResolvePath）。</summary>
    public static string ResolveIconPath(string path) => ResolvePath(path);

   /// <summary>
   /// 导出分享包用：读取动作图标的自包含字节。返回 false 表示无需/无法嵌入
   /// （空图标、内置图标 builtin:、或读取失败）。成功时 mediaType 为 png/svg/jpg…（不含点）。
   /// </summary>
    public static bool TryReadIconBytes(string? icon, out byte[] bytes, out string mediaType)
    {
        bytes = Array.Empty<byte>();
        mediaType = "png";
        if (string.IsNullOrWhiteSpace(icon))
        {
            return false;
        }

        if (icon.StartsWith(BuiltinIcons.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false; // 内置矢量图标无需嵌入
        }

        string path = ResolvePath(icon);
        try
        {
            if (SvgIconLoader.IsSvgFile(path))
            {
                bytes = File.ReadAllBytes(path);
                mediaType = "svg";
                return true;
            }

            if (IsImageFile(path))
            {
                bytes = File.ReadAllBytes(path);
                var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
                mediaType = ext.Length > 0 ? ext : "png";
                return true;
            }

            if (Load(path) is BitmapSource bmp)
            {
                bytes = EncodePng(bmp);
                mediaType = "png";
                return true;
            }
        }
        catch
        {
   // 读取失败：不嵌入，调用方保留原始引用（同机重导入可能仍可解析）。
        }

        return false;
    }

    private static byte[] EncodePng(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    private static ImageSource? LoadImageFile(string path)
    {
        var uri = new System.Uri(path, System.UriKind.Absolute);
        var img = new BitmapImage();
        img.BeginInit();
        img.UriSource = uri;
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }

   /// <summary>
   /// 通过 SHGetFileInfo 取得文件的资源管理器关联图标（小图标 16px 已够面板使用，
   /// 这里取大图标 32px 以保证缩放清晰度）。文件不存在时附加
   /// SHGFI_USEFILEATTRIBUTES，仅凭扩展名返回该类型的默认图标。
   /// </summary>
    private static ImageSource? ExtractShellIcon(string path)
    {
        uint flags = SHGFI_ICON; // 大图标（SHGFI_LARGEICON=0）
        string target = path;
        uint attrs = 0;

        if (!File.Exists(path) && !Directory.Exists(path))
        {
   // 文件/目录不存在：按扩展名取类型图标（目录存在时必须走真实路径，否则会拿到文件图标）
            flags |= SHGFI_USEFILEATTRIBUTES;
            attrs = FILE_ATTRIBUTE_NORMAL;
            var ext = Path.GetExtension(path);
            target = string.IsNullOrEmpty(ext) ? path : "x" + ext; // 形如 x.pdf
        }

        var info = new SHFILEINFO();
        IntPtr h = SHGetFileInfo(target, attrs, out info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
        if (h == IntPtr.Zero || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }

    private static ImageSource? ExtractIconAtIndex(string path, int index)
    {
        IntPtr hIcon = IntPtr.Zero;
        try
        {
            // 32px 大图标与 SHGetFileInfo 默认输出的当前应用图标尺寸一致；
            // SHDefExtractIcon 支持负数资源索引及普通图标索引。
            int hr = SHDefExtractIcon(path, index, 0, out hIcon, IntPtr.Zero, 0x00200020);
            if (hr != 0 || hIcon == IntPtr.Zero) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
        }
    }

    [DllImport("shell32", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32")]
    private static extern bool DestroyIcon(System.IntPtr hIcon);

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIcon(string pszIconFile, int iIndex, uint uFlags,
        out IntPtr phiconLarge, IntPtr phiconSmall, uint nIconSize);

   /// <summary>相对路径基于 exe 所在目录解析为绝对路径（保证便携配置可被整体移动）。</summary>
    private static string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        try
        {
            return Path.Combine(AppDataLocations.BaseDir, path);
        }
        catch
        {
            return path;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public System.IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
}
