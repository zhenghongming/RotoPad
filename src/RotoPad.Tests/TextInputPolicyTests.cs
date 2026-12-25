using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;
using RotoPad.Core.Text;

namespace RotoPad.Tests;

/// <summary>
/// 文本注入方式（Auto / Type / Paste）的纯逻辑测试。
/// 只验策略与序列化，不触碰剪贴板（那是 App 层，离线跑不了）。
/// </summary>
internal static class TextInputPolicyTests
{
    public static void Run()
    {
        Console.WriteLine("文本注入方式:");

   // ---- 显式方式 ----
        EngineSmokeTests.Assert("Type：短文本逐字键入",
            !TextInputPolicy.ShouldPaste(TextInputMode.Type, "abc"));
        EngineSmokeTests.Assert("Type：长文本也逐字键入（尊重用户选择）",
            !TextInputPolicy.ShouldPaste(TextInputMode.Type, new string('x', 500)));
        EngineSmokeTests.Assert("Paste：短文本也走粘贴",
            TextInputPolicy.ShouldPaste(TextInputMode.Paste, "abc"));
        EngineSmokeTests.Assert("Paste：空文本不粘贴（没内容可粘）",
            !TextInputPolicy.ShouldPaste(TextInputMode.Paste, string.Empty));
        EngineSmokeTests.Assert("Paste：null 不粘贴",
            !TextInputPolicy.ShouldPaste(TextInputMode.Paste, null));

   // ---- 自动模式 ----
        int threshold = TextInputPolicy.AutoPasteThreshold;
        EngineSmokeTests.Assert("Auto：阈值下方逐字键入",
            !TextInputPolicy.ShouldPaste(TextInputMode.Auto, new string('a', threshold - 1)));
        EngineSmokeTests.Assert("Auto：恰好阈值改用粘贴",
            TextInputPolicy.ShouldPaste(TextInputMode.Auto, new string('a', threshold)));
        EngineSmokeTests.Assert("Auto：远超阈值改用粘贴",
            TextInputPolicy.ShouldPaste(TextInputMode.Auto, new string('a', threshold * 4)));
        EngineSmokeTests.Assert("Auto：多行短文本也粘贴（换行更可靠）",
            TextInputPolicy.ShouldPaste(TextInputMode.Auto, "a\nb"));
        EngineSmokeTests.Assert("Auto：空文本不粘贴",
            !TextInputPolicy.ShouldPaste(TextInputMode.Auto, string.Empty));

   // ---- 粘贴后等待时间 ----
        int d0 = TextInputPolicy.PasteSettleDelayMs(0);
        int d1 = TextInputPolicy.PasteSettleDelayMs(200);
        int d2 = TextInputPolicy.PasteSettleDelayMs(20000);
        EngineSmokeTests.Assert("粘贴等待：起步 ≥150ms", d0 >= 150, $"d0={d0}");
        EngineSmokeTests.Assert("粘贴等待：随长度增加", d1 > d0, $"d0={d0} d1={d1}");
        EngineSmokeTests.Assert("粘贴等待：上限 600ms", d2 <= 600, $"d2={d2}");
        EngineSmokeTests.Assert("粘贴等待：单调不减", d0 <= d1 && d1 <= d2, $"{d0},{d1},{d2}");

   // ---- 配置默认值与序列化 ----
        var def = new TextListDef();
        EngineSmokeTests.AssertEq("TextListDef 默认 Auto", def.InputMode, TextInputMode.Auto);

        var withPaste = new TextListDef
        {
            InputMode = TextInputMode.Paste,
            Items = new List<TextListItem> { new() { Text = "x" } }
        };
        string json = System.Text.Json.JsonSerializer.Serialize(withPaste);
        EngineSmokeTests.Assert("序列化包含 InputMode", json.Contains("\"InputMode\":2", StringComparison.Ordinal), json);

        var back = System.Text.Json.JsonSerializer.Deserialize<TextListDef>(json);
        EngineSmokeTests.AssertEq("反序列化保留 Paste", back!.InputMode, TextInputMode.Paste);

   // 旧配置没有 InputMode 字段 → 默认 Auto，行为不变
        var legacy = System.Text.Json.JsonSerializer.Deserialize<TextListDef>(
            "{\"Items\":[{\"Text\":\"旧文本\"}]}");
        EngineSmokeTests.AssertEq("旧配置缺字段 → Auto", legacy!.InputMode, TextInputMode.Auto);
        EngineSmokeTests.AssertEq("旧配置文本仍可读", legacy.Items.Single().Text, "旧文本");

   // ---- 枚举数值（JSON 按数字序列化，不能改） ----
        EngineSmokeTests.AssertEq("枚举：Auto = 0", (int)TextInputMode.Auto, 0);
        EngineSmokeTests.AssertEq("枚举：Type = 1", (int)TextInputMode.Type, 1);
        EngineSmokeTests.AssertEq("枚举：Paste = 2", (int)TextInputMode.Paste, 2);
    }
}
