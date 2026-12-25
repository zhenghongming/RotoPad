using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Text;

namespace RotoPad.Tests;

/// <summary>
/// C# 词法着色器测试。
/// 只验「哪些字符被归为哪类 token」，不验颜色（颜色在 App 层）。
/// </summary>
internal static class CSharpHighlighterTests
{
    public static void Run()
    {
        Console.WriteLine("C# 语法高亮:");

   // ---- 基本结构不变量 ----
        const string sample = "int a = 1; // 注释\nstring s = \"hi\";";
        var spans = CSharpHighlighter.Tokenize(sample);
        EngineSmokeTests.Assert("空输入返回空列表", CSharpHighlighter.Tokenize("").Count == 0);
        EngineSmokeTests.Assert("null 输入返回空列表", CSharpHighlighter.Tokenize(null).Count == 0);
        EngineSmokeTests.Assert("有 token", spans.Count > 0, $"count={spans.Count}");
        EngineSmokeTests.Assert("span 按位置升序", IsAscending(spans), string.Join(",", spans));
        EngineSmokeTests.Assert("span 互不重叠", !HasOverlap(spans), string.Join(",", spans));
        EngineSmokeTests.Assert("span 不越界", spans.All(s => s.Start >= 0 && s.End <= sample.Length),
            string.Join(",", spans));

   // ---- 分类正确性（按文本切片核对）----
        string code = "public int Add(int a, int b) { return a + b; }";
        var map = KindMap(code);

        EngineSmokeTests.AssertEq("关键字 public", KindOf(map, "public"), CodeTokenKind.Keyword);
        EngineSmokeTests.AssertEq("关键字 return", KindOf(map, "return"), CodeTokenKind.Keyword);
        EngineSmokeTests.AssertEq("内建类型 int", KindOf(map, "int"), CodeTokenKind.Type);
        EngineSmokeTests.AssertEq("首字母大写标识符当类型", KindOf(map, "Add"), CodeTokenKind.Type);
        EngineSmokeTests.Assert("小写普通标识符不着色", !map.ContainsKey("a"), "a 不该出现在 span 里");

   // ---- 注释 ----
        var c1 = KindMap("a = 1; // 这是注释 \"引号\" 也在注释里");
        EngineSmokeTests.AssertEq("行注释整段", KindOf(c1, "// 这是注释 \"引号\" 也在注释里"), CodeTokenKind.Comment);
        EngineSmokeTests.Assert("行注释到行尾为止", !c1.Keys.Any(k => k.Contains('\n')));

        var c2 = KindMap("/* 块注释\n跨两行 */ x = 1;");
        EngineSmokeTests.AssertEq("块注释跨行", KindOf(c2, "/* 块注释\n跨两行 */"), CodeTokenKind.Comment);

        var c3 = KindMap("/* 未闭合");
        EngineSmokeTests.AssertEq("未闭合块注释吃到结尾", KindOf(c3, "/* 未闭合"), CodeTokenKind.Comment);

   // ---- 字符串 ----
        var s1 = KindMap("s = \"含 // 的字符串\";");
        EngineSmokeTests.AssertEq("字符串里的 // 不算注释", KindOf(s1, "\"含 // 的字符串\""), CodeTokenKind.String);
        EngineSmokeTests.Assert("字符串里没有注释 token",
            !s1.Any(kv => kv.Value == CodeTokenKind.Comment && kv.Key.Contains("//")),
            string.Join("|", s1.Keys));

        var s2 = KindMap("s = \"转义\\\"引号\";");
        EngineSmokeTests.AssertEq("转义引号不截断", KindOf(s2, "\"转义\\\"引号\""), CodeTokenKind.String);

        var s3 = KindMap("s = @\"C:\\temp\\\"\"x\";");
        EngineSmokeTests.Assert("逐字字符串识别", s3.Values.Contains(CodeTokenKind.String), string.Join("|", s3.Keys));

        var s4 = KindMap("s = $\"值={a}\";");
        EngineSmokeTests.AssertEq("插值字符串整体当字符串", KindOf(s4, "$\"值={a}\""), CodeTokenKind.String);

        var s5 = KindMap("s = \"\"\"原始\n多行\"\"\";");
        EngineSmokeTests.Assert("原始字符串识别", s5.Values.Contains(CodeTokenKind.String), string.Join("|", s5.Keys));

   // ---- 字符字面量 ----
        var ch = KindMap("c = 'x'; d = '\\n';");
        EngineSmokeTests.AssertEq("字符字面量", KindOf(ch, "'x'"), CodeTokenKind.Char);
        EngineSmokeTests.Assert("转义字符字面量", ch.Values.Count(v => v == CodeTokenKind.Char) == 2,
            string.Join("|", ch.Keys));

   // ---- 数字 ----
        var n1 = KindMap("x = 123; y = 0xFF; z = 1.5e-3; m = 10_000;");
        EngineSmokeTests.AssertEq("整数", KindOf(n1, "123"), CodeTokenKind.Number);
        EngineSmokeTests.AssertEq("十六进制", KindOf(n1, "0xFF"), CodeTokenKind.Number);
        EngineSmokeTests.AssertEq("小数指数", KindOf(n1, "1.5e-3"), CodeTokenKind.Number);
        EngineSmokeTests.AssertEq("下划线分隔", KindOf(n1, "10_000"), CodeTokenKind.Number);

        var n2 = KindMap("1.ToString()");
        EngineSmokeTests.Assert("1.ToString 不把点当小数", KindOf(n2, "1") == CodeTokenKind.Number
            && !n2.Keys.Any(k => k.StartsWith("1.", StringComparison.Ordinal)), string.Join("|", n2.Keys));

   // ---- 预处理指令 ----
        var p1 = KindMap("#r \"C:\\\\lib.dll\"\nvar x = 1;");
        EngineSmokeTests.AssertEq("行首 #r", KindOf(p1, "#r"), CodeTokenKind.Preprocessor);
        EngineSmokeTests.AssertEq("#r 后面的路径是字符串", KindOf(p1, "\"C:\\\\lib.dll\""), CodeTokenKind.String);

        var p2 = KindMap("x = 1; #notPreprocessor");
        EngineSmokeTests.Assert("非行首的 # 不当作指令",
            !p2.Values.Contains(CodeTokenKind.Preprocessor), string.Join("|", p2.Keys));

   // ---- 实际脚本样例（脚本全局对象 Vars/Notify/Result）----
        string script = "Vars[\"sum\"] = (int)(Vars[\"a\"] ?? 0) + (int)(Vars[\"b\"] ?? 0);\n"
                        + "Notify(\"算完了：\" + Vars[\"sum\"]);\n"
                        + "Result = Vars[\"sum\"];";
        var sm = KindMap(script);
        EngineSmokeTests.AssertEq("脚本：Vars 着为类型色", KindOf(sm, "Vars"), CodeTokenKind.Type);
        EngineSmokeTests.AssertEq("脚本：Notify 着为类型色", KindOf(sm, "Notify"), CodeTokenKind.Type);
        EngineSmokeTests.AssertEq("脚本：Result 着为类型色", KindOf(sm, "Result"), CodeTokenKind.Type);
        EngineSmokeTests.AssertEq("脚本：字符串参数", KindOf(sm, "\"sum\""), CodeTokenKind.String);

        var scriptSpans = CSharpHighlighter.Tokenize(script);
        EngineSmokeTests.Assert("脚本：span 升序且不重叠", IsAscending(scriptSpans) && !HasOverlap(scriptSpans),
            string.Join(",", scriptSpans));
        EngineSmokeTests.Assert("脚本：span 不越界",
            scriptSpans.All(s => s.Start >= 0 && s.End <= script.Length), string.Join(",", scriptSpans));
    }

   /// <summary>把 tokenize 结果映射成「token 文本 → 类型」（同一文本多次出现只保留第一个）。</summary>
    private static Dictionary<string, CodeTokenKind> KindMap(string code)
    {
        var map = new Dictionary<string, CodeTokenKind>(StringComparer.Ordinal);
        foreach (var span in CSharpHighlighter.Tokenize(code))
        {
            string text = code.Substring(span.Start, span.Length);
            map.TryAdd(text, span.Kind);
        }

        return map;
    }

    private static CodeTokenKind KindOf(Dictionary<string, CodeTokenKind> map, string text)
        => map.TryGetValue(text, out var kind) ? kind : CodeTokenKind.Plain;

    private static bool IsAscending(IReadOnlyList<CodeSpan> spans)
    {
        for (int i = 1; i < spans.Count; i++)
        {
            if (spans[i].Start < spans[i - 1].End) return false;
        }

        return true;
    }

    private static bool HasOverlap(IReadOnlyList<CodeSpan> spans)
    {
        for (int i = 1; i < spans.Count; i++)
        {
            if (spans[i].Start < spans[i - 1].End) return true;
        }

        return false;
    }
}
