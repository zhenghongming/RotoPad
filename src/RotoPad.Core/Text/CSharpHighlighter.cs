using System;
using System.Collections.Generic;

namespace RotoPad.Core.Text;

/// <summary>代码 token 类型：决定编辑器用哪种颜色渲染。</summary>
public enum CodeTokenKind
{
   /// <summary>普通标识符（不单独着色，由编辑器用默认前景色）。</summary>
    Plain,
   /// <summary>C# 关键字（if / return / new …）。</summary>
    Keyword,
   /// <summary>类型名（int / string / var / 首字母大写的类名）。</summary>
    Type,
   /// <summary>字符串字面量（含 @"…" / $"…" / """…"""）。</summary>
    String,
   /// <summary>字符字面量（'a'）。</summary>
    Char,
   /// <summary>数字字面量（含 0x / 小数 / 后缀）。</summary>
    Number,
   /// <summary>注释（// 与 /* */）。</summary>
    Comment,
   /// <summary>预处理指令（#r / #load / #if / #region …）。</summary>
    Preprocessor
}

/// <summary>一段需要着色的文本：起始下标 + 长度 + 类型。</summary>
public readonly struct CodeSpan
{
    public CodeSpan(int start, int length, CodeTokenKind kind)
    {
        Start = start;
        Length = length;
        Kind = kind;
    }

    public int Start { get; }

    public int Length { get; }

    public CodeTokenKind Kind { get; }

    public int End => Start + Length;

    public override string ToString() => $"{Kind}@{Start}+{Length}";
}

