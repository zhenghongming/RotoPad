using System;
using System.Text.RegularExpressions;
using System.Windows;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 文本动作模板变量展开器。
/// 支持 {date}/{time}/{datetime}/{clip}/{clipboard} 以及任意 .NET 日期格式（如 {yyyy-MM-dd HH:mm}）。
/// 剪贴板读取会尽量回到 UI 线程（Clipboard 要求 STA），失败则回退为空串。
/// </summary>
public static class TextTemplateExpander
{
    private static readonly Regex Token = new(@"\{\s*([^{}]+?)\s*\}", RegexOptions.Compiled);

    public static string Expand(string? template)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        var now = DateTime.Now;
        return Token.Replace(template, m =>
        {
            string inner = m.Groups[1].Value.Trim();
            return Resolve(inner, now, m.Value);
        });
    }

    private static string Resolve(string inner, DateTime now, string fallback)
    {
        switch (inner.ToLowerInvariant())
        {
            case "date":
                return now.ToString("yyyy-MM-dd");
            case "time":
                return now.ToString("HH:mm:ss");
            case "datetime":
                return now.ToString("yyyy-MM-dd HH:mm:ss");
            case "clip":
            case "clipboard":
                return SafeClipboardGet();
            default:
   // 未知别名当作 .NET 日期格式尝试；格式非法则保留原字面量。
                try
                {
   // 归一化：将单字母数值说明符（H/h/M/m/d/s/y）补成双字母，保证输出定长，
   // 避免出现 2026-8-4 20:4:26 这类缩短格式（用户期望 2026-08-14 20:04:26）。
                    return now.ToString(NormalizeDatePadding(inner));
                }
                catch
                {
                    return fallback;
                }
        }
    }

   /// <summary>
   /// 将自定义日期格式中的单字母数值说明符补成双字母定长形式（H/h/M/m/d/s/y），
   /// 避免输出不补零的缩短格式。已为双字母/三字母（MMM/MMMM/yyyy 等）或位于引号字面量内的片段保持原样。
   /// </summary>
    private static string NormalizeDatePadding(string fmt)
    {
        var sb = new System.Text.StringBuilder(fmt.Length * 2);
        int i = 0;
        while (i < fmt.Length)
        {
            char c = fmt[i];
   // 引号（单/双）内的字面量原样保留，不做归一。
            if (c == '\'' || c == '"')
            {
                sb.Append(c);
                i++;
                while (i < fmt.Length && fmt[i] != c)
                {
                    sb.Append(fmt[i]);
                    i++;
                }

                if (i < fmt.Length)
                {
                    sb.Append(fmt[i]); // 闭合引号
                    i++;
                }

                continue;
            }

            char lower = char.ToLowerInvariant(c);
            if (lower is 'h' or 'm' or 'd' or 's' or 'y')
            {
                int start = i;
                while (i < fmt.Length && fmt[i] == c)
                {
                    i++;
                }

                int len = i - start;
   // 仅单字母补成双字母；MMM/MMMM/yyyy 等多字母保持原样（月份名/年份等）。
                sb.Append(len == 1 ? new string(c, 2) : new string(c, len));
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        return sb.ToString();
    }

    internal static string SafeClipboardGet()
    {
        try
        {
            if (System.Windows.Application.Current?.Dispatcher is { } disp)
            {
                return disp.Invoke(() => System.Windows.Clipboard.GetText());
            }

            return System.Windows.Clipboard.GetText();
        }
        catch
        {
            return string.Empty;
        }
    }
}
