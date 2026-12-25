using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RotoPad.Core.Text;

/// <summary>
/// 纯文本处理操作集合。
/// 全部为纯函数、零 Windows/UI 依赖，便于在离线引擎与单元测试中直接复用与验证。
/// 由 App 层的 TextProcessModule 调用；单元测试直接调用本类方法。
/// </summary>
public static class TextProcessOps
{
   // gb2312/gbk 等代码页在 .NET 默认不包含，需注册 CodePages 提供器。
   // 注册逻辑收敛到 CodePagesEncodings（进程内只注册一次），应用启动与各处取编码前都会确保它已执行，
   // 不再依赖「本类静态构造已经跑过」这个隐含前提。
    static TextProcessOps()
    {
        CodePagesEncodings.EnsureRegistered();
    }

   // ---------------- 大小写 / 反转 / 空白 ----------------

    public static string ToUpper(string s) => s.ToUpperInvariant();

    public static string ToLower(string s) => s.ToLowerInvariant();

    public static string Reverse(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var arr = s.ToCharArray();
        System.Array.Reverse((System.Array)arr);
        return new string(arr);
    }

    public static string Trim(string s, string? mode)
    {
        mode = (mode ?? "all").Trim().ToLowerInvariant();
        return mode switch
        {
            "start" or "left" => s.TrimStart(),
            "end" or "right" => s.TrimEnd(),
            _ => s.Trim()
        };
    }

   // ---------------- 截取 / 替换 / 增删 ----------------

    public static string Substring(string s, int start, int? length)
    {
        if (start < 0) start = 0;
        if (start >= s.Length) return string.Empty;
        if (length is null || length < 0) return s.Substring(start);
        int len = System.Math.Min(length.Value, s.Length - start);
        return s.Substring(start, len);
    }

    public static string Replace(string s, string oldValue, string newValue)
    {
        if (oldValue.Length == 0) return s;
        return s.Replace(oldValue, newValue);
    }

    public static string Remove(string s, int start, int? count)
    {
        if (start < 0 || start >= s.Length) return s;
        int len = count is null || count < 0
            ? s.Length - start
            : System.Math.Min(count.Value, s.Length - start);
        return s.Remove(start, len);
    }

    public static string Insert(string s, int index, string text) =>
        (index < 0 || index > s.Length) ? s : s.Insert(index, text);

    public static string Append(string s, string text) => s + text;

    public static string Prepend(string s, string text) => text + s;

   // ---------------- 编码 / 解码 ----------------

    public static string UrlEncode(string s) => Uri.EscapeDataString(s);

    public static string UrlDecode(string s) => Uri.UnescapeDataString(s);

