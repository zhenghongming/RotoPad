using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 快捷方式的图标来源：优先使用快捷方式自定义的 IconLocation（含图标索引），
/// 否则回退到实际目标文件/文件夹，避免直接取 .lnk 的 Shell 图标自带的箭头遮罩。
/// </summary>
public sealed class ShortcutIconSource
{
    public string? TargetPath { get; init; }
    public string? IconPath { get; init; }
    public int IconIndex { get; init; }
    public bool HasCustomIcon => !string.IsNullOrWhiteSpace(IconPath);
}

/// <summary>
/// Windows 快捷方式（.lnk）解析器。
/// 使用 WScript.Shell COM 对象读取 .lnk 指向的目标路径与自定义图标位置。
/// </summary>
public static class ShortcutResolver
{
    private const string ShellClsid = "72C24DD5-D70A-438B-8A42-98424B88AFB8";

   /// <summary>解析 .lnk 快捷方式，返回目标程序路径。失败时返回原路径。</summary>
    public static string Resolve(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath))
            return lnkPath;

        if (!File.Exists(lnkPath))
            return lnkPath;

        var data = ReadShortcutData(lnkPath);
        string target = data?.TargetPath?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
            return target;

        return lnkPath;
    }

    /// <summary>
    /// 解析图标来源；返回 null 表示快捷方式本身无法解析（调用方回退到原 .lnk 的 Shell 图标）。
    /// 目标既接受文件也接受文件夹；自定义 IconLocation 优先于目标图标。
    /// </summary>
    public static ShortcutIconSource? ResolveIconSource(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath))
            return null;

        var data = ReadShortcutData(lnkPath);
        if (data is null) return null;

        string target = data.Value.TargetPath?.Trim() ?? string.Empty;
        string? targetPath = !string.IsNullOrWhiteSpace(target) && (File.Exists(target) || Directory.Exists(target))
            ? target
            : null;

        string? iconPath = null;
        int iconIndex = 0;
        if (TryParseIconLocation(data.Value.IconLocation, lnkPath, out string customPath, out int customIndex)
            && File.Exists(customPath) && !IsShortcut(customPath))
        {
            iconPath = customPath;
            iconIndex = customIndex;
        }

        if (iconPath is null && targetPath is null) return null;
        return new ShortcutIconSource
        {
            TargetPath = targetPath,
            IconPath = iconPath,
            IconIndex = iconIndex
        };
    }

    /// <summary>判断文件是否为快捷方式。</summary>
    public static bool IsShortcut(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    private static (string? TargetPath, string? IconLocation)? ReadShortcutData(string lnkPath)
    {
        object? shellObject = null;
        object? shortcutObject = null;
        try
        {
            var shellType = Type.GetTypeFromCLSID(new Guid(ShellClsid));
            if (shellType is null) return null;

            shellObject = Activator.CreateInstance(shellType);
            if (shellObject is null) return null;
            dynamic shell = shellObject;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcutObject = (object)shortcut;
            string? target = (string?)shortcut.TargetPath;
            string? iconLocation = (string?)shortcut.IconLocation;
            return (target, iconLocation);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcutObject is not null)
            {
                try { Marshal.ReleaseComObject(shortcutObject); } catch { /* 忽略 */ }
            }
            if (shellObject is not null)
            {
                try { Marshal.ReleaseComObject(shellObject); } catch { /* 忽略 */ }
            }
        }
    }

    private static bool TryParseIconLocation(string? raw, string lnkPath, out string path, out int index)
    {
        path = string.Empty;
        index = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string s = raw.Trim();
        int comma = s.LastIndexOf(',');
        if (comma >= 0)
        {
            string maybeIndex = s[(comma + 1)..].Trim();
            if (int.TryParse(maybeIndex, out int parsedIndex))
            {
                index = parsedIndex;
                s = s[..comma].Trim();
            }
            else
            {
                // 路径本身可能含逗号，而此时末尾不是合法索引；整串按路径处理。
                index = 0;
            }
        }

        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
        {
            s = s[1..^1].Trim();
        }

        s = Environment.ExpandEnvironmentVariables(s);
        if (string.IsNullOrWhiteSpace(s)) return false;

        if (!Path.IsPathRooted(s))
        {
            string beside = Path.Combine(Path.GetDirectoryName(lnkPath) ?? string.Empty, s);
            string system = Path.Combine(Environment.SystemDirectory, s);
            if (File.Exists(beside)) s = beside;
            else if (File.Exists(system)) s = system;
        }

        if (!File.Exists(s)) return false;
        path = s;
        return true;
    }
}
