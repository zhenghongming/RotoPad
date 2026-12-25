using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>文本指令匹配纯逻辑测试（不依赖 WPF）。</summary>
public static class TextCommandMatcherTests
{
    private static List<TextCommand> Sample() => new()
    {
        new() { Command = "date", ActionRef = "当前日期", Trigger = TextCommandTrigger.Space },
        new() { Command = "mail", ActionRef = "写邮件", Trigger = TextCommandTrigger.Enter },
        new() { Command = "run", ActionRef = "运行", Trigger = TextCommandTrigger.Tab },
    };

    public static void Run()
    {
        var cmds = Sample();

        EngineSmokeTests.Assert("激活符+空格命中（/date → date）",
            TextCommandMatcher.Match("/date", '/', cmds, TextCommandTrigger.Space)?.Command == "date");
        EngineSmokeTests.Assert("无激活符前缀不匹配（date 缺 '/'）",
            TextCommandMatcher.Match("date", '/', cmds, TextCommandTrigger.Space) is null);
        EngineSmokeTests.Assert("大小写不敏感（/DATE → date）",
            TextCommandMatcher.Match("/DATE", '/', cmds, TextCommandTrigger.Space)?.Command == "date");
        EngineSmokeTests.Assert("触发方式匹配（/mail + 回车）",
            TextCommandMatcher.Match("/mail", '/', cmds, TextCommandTrigger.Enter)?.Command == "mail");
        EngineSmokeTests.Assert("触发方式不符不命中（/date + 回车，指令是空格触发）",
            TextCommandMatcher.Match("/date", '/', cmds, TextCommandTrigger.Enter) is null);
        EngineSmokeTests.Assert("Tab 触发匹配（/run + Tab）",
            TextCommandMatcher.Match("/run", '/', cmds, TextCommandTrigger.Tab)?.Command == "run");
        EngineSmokeTests.Assert("多指令选正确（/mail 命中 mail 而非 date）",
            TextCommandMatcher.Match("/mail", '/', cmds, TextCommandTrigger.Enter)?.Command == "mail");

   // 无激活符（'\0'）
        EngineSmokeTests.Assert("无激活符：date 直接命中",
            TextCommandMatcher.Match("date", '\0', cmds, TextCommandTrigger.Space)?.Command == "date");
        EngineSmokeTests.Assert("无激活符：/date 反而不命中（含多余 '/'）",
            TextCommandMatcher.Match("/date", '\0', cmds, TextCommandTrigger.Space) is null);

   // 不同激活符
        EngineSmokeTests.Assert("激活符为 #：/date 不命中（首位非 #）",
            TextCommandMatcher.Match("/date", '#', cmds, TextCommandTrigger.Space) is null);
        EngineSmokeTests.Assert("激活符为 #：#date 命中",
            TextCommandMatcher.Match("#date", '#', cmds, TextCommandTrigger.Space)?.Command == "date");

   // 边界
        EngineSmokeTests.Assert("空词返回 null",
            TextCommandMatcher.Match("", '/', cmds, TextCommandTrigger.Space) is null);
        EngineSmokeTests.Assert("仅激活符返回 null（/）",
            TextCommandMatcher.Match("/", '/', cmds, TextCommandTrigger.Space) is null);
        EngineSmokeTests.Assert("null 指令列表返回 null",
            TextCommandMatcher.Match("/date", '/', null, TextCommandTrigger.Space) is null);

   // 删除长度
        EngineSmokeTests.AssertEq("删除长度（保留）：/date 应删 5",
            TextCommandMatcher.DeleteLength("/date", true), 5);
        EngineSmokeTests.AssertEq("删除长度（不删）：返回 0",
            TextCommandMatcher.DeleteLength("/date", false), 0);
        EngineSmokeTests.AssertEq("删除长度（无激活符 date 应为 4）",
            TextCommandMatcher.DeleteLength("date", true), 4);
    }
}
