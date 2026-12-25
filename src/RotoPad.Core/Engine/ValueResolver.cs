using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RotoPad.Core.Engine;

/// <summary>
/// 参数值解析：把 Step.Params 中的字符串按四种模式解析为实际值。
/// - <c>$$=模板</c>：文本插值，把 <c>{变量名}</c> 替换为变量值（结果为字符串）。
/// - <c>$=表达式</c>：表达式求值（ExpressionEngine），结果可为数字/布尔/字符串等。
/// - <c>@变量名</c>：直接引用变量（返回原对象，用于把列表/对象原样传给步骤）。
/// - 其余：字面字符串（保留原样）。
/// </summary>
/// <remarks>
/// 字面字符串里**内联出现的 `@变量名` 也会被替换**。
/// 起因：用户写「运行脚本」的 cmd 脚本 <c>"…\everything.exe" -s @text</c> 或「启动程序」参数 <c>-s @text</c>，
/// 按旧规则整串是字面量、`@text` 原样传给外部程序（Everything 就搜了个字符串 "@text"）。
/// 规则：只有 `@` 前面是开头/空白/引号等非标识符字符、且该名字**确实是已存在的变量**时才替换，
/// 因此 <c>@echo off</c>、<c>user@domain</c> 这类字面量不会被误伤。
/// </remarks>
public static class ValueResolver
{
    private static readonly Regex Placeholder =
        new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

   /// <summary>
   /// 字面量里的内联变量：<c>@name</c>。要求 <c>@</c> 出现在开头或紧跟空白/引号/括号/等号/冒号/逗号/连字符，
   /// 这样 <c>user@domain</c>、<c>https://x/@user</c> 这类字面量不会被误替换。
   /// </summary>
    private static readonly Regex InlineVariable = new(
        @"(^|[\s""'\u2018\u2019\u201C\u201D(（\[【=:：,，;；-])@([A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled);

   /// <summary>整个值就是一个变量引用（<c>@name</c>，后面不能再跟别的字符）。</summary>
    private static readonly Regex WholeVariable =
        new(@"^@([A-Za-z_][A-Za-z0-9_]*)$", RegexOptions.Compiled);

    public static object? Resolve(string? raw, IDictionary<string, object?> variables)
    {
        if (raw is null)
        {
            return null;
        }

        string s = raw.Trim();
        if (s.Length == 0)
        {
            return string.Empty;
        }

        if (s.StartsWith("$$="))
        {
            return Interpolate(s.Substring(3), variables);
        }

        if (s.StartsWith("$="))
        {
            return ExpressionEngine.Eval(s.Substring(2), variables);
        }

   // 整个值就是一个变量引用（@name）→ 返回变量原对象（列表/字典等可原样传给步骤）。
   // ★ 必须限定“整串就是一个合法名字”：否则 @name! / @name-suffix 这类会被误当成变量名，
   //   取不到就返回 null（表现为变量值变成空）。
        var whole = WholeVariable.Match(s);
        if (whole.Success)
        {
            return variables.TryGetValue(whole.Groups[1].Value, out object? v) ? v : null;
        }

   // 字面字符串（保留原始内容，不裁剪内部空格）；但内联的 @变量 要替换掉
        return ExpandInlineVariables(raw, variables);
    }

   /// <summary>
   /// 把字面量里**内联**的 <c>@变量名</c> 替换为变量值；未知名字原样保留（保护 <c>@echo off</c> 等）。
   /// </summary>
    public static string ExpandInlineVariables(string raw, IDictionary<string, object?> variables)
    {
        if (string.IsNullOrEmpty(raw) || raw.IndexOf('@') < 0)
        {
            return raw;
        }

        return InlineVariable.Replace(raw, m =>
        {
            string name = m.Groups[2].Value;
            string prefix = m.Groups[1].Value;
            if (variables.TryGetValue(name, out object? v) && v is not null)
            {
                return prefix + ExpressionEngine.Stringify(v);
            }

            return m.Value;
        });
    }

   /// <summary>把模板中的 <c>{变量名}</c> 替换为变量值。</summary>
    public static string Interpolate(string template, IDictionary<string, object?> variables)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return Placeholder.Replace(template, m =>
        {
            string name = m.Groups[1].Value;
            if (variables.TryGetValue(name, out object? v) && v is not null)
            {
                return ExpressionEngine.Stringify(v);
            }

            return string.Empty;
        });
    }
}