    public static string HtmlEncode(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&#39;"); break;
                default:
                    if (c > 127) sb.Append("&#").Append((int)c).Append(';');
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    public static string HtmlDecode(string s)
    {
        if (!s.Contains('&')) return s;
        var sb = new StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '&')
            {
                int end = s.IndexOf(';', i);
                if (end > i + 1)
                {
                    string ent = s.Substring(i + 1, end - i - 1);
                    string? decoded = DecodeEntity(ent);
                    if (decoded is not null)
                    {
                        sb.Append(decoded);
                        i = end + 1;
                        continue;
                    }
                }
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string? DecodeEntity(string ent)
    {
        if (ent == "amp") return "&";
        if (ent == "lt") return "<";
        if (ent == "gt") return ">";
        if (ent == "quot") return "\"";
        if (ent == "apos" || ent == "#39") return "'";
        if (ent.StartsWith("#x", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(ent.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
                return ((char)v).ToString();
        }
        else if (ent.StartsWith("#"))
        {
            if (int.TryParse(ent.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return ((char)v).ToString();
        }
        return null;
    }

    public static string Base64Encode(string s) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    public static string Base64Decode(string s)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(s.Trim()));
        }
        catch (FormatException)
        {
            return s;
        }
    }

    public static string EscapeJson(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u");
                        sb.Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    public static string UnescapeUnicode(string s)
    {
        if (!s.Contains("\\u") && !s.Contains("\\n") && !s.Contains("\\t"))
            return s;
        var sb = new StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                switch (n)
                {
                    case 'u':
                        if (i + 6 <= s.Length &&
                            int.TryParse(s.Substring(i + 2, 4), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out int cp))
                        {
                            sb.Append((char)cp);
                            i += 6;
                            continue;
                        }
                        break;
                    case 'n': sb.Append('\n'); i += 2; continue;
                    case 't': sb.Append('\t'); i += 2; continue;
                    case 'r': sb.Append('\r'); i += 2; continue;
                    case '"': sb.Append('"'); i += 2; continue;
                    case '\\': sb.Append('\\'); i += 2; continue;
                }
            }
            sb.Append(s[i]);
            i++;
        }
        return sb.ToString();
    }

    public static string ConvertEncoding(string s, string fromName, string toName)
    {
        Encoding from = ParseEncoding(fromName, Encoding.UTF8);
        Encoding to = ParseEncoding(toName, CodePagesEncodings.GetEncoding("gb2312", Encoding.UTF8));
        byte[] bytes = from.GetBytes(s);
        return to.GetString(bytes);
    }

    private static Encoding ParseEncoding(string name, Encoding fallback) =>
        CodePagesEncodings.GetEncoding(name, fallback);

   // ---------------- 行处理 ----------------

    public static string RemoveBlankLines(string s)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n');
        var kept = new List<string>();
        foreach (var line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line)) kept.Add(line);
        }
        return string.Join("\n", kept);
    }

    public static string MergeBlankLines(string s)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>();
        bool prevBlank = false;
        foreach (var line in lines)
        {
            bool blank = string.IsNullOrWhiteSpace(line);
            if (blank)
            {
                if (prevBlank) continue;
                prevBlank = true;
                outLines.Add(string.Empty);
            }
            else
            {
                prevBlank = false;
                outLines.Add(line);
            }
        }
        return string.Join("\n", outLines);
    }

    public static string SortLines(string s, bool descending)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n').ToList();
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        if (descending) lines.Reverse();
        return string.Join("\n", lines);
    }

    public static string ReverseLines(string s)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n');
        System.Array.Reverse((System.Array)lines);
        return string.Join("\n", lines);
    }

    public static string ToTitleCase(string s) =>
        CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());

   // ---------------- JSON 格式化 ----------------

    public static string FormatJson(string s)
    {
        try
        {
            using var doc = JsonDocument.Parse(s);
            return JsonSerializer.Serialize(doc.RootElement,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
   // 默认 JavaScriptEncoder 会把中文等非 ASCII 转义成 \uXXXX，格式化后不可读；
   // 用 UnsafeRelaxedJsonEscaping 让中文原样保留（仅转义控制字符）。
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
        }
        catch
        {
            return s;
        }
    }

   // ---------------- 哈希 ----------------

    public static string Md5(string s) => Hash(s, MD5.Create());

    public static string Sha1(string s) => Hash(s, SHA1.Create());

    public static string Sha256(string s) => Hash(s, SHA256.Create());

    private static string Hash(string s, HashAlgorithm algo)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            byte[] hash = algo.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
        finally
        {
            algo.Dispose();
        }
    }

   // ---------------- 补齐 ----------------

    public static string PadLeft(string s, int width, char padChar) =>
        s.PadLeft(width, padChar == '\0' ? ' ' : padChar);

    public static string PadRight(string s, int width, char padChar) =>
        s.PadRight(width, padChar == '\0' ? ' ' : padChar);

   // ---------------- 环境变量 ----------------

    public static string ExpandEnvVars(string s) => Environment.ExpandEnvironmentVariables(s);

   // ---------------- 中文数字互转 ----------------

    private static readonly char[] CAP_DIGITS = { '零', '壹', '贰', '叁', '肆', '伍', '陆', '柒', '捌', '玖' };
    private static readonly char[] SIMPLE_DIGITS = { '零', '一', '二', '三', '四', '五', '六', '七', '八', '九' };
   // 位置单位（从右往左，0 基）：个/十/百/千/万/十/百/千/亿/十/百/千/兆
    private static readonly char[] CAP_POS_UNIT =
        { '\0', '拾', '佰', '仟', '万', '拾', '佰', '仟', '亿', '拾', '佰', '仟', '兆' };
    private static readonly char[] SIMPLE_POS_UNIT =
        { '\0', '十', '百', '千', '万', '十', '百', '千', '亿', '十', '百', '千', '兆' };

   /// <summary>金额数字转中文大写（人民币：壹贰叁…圆角分）。</summary>
    public static string NumberToChineseCapital(decimal number)
    {
        if (number == 0) return "零元整";
        bool negative = number < 0;
        if (negative) number = -number;

        long integerPart = (long)System.Math.Floor(number);
        int decimalPart = (int)System.Math.Round((number - integerPart) * 100);
        if (decimalPart == 100) { decimalPart = 0; integerPart += 1; }

        var sb = new StringBuilder();
        string intChinese = IntegerToChinese(integerPart, CAP_DIGITS, CAP_POS_UNIT);
        if (integerPart != 0) sb.Append(intChinese).Append('元');

        int jiao = decimalPart / 10;
        int fen = decimalPart % 10;
        if (jiao == 0 && fen == 0)
        {
            if (integerPart != 0) sb.Append('整');
        }
        else
        {
            if (jiao > 0) sb.Append(CAP_DIGITS[jiao]).Append('角');
            else if (integerPart != 0) sb.Append('零');
            if (fen > 0) sb.Append(CAP_DIGITS[fen]).Append('分');
        }

        if (negative) sb.Insert(0, "负");
        return sb.ToString();
    }

   /// <summary>数字转中文（简体：一二三四…十百千万亿）。</summary>
    public static string NumberToChineseSimple(decimal number)
    {
        if (number == 0) return "零";
        bool negative = number < 0;
        if (negative) number = -number;

        long integerPart = (long)System.Math.Floor(number);
        decimal frac = number - integerPart;

        var sb = new StringBuilder();
        sb.Append(IntegerToChinese(integerPart, SIMPLE_DIGITS, SIMPLE_POS_UNIT));
        if (frac > 0)
        {
   // 取出小数部分（最多 4 位有效数字）逐位转中文
            string fracStr = frac.ToString("0.################", CultureInfo.InvariantCulture);
            int dot = fracStr.IndexOf('.');
            if (dot >= 0)
            {
                sb.Append('点');
                for (int i = dot + 1; i < fracStr.Length; i++)
                {
                    int d = fracStr[i] - '0';
                    sb.Append(SIMPLE_DIGITS[d]);
                }
            }
        }
        if (negative) sb.Insert(0, "负");
        return sb.ToString();
    }

   /// <summary>中文数字转数值（支持简体/大写数字与十百千万亿兆，以及「点」小数）。失败返回 null。</summary>
    public static decimal? ChineseToNumber(string cn)
    {
        if (string.IsNullOrWhiteSpace(cn)) return null;
        string s = cn.Trim();
        bool negative = false;
        if (s.StartsWith("负") || s.StartsWith("-"))
        {
            negative = true;
            s = s.Substring(1).Trim();
        }

   // 财务数字/异体字归一为简体（含大写单位 拾/佰/仟 → 十/百/千）
        s = s.Replace('壹', '一').Replace('贰', '二').Replace('叁', '三').Replace('肆', '四')
             .Replace('伍', '五').Replace('陆', '六').Replace('柒', '七').Replace('捌', '八')
             .Replace('玖', '九').Replace('〇', '零').Replace('两', '二')
             .Replace('拾', '十').Replace('佰', '百').Replace('仟', '千');

        int dot = s.IndexOf('点');
        string intPart = dot >= 0 ? s.Substring(0, dot) : s;
        string? fracPart = dot >= 0 ? s.Substring(dot + 1) : null;

        long? intVal = ParseChineseInteger(intPart);
        if (intVal is null) return null;
        decimal result = intVal.Value;
        if (fracPart is not null)
        {
            foreach (char c in fracPart)
            {
                int d = SimpleDigitValue(c);
                if (d < 0) return null;
                result = result * 10 + d;
            }
   // 缩小回小数（fracPart 位数）
            result /= (decimal)System.Math.Pow(10, fracPart.Length);
        }

        return negative ? -result : result;
    }

    private static long? ParseChineseInteger(string s)
    {
        if (s.Length == 0) return 0;
        long total = 0;
        long section = 0; // 当前 万/亿 小组累计
        long num = 0;   // 当前小数字（遇到单位时结算）
        foreach (char c in s)
        {
            int digit = SimpleDigitValue(c);
            if (digit >= 0)
            {
                num = digit;
                continue;
            }

            switch (c)
            {
                case '十': section += (num == 0 ? 1 : num) * 10; num = 0; break;
                case '百': section += (num == 0 ? 1 : num) * 100; num = 0; break;
                case '千': section += (num == 0 ? 1 : num) * 1000; num = 0; break;
                case '万': section += num; total += section * 10000; section = 0; num = 0; break;
                case '亿': section += num; total += section * 100000000; section = 0; num = 0; break;
                case '兆': section += num; total += section * 1000000000000L; section = 0; num = 0; break;
                default: return null; // 非法字符
            }
        }
        total += section + num;
        return total;
    }

    private static int SimpleDigitValue(char c) => c switch
    {
        '零' or '〇' => 0,
        '一' => 1,
        '二' or '两' => 2,
        '三' => 3,
        '四' => 4,
        '五' => 5,
        '六' => 6,
        '七' => 7,
        '八' => 8,
        '九' => 9,
        _ => -1
    };

    private static string IntegerToChinese(long n, char[] digits, char[] posUnit)
    {
        if (n == 0) return string.Empty;
        char[] chars = n.ToString().ToCharArray();
        int len = chars.Length;
        var sb = new StringBuilder();
        bool zero = false;
        for (int i = 0; i < len; i++)
        {
            int d = chars[i] - '0';
            int pos = len - 1 - i;
            if (d == 0)
            {
                zero = true;
                continue;
            }
            if (zero && sb.Length > 0)
            {
                sb.Append('零');
                zero = false;
            }
            sb.Append(digits[d]);
            if (pos < posUnit.Length && posUnit[pos] != '\0')
            {
                sb.Append(posUnit[pos]);
            }
        }
        return sb.ToString();
    }
}
