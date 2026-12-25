using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RotoPad.Storage.Json;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 图标库：把任意来源（图片，或 exe/dll/lnk/pdf 等文件）的图标提取并统一保存到
/// 便携数据目录下的 Data/icons，供动作引用与管理。
/// </summary>
public static class IconStore
{
    private sealed class IconOwnership
    {
        public string SourceKey { get; set; } = string.Empty;
        public string SourcePath { get; set; } = string.Empty;
    }

   /// <summary>
   /// 从源文件提取/导入图标到图标库，返回相对于 exe 目录的路径（如 Data/icons/xxx.png）。
   /// 普通文件优先复用同名图标。快捷方式优先使用可读文件名，并把来源登记到同目录的 .meta.json；
   /// 同一快捷方式可安全刷新自己的图标，不同来源的同名文件使用“可读名-来源短哈希”的名称，
   /// 绝不覆盖未登记或属于其它来源的图标。
   /// </summary>
    public static string? ImportFromFile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            return null;
        }

        try
        {
            var folder = AppDataLocations.IconsDir;
            Directory.CreateDirectory(folder);

            bool isShortcut = ShortcutResolver.IsShortcut(sourcePath);
            string? shortcutKey = isShortcut ? BuildSourceKey(sourcePath) : null;
            ShortcutIconSource? shortcutSource = isShortcut
                ? ShortcutResolver.ResolveIconSource(sourcePath)
                : null;

            // IconLocation 自定义图标优先；否则取目标文件/文件夹；都失败才回退 .lnk 的 Shell 图标。
            bool customIcon = shortcutSource?.HasCustomIcon == true;
            string contentSource = sourcePath;
            int iconIndex = 0;
            if (customIcon)
            {
                contentSource = shortcutSource!.IconPath!;
                iconIndex = shortcutSource.IconIndex;
            }
            else if (shortcutSource?.TargetPath is { } target
                     && (File.Exists(target) || Directory.Exists(target)))
            {
                contentSource = target;
            }

            bool sourceIsImage = !isShortcut && (IconLoader.IsImageFile(sourcePath) || SvgIconLoader.IsSvgFile(sourcePath));
            bool contentIsImage = !customIcon && (IconLoader.IsImageFile(contentSource) || SvgIconLoader.IsSvgFile(contentSource));

            // 按源文件名称命名：图片/SVG 保留原后缀；快捷方式指向图片/SVG 时保留目标的扩展名；
            // 自定义图标位置即使指向 .ico 也按索引提取成 PNG，避免把整份图标资源文件直接拷进来。
            string extension = sourceIsImage
                ? Path.GetExtension(sourcePath)
                : contentIsImage
                    ? Path.GetExtension(contentSource)
                    : ".png";
            string baseName = Path.GetFileNameWithoutExtension(sourcePath);
            string destName = ChooseDestinationName(folder, baseName, extension, shortcutKey, sourcePath);
            string dest = Path.Combine(folder, destName);

            // 快捷方式每次都刷新自己拥有的文件；普通文件仍沿用“同名已存在则复用”。
            bool overwrite = isShortcut || !File.Exists(dest);
            if (overwrite)
            {
                if (!isShortcut)
                {
                    // 图标文件之前可能已被删除但留下来源登记；普通文件接手前清掉陈旧登记，
                    // 避免以后同名快捷方式误以为它仍属于自己的图标而覆盖。
                    try { if (File.Exists(OwnershipPath(dest))) File.Delete(OwnershipPath(dest)); }
                    catch { /* 忽略 */ }
                }

                if (sourceIsImage)
                {
                    CopyReplace(sourcePath, dest);
                }
                else if (contentIsImage)
                {
                    CopyReplace(contentSource, dest);
                }
                else
                {
                    ImageSource? loaded = customIcon
                        ? IconLoader.LoadIconLocation(contentSource, iconIndex)
                        : IconLoader.Load(contentSource);
                    if (loaded is not BitmapSource img) return null;
                    SavePngReplace(img, dest);
                }
            }

            if (isShortcut)
            {
                WriteOwnership(dest, shortcutKey!, sourcePath);
            }

            // 存相对路径，保证整个 RotoPad 目录可被整体移动（便携）
            return ToRelative(dest);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>枚举图标库内所有图标文件的绝对路径（供图标管理面板使用）。</summary>
    public static IReadOnlyList<string> ListLibrary()
    {
        try
        {
            var folder = AppDataLocations.IconsDir;
            if (!Directory.Exists(folder)) return Array.Empty<string>();
            var list = new List<string>();
            foreach (var f in Directory.GetFiles(folder))
            {
                if (IconLoader.IsImageFile(f) || SvgIconLoader.IsSvgFile(f)) list.Add(f);
            }

            list.Sort();
            return list;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>图标库内文件数量。</summary>
    public static int Count => ListLibrary().Count;

    /// <summary>删除图标库文件及其快捷方式来源登记。</summary>
    public static void DeleteLibraryFile(string iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return;
        File.Delete(iconPath);
        string meta = OwnershipPath(iconPath);
        if (File.Exists(meta)) File.Delete(meta);
    }

    private static string ChooseDestinationName(
        string folder, string baseName, string extension, string? shortcutKey, string sourcePath)
    {
        string friendlyName = baseName + extension;
        string friendly = Path.Combine(folder, friendlyName);
        if (!File.Exists(friendly)) return friendlyName;

        IconOwnership? friendlyOwner = ReadOwnership(friendly);
        if (shortcutKey is not null)
        {
            if (friendlyOwner is not null
                && string.Equals(friendlyOwner.SourceKey, shortcutKey, StringComparison.OrdinalIgnoreCase))
            {
                return friendlyName;
            }
        }
        else if (friendlyOwner is null || string.IsNullOrEmpty(friendlyOwner.SourceKey))
        {
            // 普通文件与旧版本的无登记同名文件：维持原有复用行为。
            return friendlyName;
        }

        // 同名但来源不同/未登记：使用稳定短哈希，绝不覆盖原文件。
        string key = shortcutKey ?? BuildSourceKey(sourcePath);
        string shortName = baseName + "-" + key[..8] + extension;
        string shortPath = Path.Combine(folder, shortName);
        if (!File.Exists(shortPath)) return shortName;

        IconOwnership? shortOwner = ReadOwnership(shortPath);
        if (shortcutKey is not null)
        {
            if (shortOwner is not null
                && string.Equals(shortOwner.SourceKey, shortcutKey, StringComparison.OrdinalIgnoreCase))
            {
                return shortName;
            }
        }
        else if (shortOwner is null || string.IsNullOrEmpty(shortOwner.SourceKey))
        {
            return shortName;
        }

        // 极低概率的前 8 位碰撞：退回完整哈希。
        string longName = baseName + "-" + key + extension;
        string longPath = Path.Combine(folder, longName);
        if (!File.Exists(longPath)) return longName;

        IconOwnership? longOwner = ReadOwnership(longPath);
        if (shortcutKey is not null)
        {
            if (longOwner is not null
                && string.Equals(longOwner.SourceKey, shortcutKey, StringComparison.OrdinalIgnoreCase))
            {
                return longName;
            }
        }
        else if (longOwner is null || string.IsNullOrEmpty(longOwner.SourceKey))
        {
            return longName;
        }

        // 完整哈希仍被另一来源占用（实际不可能）：使用随机后缀，宁可生成新名字也不覆盖。
        return baseName + "-" + key[..16] + "-" + Guid.NewGuid().ToString("N")[..6] + extension;
    }

    private static string BuildSourceKey(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.Length > 3 && (full.EndsWith('\\') || full.EndsWith('/')))
        {
            full = full.TrimEnd('\\', '/');
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string OwnershipPath(string iconPath) => iconPath + ".meta.json";

    private static IconOwnership? ReadOwnership(string iconPath)
    {
        try
        {
            string path = OwnershipPath(iconPath);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<IconOwnership>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static void WriteOwnership(string iconPath, string sourceKey, string sourcePath)
    {
        string json = JsonSerializer.Serialize(new IconOwnership
        {
            SourceKey = sourceKey,
            SourcePath = Path.GetFullPath(sourcePath)
        }, new JsonSerializerOptions { WriteIndented = true });
        string meta = OwnershipPath(iconPath);
        string tmp = meta + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, meta, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 忽略 */ }
        }
    }

    private static void CopyReplace(string source, string destination)
    {
        string tmp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(source, tmp, overwrite: true);
            File.Move(tmp, destination, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 忽略 */ }
        }
    }

    private static void SavePngReplace(BitmapSource src, string destination)
    {
        string tmp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            SavePng(src, tmp);
            File.Move(tmp, destination, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 忽略 */ }
        }
    }

    private static void SavePng(BitmapSource src, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static string ToRelative(string absolute)
    {
        try
        {
            return Path.GetRelativePath(AppDataLocations.BaseDir, absolute);
        }
        catch
        {
            return absolute;
        }
    }
}
