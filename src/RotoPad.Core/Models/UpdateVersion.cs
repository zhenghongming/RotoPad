using System;
using System.Globalization;

namespace RotoPad.Core.Models;

/// <summary>
/// 版本号解析与比较（用于「检查更新」）：支持 v 前缀、1/2/3/4 段版本号、+build 元数据与 -prerelease 后缀。
/// 规则：主版本数值更高即更新；核心版本相同时，正式版高于预发布版。
/// </summary>
public static class UpdateVersion
{
    /// <summary>把版本文本规整成显示形式（去掉前导 v、+元数据；保留 -预发布后缀）。无法解析时返回原文本去空白。</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string s = text.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        return s.Trim();
    }

    /// <summary>候选版本是否严格新于当前版本；任一版本无法解析返回 false（宁可漏报，不误报）。</summary>
    public static bool IsNewer(string? current, string? candidate)
    {
        if (!TryParse(current, out var curVersion, out bool curPre) ||
            !TryParse(candidate, out var newVersion, out bool newPre))
        {
            return false;
        }

        int cmp = newVersion.CompareTo(curVersion);
        if (cmp != 0) return cmp > 0;

   // 核心版本相同：正式版比预发布版新；同为预览版时按后缀比较（ordinal，简单稳定）
        if (curPre != newPre) return !newPre;
        if (!curPre && !newPre) return false;

        string curSuffix = ExtractSuffix(current);
        string newSuffix = ExtractSuffix(candidate);
        return string.Compare(newSuffix, curSuffix, StringComparison.OrdinalIgnoreCase) > 0;
    }

    /// <summary>
    /// 解析版本文本：版本核心统一补成 4 段（Major.Minor.Build.Revision）便于比较；
    /// 识别 -预发布后缀（如 0.2.0-beta.1）。
    /// </summary>
    public static bool TryParse(string? text, out Version version, out bool isPrerelease)
    {
        version = new Version(0, 0, 0, 0);
        isPrerelease = false;

        string s = Normalize(text);
        if (s.Length == 0) return false;

        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            isPrerelease = true;
            s = s[..dash];
        }

        if (s.Length == 0) return false;

        string[] parts = s.Split('.');
        if (parts.Length < 1 || parts.Length > 4) return false;

        int[] nums = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 0)
            {
                return false;
            }
            nums[i] = n;
        }

        version = new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }

    private static string ExtractSuffix(string? text)
    {
        string s = Normalize(text);
        int dash = s.IndexOf('-');
        return dash >= 0 && dash < s.Length - 1 ? s[(dash + 1)..] : string.Empty;
    }
}
