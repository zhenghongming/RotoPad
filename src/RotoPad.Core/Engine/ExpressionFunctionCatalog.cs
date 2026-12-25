using System;
using System.Collections.Generic;

namespace RotoPad.Core.Engine;

/// <summary>一条表达式引擎内置函数说明（编辑器函数列表 / 点击复制 / 测试用）。</summary>
public sealed class ExpressionFunctionInfo
{
    public string Name { get; init; } = string.Empty;

   /// <summary>展示用签名，如 <c>Substring(s, start, len?)</c>。</summary>
    public string Signature { get; init; } = string.Empty;

   /// <summary>一句话说明。</summary>
    public string Description { get; init; } = string.Empty;

   /// <summary>展示用示例（含结果），如 <c>Len("abc") → 3</c>。</summary>
    public string Example { get; init; } = string.Empty;

   /// <summary>点击复制到剪贴板的文本（函数调用骨架，如 <c>Len()</c>）。</summary>
    public string CopyText { get; init; } = string.Empty;

   /// <summary>可直接交给 <see cref="ExpressionEngine.Eval"/> 的可运行示例表达式（测试校验用）。</summary>
    public string Sample { get; init; } = string.Empty;
}

/// <summary>
/// 表达式引擎内置函数目录：单一数据源，供组合编辑器「函数列表」弹窗、
/// 文档与离线测试共同使用。新增内置函数时同步维护 <see cref="ExpressionEngine"/> 的 switch 与本目录。
/// </summary>
public static class ExpressionFunctionCatalog
{
   /// <summary>表达式写法速查（点击可复制前缀/模板）。</summary>
    public static IReadOnlyList<(string Title, string CopyText)> SyntaxHints { get; } = new[]
    {
        ("$=表达式求值，如 $=Len(@text)", "$="),
        ("$$=文本插值，如 $$=你好 {name}", "$$="),
        ("@变量名直接引用，如 @result", "@"),
    };

   /// <summary>全部内置函数。</summary>
    public static IReadOnlyList<ExpressionFunctionInfo> Functions { get; } = new[]
    {
        new ExpressionFunctionInfo
        {
            Name = "Len", Signature = "Len(x) / Count(x)", Description = "长度 / 元素个数",
            Example = "Len(\"abc\") → 3", CopyText = "Len()", Sample = "Len(\"abc\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Upper", Signature = "Upper(x)", Description = "转为大写",
            Example = "Upper(\"ab\") → \"AB\"", CopyText = "Upper()", Sample = "Upper(\"ab\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Lower", Signature = "Lower(x)", Description = "转为小写",
            Example = "Lower(\"AB\") → \"ab\"", CopyText = "Lower()", Sample = "Lower(\"AB\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Trim", Signature = "Trim(x)", Description = "去掉首尾空白",
            Example = "Trim(\"  hi  \") → \"hi\"", CopyText = "Trim()", Sample = "Trim(\"  hi  \")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Abs", Signature = "Abs(x)", Description = "取绝对值",
            Example = "Abs(-3) → 3", CopyText = "Abs()", Sample = "Abs(-3)"
        },
        new ExpressionFunctionInfo
        {
            Name = "Int", Signature = "Int(x)", Description = "四舍五入取整",
            Example = "Int(3.9) → 4", CopyText = "Int()", Sample = "Int(3.9)"
        },
        new ExpressionFunctionInfo
        {
            Name = "Num", Signature = "Num(x)", Description = "转为数字",
            Example = "Num(\"12.5\") → 12.5", CopyText = "Num()", Sample = "Num(\"12.5\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Str", Signature = "Str(x)", Description = "转为字符串",
            Example = "Str(123) → \"123\"", CopyText = "Str()", Sample = "Str(123)"
        },
        new ExpressionFunctionInfo
        {
            Name = "Now", Signature = "Now()", Description = "当前时间",
            Example = "Now()", CopyText = "Now()", Sample = "Now()"
        },
        new ExpressionFunctionInfo
        {
            Name = "Replace", Signature = "Replace(s, 旧, 新)", Description = "替换文本",
            Example = "Replace(\"abc\", \"b\", \"x\") → \"axc\"", CopyText = "Replace()", Sample = "Replace(\"abc\", \"b\", \"x\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Contains", Signature = "Contains(s, 子串)", Description = "是否包含（不区分大小写）",
            Example = "Contains(\"abc\", \"b\") → true", CopyText = "Contains()", Sample = "Contains(\"abc\", \"b\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "StartsWith", Signature = "StartsWith(s, 前缀)", Description = "是否以某串开头",
            Example = "StartsWith(\"abc\", \"a\") → true", CopyText = "StartsWith()", Sample = "StartsWith(\"abc\", \"a\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "EndsWith", Signature = "EndsWith(s, 后缀)", Description = "是否以某串结尾",
            Example = "EndsWith(\"abc\", \"c\") → true", CopyText = "EndsWith()", Sample = "EndsWith(\"abc\", \"c\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "IndexOf", Signature = "IndexOf(s, 子串)", Description = "首次出现位置（找不到为 -1）",
            Example = "IndexOf(\"abc\", \"b\") → 1", CopyText = "IndexOf()", Sample = "IndexOf(\"abc\", \"b\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "IsEmpty", Signature = "IsEmpty(x)", Description = "是否为空（null / 空串 / 空集合）",
            Example = "IsEmpty(@text) → true", CopyText = "IsEmpty()", Sample = "IsEmpty(\"\")"
        },
        new ExpressionFunctionInfo
        {
            Name = "Substring", Signature = "Substring(s, start, len?)", Description = "截取子串（省略 len 到末尾）",
            Example = "Substring(\"abcd\", 1, 2) → \"bc\"", CopyText = "Substring()", Sample = "Substring(\"abcd\", 1, 2)"
        },
    };
}
