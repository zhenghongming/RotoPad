using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RotoPad.Core.Engine;

/// <summary>
/// 轻量、零依赖的 C# 风格表达式求值器（用于 `$=` 表达式）。
/// 支持：数字(int/double)、字符串、布尔、null、变量、一元/二元运算、比较、逻辑、
/// 括号、成员访问(.Length/.Count)、索引([i])、以及一组内置函数。
/// 不引入 DynamicExpresso / Roslyn 等 NuGet，离线可用。
/// </summary>
public static class ExpressionEngine
{
    public static object? Eval(string expression, IDictionary<string, object?> variables)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return null;
        }

        var tokens = Tokenize(expression);
        var parser = new Parser(tokens, variables);
        var result = parser.ParseExpression();
        if (!parser.AtEnd)
        {
            throw new Exception($"表达式存在多余内容：'{parser.Peek().Text}'");
        }

        return result;
    }

   // ---------------- 词法 ----------------
    private enum Tk { Number, String, Ident, Bool, Null, Op, LParen, RParen, LBracket, RBracket, Dot, Comma, Eof }

    private readonly record struct Token(Tk Kind, string Text, object? Value)
    {
        public override string ToString() => Kind == Tk.Eof ? "<EOF>" : Text;
    }

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        int i = 0;
        int n = s.Length;
        while (i < n)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

   // 字符串
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < n && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < n)
                    {
                        char e = s[i + 1];
                        sb.Append(e switch
                        {
                            'n' => '\n',
                            't' => '\t',
                            'r' => '\r',
                            '\\' => '\\',
                            '"' => '"',
                            _ => e
                        });
                        i += 2;
                    }
                    else
                    {
                        sb.Append(s[i]);
                        i++;
                    }
                }

                i++; // 跳过 closing "
                tokens.Add(new Token(Tk.String, sb.ToString(), sb.ToString()));
                continue;
            }

   // 数字
            if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(s[i + 1])))
            {
                int start = i;
                while (i < n && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                if (i < n && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (i < n && (s[i] == '+' || s[i] == '-')) i++;
                    while (i < n && char.IsDigit(s[i])) i++;
                }

                string num = s.Substring(start, i - start);
                if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                {
                    throw new Exception($"无效数字：{num}");
                }

                tokens.Add(new Token(Tk.Number, num, d));
                continue;
            }

   // 标识符 / 关键字（同时支持 `@name` 写法，与 ValueResolver 的 @ 直接引用一致）
            if (char.IsLetter(c) || c == '_' || (c == '@' && i + 1 < n && (char.IsLetter(s[i + 1]) || s[i + 1] == '_')))
            {
                if (c == '@') i++; // 跳过 @，仅取变量名
                int start = i;
                while (i < n && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                string word = s.Substring(start, i - start);
                if (word == "true" || word == "false")
                {
                    tokens.Add(new Token(Tk.Bool, word, word == "true"));
                }
                else if (word == "null")
                {
                    tokens.Add(new Token(Tk.Null, word, null));
                }
                else
                {
                    tokens.Add(new Token(Tk.Ident, word, null));
                }

                continue;
            }

   // 运算符（多字符优先）
            string? op = TryReadOperator(s, ref i);
            if (op is not null)
            {
                tokens.Add(new Token(Tk.Op, op, op));
                continue;
            }

            switch (c)
            {
                case '(':
                    tokens.Add(new Token(Tk.LParen, "(", null));
                    i++;
                    continue;
                case ')':
                    tokens.Add(new Token(Tk.RParen, ")", null));
                    i++;
                    continue;
                case '[':
                    tokens.Add(new Token(Tk.LBracket, "[", null));
                    i++;
                    continue;
                case ']':
                    tokens.Add(new Token(Tk.RBracket, "]", null));
                    i++;
                    continue;
                case '.':
                    tokens.Add(new Token(Tk.Dot, ".", null));
                    i++;
                    continue;
                case ',':
                    tokens.Add(new Token(Tk.Comma, ",", null));
                    i++;
                    continue;
                default:
                    throw new Exception($"无法识别的字符：'{c}'");
            }
        }

        tokens.Add(new Token(Tk.Eof, string.Empty, null));
        return tokens;
    }

    private static string? TryReadOperator(string s, ref int i)
    {
   // 按长度从长到短尝试
        string[] two = { "&&", "||", "==", "!=", "<=", ">=" };
        foreach (var t in two)
        {
            if (s.AsSpan(i).StartsWith(t))
            {
                i += 2;
                return t;
            }
        }

        char c = s[i];
        if (c == '=')
        {
   // 单等号 = 视为相等比较（与 == 等价），更贴合用户直觉，
   // 避免 "x=1" 这类写法抛「无法识别的字符：'='」。
            i++;
            return "==";
        }

        if ("+-*/%<>!".IndexOf(c) >= 0)
        {
            i++;
            return c.ToString();
        }

        return null;
    }

   // ---------------- 语法 ----------------
    private class Parser
    {
        private readonly List<Token> _tokens;
        private readonly IDictionary<string, object?> _vars;
        private int _pos;

   /// <summary>短路跳过态：`a || b` 的 a 为真（或 `a && b` 的 a 为假）时，右侧只做语法解析、
   /// 不做任何求值——除法、函数调用、成员访问都不执行，避免本不该求值的一侧抛异常
   /// （如 `@n != 0 && 10 / @n > 0`）。</summary>
        private bool _skipEval;

        public Parser(List<Token> tokens, IDictionary<string, object?> vars)
        {
            _tokens = tokens;
            _vars = vars;
        }

        public Token Peek() => _tokens[_pos];
        public bool AtEnd => Peek().Kind == Tk.Eof;
        private Token Advance() => _tokens[_pos++];

        public object? ParseExpression() => ParseOr();

   // 逻辑运算按 C# 语义短路：左侧已能决定结果时，右侧只解析不求值。
        private object? ParseOr()
        {
            object? left = ParseAnd();
            while (Peek().Kind == Tk.Op && Peek().Text == "||")
            {
                Advance();
                bool skip = !_skipEval && Truthy(left);
                object? right = skip ? ParseSkipped(ParseAnd) : ParseAnd();
                if (!skip)
                {
                    left = Truthy(left) || Truthy(right);
                }
            }

            return left;
        }

        private object? ParseAnd()
        {
            object? left = ParseEquality();
            while (Peek().Kind == Tk.Op && Peek().Text == "&&")
            {
                Advance();
                bool skip = !_skipEval && !Truthy(left);
                object? right = skip ? ParseSkipped(ParseEquality) : ParseEquality();
                if (!skip)
                {
                    left = Truthy(left) && Truthy(right);
                }
            }

            return left;
        }

   /// <summary>在“只解析不求值”状态下解析一段子表达式（语法错误仍会正常抛出）。</summary>
        private object? ParseSkipped(Func<object?> parse)
        {
            bool prev = _skipEval;
            _skipEval = true;
            try
            {
                return parse();
            }
            finally
            {
                _skipEval = prev;
            }
        }

        private object? ParseEquality()
        {
            object? left = ParseRelational();
            while (Peek().Kind == Tk.Op && (Peek().Text == "==" || Peek().Text == "!="))
            {
                string op = Advance().Text;
                object? right = ParseRelational();
                bool eq = ValuesEqual(left, right);
                left = op == "==" ? eq : !eq;
            }

            return left;
        }

        private object? ParseRelational()
        {
            object? left = ParseAdditive();
            while (Peek().Kind == Tk.Op && (Peek().Text is "<" or ">" or "<=" or ">="))
            {
                string op = Advance().Text;
                object? right = ParseAdditive();
                int cmp = Compare(left, right);
                left = op switch
                {
                    "<" => cmp < 0,
                    ">" => cmp > 0,
                    "<=" => cmp <= 0,
                    ">=" => cmp >= 0,
                    _ => false
                };
            }

            return left;
        }

        private object? ParseAdditive()
        {
            object? left = ParseMultiplicative();
            while (Peek().Kind == Tk.Op && (Peek().Text is "+" or "-"))
            {
                string op = Advance().Text;
                object? right = ParseMultiplicative();
                if (_skipEval)
                {
                    left = null;
                }
                else if (op == "+" && (IsString(left) || IsString(right)))
                {
   // 一侧是数字、另一侧是“像数字”的字符串 → 按算术相加（如 @count + 1，count 由字面量赋值得到 "10"）。
   // 两侧都是字符串时仍按字符串拼接，保留 "010" + "123" 这类编号拼接行为。
                    bool numericAdd = IsNumberLike(left) && IsNumberLike(right)
                                      && (left is not string || right is not string);
                    left = numericAdd ? ToNum(left) + ToNum(right) : Stringify(left) + Stringify(right);
                }
                else
                {
                    double a = ToNum(left), b = ToNum(right);
                    left = op == "+" ? a + b : a - b;
                }
            }

            return left;
        }

        private object? ParseMultiplicative()
        {
            object? left = ParseUnary();
            while (Peek().Kind == Tk.Op && (Peek().Text is "*" or "/" or "%"))
            {
                string op = Advance().Text;
                object? right = ParseUnary();
                if (_skipEval)
                {
                    left = null;
                    continue;
                }

                double a = ToNum(left), b = ToNum(right);
                left = op switch
                {
                    "*" => a * b,
                    "/" => b == 0 ? throw new Exception("除以零") : a / b,
                    "%" => b == 0 ? throw new Exception("取模零") : a % b,
                    _ => 0
                };
            }

            return left;
        }

        private object? ParseUnary()
        {
            if (Peek().Kind == Tk.Op && (Peek().Text is "!" or "-"))
            {
                string op = Advance().Text;
                object? operand = ParseUnary();
                return op == "!" ? !Truthy(operand) : -ToNum(operand);
            }

            return ParsePostfix();
        }

        private object? ParsePostfix()
        {
            object? value = ParsePrimary();
            while (true)
            {
                if (Peek().Kind == Tk.Dot)
                {
                    Advance();
                    if (Peek().Kind != Tk.Ident)
                    {
                        throw new Exception("'.' 后必须跟成员名");
                    }

                    string member = Advance().Text;
                    if (!_skipEval)
                    {
                        value = MemberAccess(value, member);
                    }
                }
                else if (Peek().Kind == Tk.LBracket)
                {
                    Advance();
                    object? index = ParseExpression();
                    if (Peek().Kind != Tk.RBracket)
                    {
                        throw new Exception("缺少 ']'");
                    }

                    Advance();
                    if (!_skipEval)
                    {
                        value = IndexAccess(value, index);
                    }
                }
                else if (Peek().Kind == Tk.LParen)
                {
                    Advance();
                    var args = new List<object?>();
                    if (Peek().Kind != Tk.RParen)
                    {
                        args.Add(ParseExpression());
                        while (Peek().Kind == Tk.Comma)
                        {
                            Advance();
                            args.Add(ParseExpression());
                        }
                    }

                    if (Peek().Kind != Tk.RParen)
                    {
                        throw new Exception("缺少 ')'");
                    }

                    Advance();
                    if (!_skipEval)
                    {
                        value = CallFunction(value as string ?? string.Empty, args);
                    }
                }
                else
                {
                    break;
                }
            }

            return value;
        }

        private object? ParsePrimary()
        {
            Token t = Peek();
            switch (t.Kind)
            {
                case Tk.Number:
                case Tk.String:
                case Tk.Bool:
                case Tk.Null:
                    Advance();
                    return t.Value;
                case Tk.Ident:
                    Advance();
   // 函数调用：标识符后紧跟 '(' 时作为函数名（如 Len(x)），
   // 交由后续的 '(' 分支调用；否则按变量解析。
                    if (Peek().Kind == Tk.LParen)
                    {
                        return t.Text;
                    }

                    return ResolveVariable(t.Text);
                case Tk.LParen:
                    Advance();
                    object? inner = ParseExpression();
                    if (Peek().Kind != Tk.RParen)
                    {
                        throw new Exception("缺少 ')'");
                    }

                    Advance();
                    return inner;
                default:
                    throw new Exception($"意外的标记：{t}");
            }
        }

        private object? ResolveVariable(string name)
        {
   // 特殊标识符 Vars：映射回变量表本身，使 $=Vars["x"] 与脚本里 Vars["x"] 写法一致
            if (string.Equals(name, "Vars", StringComparison.Ordinal))
            {
                return _vars;
            }

            if (_vars.TryGetValue(name, out object? v))
            {
                return v;
            }

   // 容忍：变量不存在返回 null（表达式里常用于短路）
            return null;
        }

        private object? MemberAccess(object? value, string member)
        {
            if (value is null) return null;
            if (member is "Length" or "Count")
            {
                return value switch
                {
                    string s => s.Length,
                    ICollection col => col.Count,
                    _ => throw new Exception($"类型 {value.GetType().Name} 不支持 .{member}")
                };
            }

   // 字符串方法（如需转换请用函数 Upper/Lower/Trim）
            throw new Exception($"类型 {value.GetType().Name} 不支持成员 .{member}");
        }

        private object? IndexAccess(object? value, object? index)
        {
            if (value is null) return null;
            if (value is string s)
            {
                int idx = (int)ToNum(index);
                if (idx < 0 || idx >= s.Length) return null;
                return s[idx].ToString();
            }

            if (value is IList list)
            {
                int idx = (int)ToNum(index);
                return idx >= 0 && idx < list.Count ? list[idx] : null;
            }

            if (value is IDictionary dict)
            {
                return dict[index?.ToString() ?? string.Empty];
            }

            throw new Exception($"类型 {value.GetType().Name} 不支持索引访问");
        }

        private object? CallFunction(string name, List<object?> args)
        {
            return Builtins.Invoke(name, args);
        }
    }

   // ---------------- 求值辅助 ----------------
    internal static bool IsString(object? v) => v is string;

    internal static string Stringify(object? v) => v switch
    {
        null => string.Empty,
        bool b => b ? "True" : "False",
        double d => d.ToString(CultureInfo.InvariantCulture),
        float f => f.ToString(CultureInfo.InvariantCulture),
        IFormattable fm => fm.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? string.Empty
    };

    internal static double ToNum(object? v) => v switch
    {
        null => 0,
        // 与 IsNumberLike 保持同一套数值类型集合；脚本返回的 decimal/ushort/uint 等标量不能被当成 0。
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal
            => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        bool b => b ? 1 : 0,
        string s => double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : 0,
        _ => 0
    };

    internal static bool Truthy(object? v) => v switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal
            => ToNum(v) != 0,
        ICollection col => col.Count > 0,
        _ => true
    };

   /// <summary>操作数是否“像数字”：数值类型，或能按不变文化完整解析为有限数字的字符串。
   /// 变量表里的值多以字符串流转（字面量赋值、模块输出），两侧都像数字时按数值比较/判等才符合直觉，
   /// 否则 "10" &lt; "9" 会因字典序而为真。</summary>
    internal static bool IsNumberLike(object? v) => v switch
    {
        null => false,
        bool => false,
        double or float or int or long or decimal or short or byte or uint or ulong or ushort or sbyte => true,
        string s => double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d),
        _ => false
    };

    internal static int Compare(object? a, object? b)
    {
        if (IsNumberLike(a) && IsNumberLike(b))
        {
            return ToNum(a).CompareTo(ToNum(b));
        }

        if (a is string || b is string)
        {
            return string.CompareOrdinal(Stringify(a), Stringify(b));
        }

        double da = ToNum(a), db = ToNum(b);
        return da.CompareTo(db);
    }

    internal static bool ValuesEqual(object? a, object? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (IsNumberLike(a) && IsNumberLike(b))
        {
            return ToNum(a).Equals(ToNum(b));
        }

        if (a is string || b is string)
        {
            return Stringify(a) == Stringify(b);
        }

        if (a is bool || b is bool)
        {
            return Truthy(a) == Truthy(b);
        }

        return ToNum(a).Equals(ToNum(b));
    }

   // ---------------- 内置函数 ----------------
    private static class Builtins
    {
        public static object? Invoke(string name, List<object?> args)
        {
            return name switch
            {
                "Len" or "Count" => Len(args),
                "Upper" => Str(args, 0).ToUpperInvariant(),
                "Lower" => Str(args, 0).ToLowerInvariant(),
                "Trim" => Str(args, 0).Trim(),
                "Abs" => Math.Abs(ToNum(args.ElementAtOrDefault(0))),
                "Int" => (long)Math.Round(ToNum(args.ElementAtOrDefault(0))),
                "Num" => ToNum(args.ElementAtOrDefault(0)),
                "Str" => Stringify(args.ElementAtOrDefault(0)),
                "Now" => DateTime.Now,
                "Replace" => Str(args, 0).Replace(Str(args, 1), Str(args, 2)),
                "Contains" => Str(args, 0).Contains(Str(args, 1), StringComparison.OrdinalIgnoreCase),
                "StartsWith" => Str(args, 0).StartsWith(Str(args, 1), StringComparison.OrdinalIgnoreCase),
                "EndsWith" => Str(args, 0).EndsWith(Str(args, 1), StringComparison.OrdinalIgnoreCase),
                "IndexOf" => (long)Str(args, 0).IndexOf(Str(args, 1), StringComparison.OrdinalIgnoreCase),
                "IsEmpty" => IsEmpty(args.ElementAtOrDefault(0)),
                "Substring" => Substring(args),
                _ => throw new Exception($"未知函数：{name}")
            };
        }

        private static object? Len(List<object?> args) => args.ElementAtOrDefault(0) switch
        {
            string s => s.Length,
            ICollection col => col.Count,
            null => 0,
            _ => Stringify(args[0]).Length
        };

        private static string Str(List<object?> args, int i) => Stringify(args.ElementAtOrDefault(i));

        private static bool IsEmpty(object? v) => v switch
        {
            null => true,
            string s => s.Length == 0,
            ICollection col => col.Count == 0,
            _ => false
        };

        private static string Substring(List<object?> args)
        {
            string s = Str(args, 0);
            int start = (int)ToNum(args.ElementAtOrDefault(1));
            if (args.Count <= 2) return start < s.Length ? s.Substring(start) : string.Empty;
            int len = (int)ToNum(args[2]);
            if (start < 0 || start >= s.Length) return string.Empty;
            len = Math.Min(len, s.Length - start);
            return s.Substring(start, len);
        }
    }
}
