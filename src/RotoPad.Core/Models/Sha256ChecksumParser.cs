using System.Text.RegularExpressions;

namespace RotoPad.Core.Models;

/// <summary>
/// 解析 Release 中的 SHA256 校验文本，按资产文件名精确查找对应的 64 位十六进制哈希。
/// 兼容常见格式：sha256sum（<c>&lt;hash&gt;  name</c> / <c>&lt;hash&gt; *name</c>）、
/// PowerShell Get-FileHash 默认表格（Algorithm / Hash / Path 列）、Format-List 多行块，
/// 以及仅含单个裸哈希值的 .sha256 小文件。纯逻辑、不依赖网络，便于离线单元测试。
/// </summary>
public static class Sha256ChecksumParser
{
    private static readonly Regex ListHashRegex = new(@"^\s*Hash\s*[:=]\s*(?<hash>[0-9a-fA-F]{64})\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ListPathRegex = new(@"^\s*(?:Path|FullName)\s*[:=]\s*(?<path>.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>判断字符串是否为合法的 64 位十六进制 SHA256。</summary>
    public static bool IsValidHex64(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string s = value.Trim();
        if (s.Length != 64) return false;
        foreach (char c in s)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        return true;
    }

    /// <summary>
    /// 尝试提取 <paramref name="assetName"/> 对应的 SHA256（返回大写十六进制）。
    /// 找不到该文件的条目或文件为空返回 false——调用方不应把 false 当作“校验通过”。
    /// </summary>
    public static bool TryParseExpectedHash(string? text, string? assetName, out string expectedHash)
    {
        expectedHash = string.Empty;
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(assetName)) return false;

        string targetName = assetName.Trim();
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // 1) Format-List 块（Hash : ... 随后若干行内出现 Path : ...）
        for (int i = 0; i < lines.Length; i++)
        {
            var hm = ListHashRegex.Match(lines[i]);
            if (!hm.Success) continue;
            string hash = hm.Groups["hash"].Value.ToUpperInvariant();
            int limit = Math.Min(lines.Length, i + 8);
            for (int j = i + 1; j < limit; j++)
            {
   // 遇到下一条记录的 Hash / Algorithm 行必须停止，不能把下一条记录的 Path 配给当前 Hash
                if (ListHashRegex.IsMatch(lines[j])) break;
                string trimmedLine = lines[j].TrimStart();
                if (trimmedLine.StartsWith("Algorithm", StringComparison.OrdinalIgnoreCase)) break;

                var pm = ListPathRegex.Match(lines[j]);
                if (!pm.Success) continue;
                if (NameMatches(pm.Groups["path"].Value, targetName))
                {
                    expectedHash = hash;
                    return true;
                }
            }
        }

        // 2) 单行内同时含 64 位哈希与文件名（sha256sum、Get-FileHash 表格行均可）
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string? hash = tokens.FirstOrDefault(t => IsValidHex64(t))?.ToUpperInvariant();
            if (hash is null) continue;

            // 在剩余 token 里找与目标文件名匹配的项（支持 "*file.zip" 或引号包裹或完整路径）
            foreach (string token in tokens)
            {
                if (ReferenceEquals(token, hash) || string.Equals(token, hash, StringComparison.OrdinalIgnoreCase)) continue;
                if (NameMatches(token, targetName))
                {
                    expectedHash = hash;
                    return true;
                }
            }
        }

        // 3) 整份文件只有一个裸哈希值（无文件名，常见于单资产 xxx.sha256）
        string trimmed = text.Trim();
        if (IsValidHex64(trimmed))
        {
            expectedHash = trimmed.ToUpperInvariant();
            return true;
        }

        return false;
    }

    private static bool NameMatches(string? rawToken, string targetName)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return false;
        string t = rawToken.Trim().Trim('"', '\'');
        if (t.StartsWith('*')) t = t[1..].Trim();
        t = t.Trim('"', '\'');
        if (t.Length == 0) return false;

        string fileName = Path.GetFileName(t.Replace('\\', '/'));
        return string.Equals(fileName, targetName, StringComparison.OrdinalIgnoreCase)
               || string.Equals(t, targetName, StringComparison.OrdinalIgnoreCase);
    }
}
