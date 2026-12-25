using System;
using System.IO;
using RotoPad.Core.Models;

namespace RotoPad.Core.Paths;

/// <summary>
/// 文件管理器命令行参数构建。纯逻辑、可离线单测。
///
/// 设计要点：
/// 1. 统一由本类生成完整命令行字符串（显式加引号），不使用 ArgumentList——
///    /select,、/L= 这类「前缀 + 带空格路径」的组合若交给 CRT 整段加引号，行为不可控。
/// 2. 路径末尾的反斜杠必须先去掉再加收尾引号：`"C:\dir\"` 会把结尾引号当成转义符，
///    这是 Windows 命令行最常见的坑；盘符根目录（C:\）则整体不加引号。
/// </summary>
public static class FileManagerArgumentBuilder
{
    public const string CustomDefaultTemplate = "{path}";

   /// <summary>把路径安全地包成命令行参数（必要时加引号）。</summary>
    public static string QuotePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "\"\"";
        }

        string p = path.Trim();

   // 盘符根目录（C:\ / C:/）不加引号：加了会被解析成 C:"，反而丢掉结尾
        if (IsDriveRoot(p))
        {
            return p;
        }

   // 末尾反斜杠会转义收尾引号，先去掉（UNC 共享根 \\server\share\ 同样适用）
        p = p.TrimEnd('\\', '/');

   // Windows 文件名不允许双引号；这里防御手工编辑 JSON 带入的脏字符
        p = p.Replace("\"", string.Empty);

        return "\"" + p + "\"";
    }

   /// <summary>是否为盘符根目录（C:\ 或 C:/）。</summary>
    public static bool IsDriveRoot(string path)
    {
        return path.Length == 3
            && char.IsLetter(path[0])
            && path[1] == ':'
            && (path[2] == '\\' || path[2] == '/');
    }

   /// <summary>
   /// 构建打开参数。
   /// <paramref name="reveal"/> 为 true 表示「在文件管理器中定位」：文件取其所在目录，
   /// 资源管理器额外用 /select, 选中该文件。
   /// </summary>
    public static string Build(FileManagerProfile? profile, string? path, bool reveal)
    {
        string original = string.IsNullOrWhiteSpace(path) ? string.Empty : path!.Trim();
        bool isDir = SafeDirectoryExists(original);
        bool isFile = !isDir && SafeFileExists(original);

   // 目录形态的目标：定位文件时取其所在目录。
   // 注意 /select, 必须继续用原始文件路径，否则会退化成「打开目录」。
        string folder = reveal && isFile
            ? (Path.GetDirectoryName(original) ?? original)
            : original;

        switch (profile?.Kind ?? FileManagerKind.SystemDefault)
        {
            case FileManagerKind.TotalCommander:
   // /O 复用实例、/T 新标签、/L= 左窗格路径（参数随版本略有差异，可在自定义模板里改）
                return "/O /T /L=" + QuotePath(folder);

            case FileManagerKind.QDir:
                return QuotePath(folder);

            case FileManagerKind.Custom:
   // 传原始路径：{path} 保留文件本身，{folder} 供不支持选中的管理器使用
                return ExpandTemplate(profile, original);

            case FileManagerKind.Explorer:
            case FileManagerKind.SystemDefault:
            default:
                if (reveal && isFile)
                {
                    return "/select," + QuotePath(original);
                }
                return QuotePath(folder);
        }
    }

   /// <summary>按模板展开占位符；模板为空时等价于 "{path}"。</summary>
    public static string ExpandTemplate(FileManagerProfile? profile, string? path)
    {
        string p = string.IsNullOrWhiteSpace(path) ? string.Empty : path!;

        string template = profile?.ArgumentTemplate ?? string.Empty;
        if (string.IsNullOrWhiteSpace(template))
        {
            template = CustomDefaultTemplate;
        }

        bool isDir = SafeDirectoryExists(p);
        string folder = isDir
            ? p
            : (SafeFileExists(p) ? (Path.GetDirectoryName(p) ?? p) : p);
        string file = isDir ? string.Empty : (Path.GetFileName(p) ?? string.Empty);

        return template
            .Replace("{path}", QuotePath(p))
            .Replace("{folder}", QuotePath(folder))
            .Replace("{file}", file);
    }

   /// <summary>
   /// 「一键打开所有文件夹」的一次性批量参数。
   /// 只有**自定义**文件管理器 + 填了批量模板 + 模板含 <c>{paths}</c> 时才返回非空，
   /// 其余情况一律返回 null，调用方回退到「逐个启动」——这样不支持的第三方程序不会因为多传参数而报错。
   /// </summary>
   /// <remarks>
   /// 盘符根目录（C:\）按 <see cref="QuotePath"/> 的既有约定**不加引号**：<c>"C:\"</c> 的结尾反斜杠会把
   /// 收尾引号转义掉，实际传给程序的是 <c>C:"</c>，反而更错；不带引号时它本身就是一个完整 token，等价且安全。
   /// </remarks>
    public static string? BuildBulk(FileManagerProfile? profile, IReadOnlyList<string>? paths)
    {
        if (profile?.Kind != FileManagerKind.Custom || paths is null || paths.Count == 0)
        {
            return null;
        }

        string template = profile.BulkArgumentTemplate;
        if (string.IsNullOrWhiteSpace(template))
        {
            return null;   // 未配置批量模板 = 不支持，逐个打开
        }

        if (template.IndexOf("{paths}", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return null;   // 模板漏了 {paths} 会把路径整批丢掉，宁可回退逐个
        }

        var quoted = new List<string>(paths.Count);
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                continue;
            }
            quoted.Add(QuotePath(p));
        }

        if (quoted.Count == 0)
        {
            return null;
        }

        return template
            .Replace("{paths}", string.Join(" ", quoted), StringComparison.OrdinalIgnoreCase)
            .Replace("{count}", quoted.Count.ToString(), StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

   /// <summary>编辑器切换文件管理器类型时填充的默认模板。</summary>
    public static string GetDefaultTemplate(FileManagerKind kind)
    {
        return kind switch
        {
            FileManagerKind.TotalCommander => "/O /T /L={folder}",
            FileManagerKind.QDir => "{folder}",
            FileManagerKind.Custom => "{path}",
            _ => "{path}"
        };
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path); }
        catch { return false; }
    }

    private static bool SafeFileExists(string path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && File.Exists(path); }
        catch { return false; }
    }
}
