using System;
using System.Collections.Generic;
using System.IO;
using RotoPad.Core.Models;

namespace RotoPad.Core.Paths;

/// <summary>解析后的列表项（不含 WPF 依赖，便于离线单测）。</summary>
public sealed class ResolvedPathItem
{
    public string Path { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public bool IsDirectory { get; init; }

    public bool Exists { get; init; }

    public bool IsSeparator { get; init; }

   /// <summary>动作里配置的自定义图标；为空表示由 UI 用系统 Shell 图标。</summary>
    public string? Icon { get; init; }
}

/// <summary>
/// 文件夹列表动作的路径解析：环境变量 / ~ 展开、显示名回退、目录与文件判定。
/// 全部为纯逻辑，可在离线测试里直接调用。
/// </summary>
public static class FolderListResolver
{
   /// <summary>
   /// 展开路径：去掉首尾空白与包裹引号 → ~ 展开为用户目录 → %ENV% 展开。
   /// 解析失败（异常）时返回原始字符串，避免一个坏条目拖垮整个列表。
   /// </summary>
    public static string ExpandPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string p = raw.Trim();

   // 用户常从资源管理器「复制为路径」粘贴，会带一对双引号
        if (p.Length >= 2 && p[0] == '"' && p[^1] == '"')
        {
            p = p.Substring(1, p.Length - 2).Trim();
        }

        try
        {
            if (p == "~")
            {
                p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
            else if (p.StartsWith("~\\", StringComparison.Ordinal) || p.StartsWith("~/", StringComparison.Ordinal))
            {
                p = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    p.Substring(2));
            }

            p = Environment.ExpandEnvironmentVariables(p);
        }
        catch
        {
   // 展开失败保留原文，由调用方按「路径不存在」展示
        }

        return p;
    }

   /// <summary>把定义解析为可直接绑定到浮层的条目列表；分隔线与空路径会被保留/跳过。</summary>
    public static IReadOnlyList<ResolvedPathItem> Resolve(FolderListDef? def)
    {
        var list = new List<ResolvedPathItem>();
        if (def?.Items is null)
        {
            return list;
        }

        foreach (var item in def.Items)
        {
            if (item is null)
            {
                continue;
            }

            if (item.Separator)
            {
                list.Add(new ResolvedPathItem { IsSeparator = true });
                continue;
            }

            string path = ExpandPath(item.Path);
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            bool isDir = SafeDirectoryExists(path);
            bool isFile = !isDir && SafeFileExists(path);
            bool exists = isDir || isFile;

   // 失效路径无法靠磁盘判型，但图标仍要正确：按结尾分隔符 / 有无扩展名猜一次。
   // 注意：猜测只影响图标与提示，Exists 必须保持 false。
            if (!exists)
            {
                isDir = LooksLikeDirectory(path);
            }

   // 关闭「允许文件」后，已存在的文件条目在运行时过滤掉；失效路径无法判型，保留并标橙
            if (!def.IncludeFiles && isFile)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(item.DisplayName)
                ? GetFallbackDisplayName(path)
                : item.DisplayName.Trim();

            list.Add(new ResolvedPathItem
            {
                Path = path,
                DisplayName = name,
                IsDirectory = isDir,
                Exists = exists,
                Icon = string.IsNullOrWhiteSpace(item.Icon) ? null : item.Icon
            });
        }

        return list;
    }

   /// <summary>路径最后一段；根目录（如 D:\）没有文件名时回退为完整路径。</summary>
    public static string GetFallbackDisplayName(string path)
    {
        try
        {
            string trimmed = path.TrimEnd('\\', '/');
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? path : name;
        }
        catch
        {
            return path;
        }
    }

   /// <summary>
   /// 失效路径的类型猜测（仅用于决定图标与提示，不改变 Exists）：
   /// 以分隔符结尾、或没有扩展名 → 视为目录；其余视为文件。
   /// </summary>
    public static bool LooksLikeDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string p = path.Trim();
        if (p.EndsWith("\\", StringComparison.Ordinal) || p.EndsWith("/", StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            return string.IsNullOrEmpty(Path.GetExtension(p));
        }
        catch
        {
            return false;
        }
    }

   /// <summary>
   /// 一键打开全部时挑选目标：跳过分隔线与失效路径，再按「文件夹 / 文件」筛选。
   /// 纯逻辑，便于离线断言（真正启动进程在 FileManagerLauncher）。
   /// </summary>
    public static IReadOnlyList<ResolvedPathItem> SelectForBulk(
        IReadOnlyList<ResolvedPathItem>? items, BulkOpenKind kind)
    {
        var list = new List<ResolvedPathItem>();
        if (items is null || kind == BulkOpenKind.None)
        {
            return list;
        }

        foreach (var item in items)
        {
            if (item is null || item.IsSeparator || !item.Exists)
            {
                continue;
            }

            if (kind == BulkOpenKind.Folders ? !item.IsDirectory : item.IsDirectory)
            {
                continue;
            }

            list.Add(item);
        }

        return list;
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return Directory.Exists(path); }
        catch { return false; }
    }

    private static bool SafeFileExists(string path)
    {
        try { return File.Exists(path); }
        catch { return false; }
    }
}
