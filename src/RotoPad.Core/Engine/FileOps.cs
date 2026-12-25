using System;
using System.IO;

namespace RotoPad.Core.Engine;

/// <summary>
/// 文件/目录复制与移动（纯逻辑，可在离线测试中直接验证）。
/// 相对 .NET 原生的 <see cref="File.Copy"/> / <see cref="File.Move"/>（仅文件），
/// 本类在 source 为目录时递归处理整个目录树，使 FileOperation 模块对文件与目录一视同仁。
/// </summary>
public static class FileOps
{
   /// <summary>
   /// 复制 source 到 dest。
   /// - source 为文件：等价于 <see cref="File.Copy"/>(overwrite 控制覆盖)。
   /// - source 为目录：递归复制整个目录树到 dest（dest 不存在则创建；已存在则合并）。
   /// - 防护：源与目标为同一路径、或（目录操作时）目标位于源目录内部 → 抛 <see cref="IOException"/>，不做任何改动。
   /// </summary>
    public static void Copy(string source, string dest, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(dest))
        {
            throw new ArgumentException("source 与 dest 均不能为空");
        }

        bool isDirectory = Directory.Exists(source);
        EnsureSafePaths(source, dest, isDirectory);

        if (isDirectory)
        {
            CopyDirectory(source, dest, overwrite);
        }
        else
        {
            File.Copy(source, dest, overwrite);
        }
    }

   /// <summary>
   /// 移动 source 到 dest。
   /// - source 为文件：等价于 <see cref="File.Move"/>(overwrite 控制覆盖)。
   /// - source 为目录：优先 <see cref="Directory.Move"/>；若跨卷导致失败，回退为递归复制 + 删除源目录。
   ///   目标已存在时：overwrite=true 先删除目标再移动；overwrite=false 抛 <see cref="IOException"/>。
   /// - 防护：源与目标为同一路径、或（目录操作时）目标位于源目录内部 → 抛 <see cref="IOException"/>，不做任何改动
   ///   （否则 overwrite=true 会先把源目录整树删掉）。
   /// </summary>
    public static void Move(string source, string dest, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(dest))
        {
            throw new ArgumentException("source 与 dest 均不能为空");
        }

        bool isDirectory = Directory.Exists(source);
        EnsureSafePaths(source, dest, isDirectory);

        if (isDirectory)
        {
            if (Directory.Exists(dest))
            {
                if (!overwrite)
                {
                    throw new IOException($"目标目录已存在且未允许覆盖：{dest}");
                }

                Directory.Delete(dest, true);
            }

            try
            {
                Directory.Move(source, dest);
            }
            catch (IOException) when (Directory.Exists(source) && !Directory.Exists(dest))
            {
   // 跨卷移动失败：复制后删除源目录作为回退。
                CopyDirectory(source, dest, overwrite);
                Directory.Delete(source, true);
            }
        }
        else
        {
            File.Move(source, dest, overwrite);
        }
    }

    private static void CopyDirectory(string source, string dest, bool overwrite)
    {
        Directory.CreateDirectory(dest);

        foreach (var file in Directory.GetFiles(source))
        {
            string name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(dest, name), overwrite);
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
   // 跳过重解析点（符号链接 / junction 等），避免其成环导致无限递归
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            string name = Path.GetFileName(dir);
            CopyDirectory(dir, Path.Combine(dest, name), overwrite);
        }
    }

   /// <summary>
   /// 路径防护：规范化（绝对路径、去尾部分隔符）后比较 source 与 dest，拒绝两类会丢数据/失控的操作，
   /// 抛 <see cref="IOException"/> 且不做任何改动：
   /// 1) 源与目标相同（含仅大小写 / 尾部分隔符不同）——否则 Move(overwrite=true) 会先整树删掉源目录再移动；
   /// 2) 目录操作且目标位于源目录内部——否则 Copy 会递归复制自身直到路径过长，Move 会先删掉子目录再失败。
   /// </summary>
    private static void EnsureSafePaths(string source, string dest, bool isDirectory)
    {
   // 字面路径比较会被 junction / symlink 绕过（alias → src\sub 看起来在 src 外，实际写入源树）。
        // 比较前解析已有路径段的最终重解析目标。
        string src = ResolveRealPath(NormalizePath(source));
        string dst = ResolveRealPath(NormalizePath(dest));
        var cmp = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(src, dst, cmp))
        {
            throw new IOException($"源与目标为同一路径，已拒绝操作：{source}");
        }

        if (!isDirectory)
        {
            return;
        }

   // 目标位于源目录内部：dest 以 "source + 分隔符" 开头（source 为根目录时本身已带分隔符）
        char sep = Path.DirectorySeparatorChar;
        string prefix = src[src.Length - 1] == sep ? src : src + sep;
        if (dst.StartsWith(prefix, cmp))
        {
            throw new IOException($"目标不能位于源目录内部（否则会递归复制/丢失数据），已拒绝操作：{source} → {dest}");
        }

   // 目标是源目录的上级目录：Move(overwrite=true) 会先整树删掉这个上级目录——连同源目录本身一起没了
        string dstPrefix = dst[dst.Length - 1] == sep ? dst : dst + sep;
        if (src.StartsWith(dstPrefix, cmp))
        {
            throw new IOException($"目标不能是源目录的上级目录（否则会连源目录一起删除），已拒绝操作：{source} → {dest}");
        }
    }

   /// <summary>规范化路径：转为绝对路径，并去掉末尾分隔符（根目录如 C:\ 或 / 除外）。</summary>
    private static string NormalizePath(string p)
    {
        string full = Path.GetFullPath(p);
        int rootLen = (Path.GetPathRoot(full) ?? string.Empty).Length;
        while (full.Length > rootLen)
        {
            char last = full[full.Length - 1];
            if (last != Path.DirectorySeparatorChar && last != Path.AltDirectorySeparatorChar)
            {
                break;
            }

            full = full.Substring(0, full.Length - 1);
        }

        return full;
    }

    private static string ResolveRealPath(string fullPath)
    {
        string current = fullPath;
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (int pass = 0; pass < 32; pass++)
        {
            string next = ResolveExistingLinksOnce(current);
            if (string.Equals(next, current, cmp)) return current;
            current = next;
        }

        return current;
    }

    private static string ResolveExistingLinksOnce(string fullPath)
    {
        string? root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root)) return fullPath;

        string[] parts = fullPath.Substring(root.Length).Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        string current = root;
        foreach (string part in parts)
        {
            string candidate = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(candidate)
                ? new DirectoryInfo(candidate)
                : new FileInfo(candidate);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                FileSystemInfo? target = null;
                try { target = info.ResolveLinkTarget(returnFinalTarget: true); }
                catch { /* 链接目标不可解析时按字面路径继续 */ }
                if (target is not null)
                {
                    current = NormalizePath(target.FullName);
                    continue;
                }
            }

            current = candidate;
        }

        return current;
    }
}