/// <summary>
/// 零依赖的 C# 词法着色器。
///
/// 为什么自己写而不是引 AvalonEdit / Roslyn：本项目坚持「零外部依赖 + 离线可跑」，
/// 引一个语法高亮库要带上编辑器控件、主题、资源字典一整套；而组合动作里的脚本通常几十行，
/// 只需要「注释 / 字符串 / 数字 / 关键字 / 类型」五类着色，一个单遍扫描器就够。
///
/// 只做**着色**，不做语法校验（真正的编译错误由 Roslyn 在执行时报出）。
/// 返回值是按位置升序、互不重叠的 span 列表；未被任何 span 覆盖的字符用默认色。
///
/// 已知取舍：插值字符串 <c>$"a {x} b"</c> 整体按字符串着色，不细分花括号里的表达式。
/// </summary>
public static class CSharpHighlighter
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "break", "case", "catch", "checked", "class",
        "const", "continue", "default", "delegate", "do", "else", "enum", "event", "explicit",
        "extern", "finally", "fixed", "for", "foreach", "goto", "if", "implicit", "in", "interface",
        "internal", "is", "lock", "namespace", "new", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sealed", "sizeof",
        "stackalloc", "static", "struct", "switch", "throw", "try", "typeof", "unchecked",
        "unsafe", "using", "virtual", "volatile", "while", "yield",
        "get", "set", "init", "value", "record", "with", "when", "global", "nameof", "var"
    };

   /// <summary>内建类型别名与常见框架类型（首字母大写规则之外的补充）。</summary>
    private static readonly HashSet<string> BuiltinTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint",
        "long", "ulong", "short", "ushort", "object", "string", "void", "dynamic",
        "nint", "nuint", "IntPtr", "UIntPtr", "Task", "ValueTask", "Span", "Memory",
        "Guid", "TimeSpan", "DateTime", "DateTimeOffset", "Math", "Convert",
        "Console", "Environment", "Enumerable", "String", "Object", "Array",
        "List", "Dictionary", "HashSet", "Queue", "Stack", "KeyValuePair",
        "JsonSerializer", "JsonDocument", "HttpClient", "XDocument", "XElement",
        "Regex", "File", "Directory", "Path", "Process", "Thread"
    };

   /// <summary>扫描整段代码，返回需着色的片段（按 Start 升序、互不重叠）。</summary>
    public static IReadOnlyList<CodeSpan> Tokenize(string? code)
    {
        var spans = new List<CodeSpan>();
        if (string.IsNullOrEmpty(code))
        {
            return spans;
        }

        int n = code.Length;
        int i = 0;
        bool atLineStart = true;

        while (i < n)
        {
            char c = code[i];

   // ---- 换行：刷新「行首」标记 ----
            if (c == '\r' || c == '\n')
            {
                i++;
                atLineStart = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

   // ---- 预处理指令：行首的 #（#r / #load / #if / #region …）----
            if (c == '#' && atLineStart)
            {
                int start = i;
                i++;
                while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
                {
                    i++;
                }

                spans.Add(new CodeSpan(start, i - start, CodeTokenKind.Preprocessor));
                atLineStart = false;
                continue;
            }

            atLineStart = false;

   // ---- 注释 ----
            if (c == '/' && i + 1 < n && code[i + 1] == '/')
            {
                int start = i;
                while (i < n && code[i] != '\r' && code[i] != '\n')
                {
                    i++;
                }

                spans.Add(new CodeSpan(start, i - start, CodeTokenKind.Comment));
                continue;
            }

            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int start = i;
                i += 2;
                while (i + 1 < n && !(code[i] == '*' && code[i + 1] == '/'))
                {
                    i++;
                }

                i = i + 1 < n ? i + 2 : n;   // 未闭合则吃到结尾
                spans.Add(new CodeSpan(start, i - start, CodeTokenKind.Comment));
                continue;
            }

   // ---- 字符串 ----
   // 原始字符串 """…"""（C# 11）：先判，否则会被普通字符串规则截断
            if (c == '"' && i + 2 < n && code[i + 1] == '"' && code[i + 2] == '"')
            {
                int start = i;
                i += 3;
                while (i + 2 < n && !(code[i] == '"' && code[i + 1] == '"' && code[i + 2] == '"'))
                {
                    i++;
                }

                i = i + 2 < n ? i + 3 : n;
                spans.Add(new CodeSpan(start, i - start, CodeTokenKind.String));
                continue;
            }

   // 逐字 / 插值字符串：@"…"、$"…"、$@"…"、@$"…"
            if (IsVerbatimOrInterpolatedStringStart(code, i))
            {
                int start = i;
                bool verbatim = false;
                while (i < n && (code[i] == '@' || code[i] == '$'))
                {
                    if (code[i] == '@') verbatim = true;
                    i++;
                }

                i++; // 跳过开头的引号
                while (i < n)
                {
                    char ch = code[i];
                    if (verbatim)
                    {
                        if (ch == '"')
                        {
   // 逐字字符串里 "" 表示一个引号
                            if (i + 1 < n && code[i + 1] == '"')
                            {
                                i += 2;
                                continue;
                            }

                            i++;
                            break;
                        }

                        i++;
                    }
                    else
                    {
                        if (ch == '\\')
                        {
                            i += 2;
                            continue;
                        }

                        if (ch == '"')
                        {
                            i++;
                            break;
                        }

                        if (ch == '\r' || ch == '\n')
                        {
                            break; // 普通字符串不跨行，防御性收尾
                        }

                        i++;
                    }
                }

                spans.Add(new CodeSpan(start, Math.Min(i, n) - start, CodeTokenKind.String));
                continue;
            }

   // 普通字符串
            if (c == '"')
            {
                int start = i;
                i++;
                while (i < n)
                {
                    char ch = code[i];
                    if (ch == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (ch == '"')
                    {
                        i++;
                        break;
                    }

                    if (ch == '\r' || ch == '\n')
                    {
                        break;
                    }

                    i++;
                }

                spans.Add(new CodeSpan(start, Math.Min(i, n) - start, CodeTokenKind.String));
                continue;
            }

   // ---- 字符字面量 ----
            if (c == '\'')
            {
                int start = i;
                i++;
                while (i < n)
                {
                    if (code[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (code[i] == '\'')
                    {
                        i++;
                        break;
                    }

                    if (code[i] == '\r' || code[i] == '\n')
                    {
                        break;
                    }

                    i++;
                }

                spans.Add(new CodeSpan(start, Math.Min(i, n) - start, CodeTokenKind.Char));
                continue;
            }

   // ---- 数字 ----
            if (char.IsDigit(c))
            {
                int start = i;
                bool hex = c == '0' && i + 1 < n && (code[i + 1] == 'x' || code[i + 1] == 'X');
                i++;
                while (i < n)
                {
                    char ch = code[i];
                    if (char.IsLetterOrDigit(ch) || ch == '_')
                    {
                        i++;
                        continue;
                    }

   // 小数点 / 指数（仅十进制，且后面还得是数字，避免把 1.ToString 吃掉）
                    if (!hex && ch == '.' && i + 1 < n && char.IsDigit(code[i + 1]))
                    {
                        i++;
                        continue;
                    }

                    if (!hex && (ch == '+' || ch == '-') && i > start && (code[i - 1] == 'e' || code[i - 1] == 'E'))
                    {
                        i++;
                        continue;
                    }

                    break;
                }

                spans.Add(new CodeSpan(start, i - start, CodeTokenKind.Number));
                continue;
            }

   // ---- 标识符 / 关键字 / 类型 ----
            if (char.IsLetter(c) || c == '_' || (c == '@' && i + 1 < n && (char.IsLetter(code[i + 1]) || code[i + 1] == '_')))
            {
                int start = i;
                bool verbatimIdent = c == '@';
                if (verbatimIdent)
                {
                    i++;
                    start = i;
                }

                while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
                {
                    i++;
                }

                string word = code.Substring(start, i - start);
                if (Keywords.Contains(word))
                {
                    spans.Add(new CodeSpan(start, word.Length, CodeTokenKind.Keyword));
                }
                else if (BuiltinTypes.Contains(word) || (word.Length > 1 && char.IsUpper(word[0]) && !verbatimIdent))
                {
   // 首字母大写的标识符按「类型」着色：能覆盖用户自定义类、BCL 类型，
   // 也让 Vars / Notify / Result 这些脚本全局对象有个可辨识的颜色。
                    spans.Add(new CodeSpan(start, word.Length, CodeTokenKind.Type));
                }

                continue;
            }

   // 其它字符（运算符、括号等）：不着色
            i++;
        }

        return spans;
    }

   /// <summary>判断 i 处是否是 @"…" / $"…" / $@"…" / @$"…" 的开头。</summary>
    private static bool IsVerbatimOrInterpolatedStringStart(string code, int i)
    {
        int j = i;
        bool sawAtOrDollar = false;
        while (j < code.Length && (code[j] == '@' || code[j] == '$') && j - i < 2)
        {
            sawAtOrDollar = true;
            j++;
        }

        return sawAtOrDollar && j < code.Length && code[j] == '"';
    }
}
