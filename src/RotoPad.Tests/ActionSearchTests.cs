using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 全局动作搜索（ActionSearch）离线单测。纯逻辑、零 UI 依赖。
/// </summary>
internal static class ActionSearchTests
{
    public static void Run()
    {
        Console.WriteLine("ActionSearch:");

        var actions = new List<ActionBase>
        {
            Make("打开记事本", "工具", "Ctrl+Alt+N"),
            Make("打开浏览器", "工具", "Ctrl+Alt+B"),
            Make("记事本粘贴", "编辑", null),
            Make("截图", "工具", null),
            MakeText("发送邮件", "通讯"),
            Make("重启电脑", "系统", "Ctrl+Alt+R"),
        };

   // 1) 空查询返回全部（保持原顺序）
        var all = ActionSearch.Search(actions, "");
        EngineSmokeTests.Assert("空查询返回全部", all.Count == actions.Count, $"count={all.Count}");

   // 2) 名称关键字过滤（不区分大小写）
        var open = ActionSearch.Search(actions, "打开");
        EngineSmokeTests.Assert("名称包含『打开』命中 2 项", open.Count == 2, $"count={open.Count}");

        var upper = ActionSearch.Search(actions, "CTRL+ALT+N");
        EngineSmokeTests.Assert("不区分大小写（热键 CTRL+ALT+N）", upper.Count == 1 && upper[0].Name == "打开记事本", $"count={upper.Count}");

   // 3) 前缀命中优先于子串：搜『记事本』时『记事本粘贴』(前缀) 应排在『打开记事本』(子串) 之前
        var jsb = ActionSearch.Search(actions, "记事本");
        EngineSmokeTests.Assert("前缀命中优先", jsb.Count == 2 && jsb[0].Name == "记事本粘贴", $"count={jsb.Count}");

   // 4) 分组匹配
        var grp = ActionSearch.Search(actions, "工具");
        EngineSmokeTests.Assert("按分组匹配『工具』命中 3 项", grp.Count == 3, $"count={grp.Count}");

   // 5) 快捷键匹配
        var hk = ActionSearch.Search(actions, "Ctrl+Alt+B");
        EngineSmokeTests.Assert("按快捷键匹配命中『打开浏览器』", hk.Count == 1 && hk[0].Name == "打开浏览器", $"count={hk.Count}");

   // 6) 类型匹配（Text 动作）
        var text = ActionSearch.Search(actions, "text");
        EngineSmokeTests.Assert("按类型 text 命中文本动作", text.Count == 1 && text[0].Name == "发送邮件", $"count={text.Count}");

   // 7) 多词 AND：『打开』且『工具』
        var and = ActionSearch.Search(actions, "打开 工具");
        EngineSmokeTests.Assert("多词 AND（打开 工具）命中 2 项", and.Count == 2, $"count={and.Count}");

   // 8) 无命中返回空
        var none = ActionSearch.Search(actions, "不存在的关键字xyz");
        EngineSmokeTests.Assert("无命中返回空", none.Count == 0, $"count={none.Count}");

   // 9) null 查询安全
        var safe = ActionSearch.Search(actions, null);
        EngineSmokeTests.Assert("null 查询返回全部", safe.Count == actions.Count, $"count={safe.Count}");

   // ---- 模糊匹配 + MRU ----

   // 10) 子序列模糊（缩写/漏字）：『opnp』作为『Open Notepad』去空格后的字符序列
        var subActions = new List<ActionBase>
        {
            new SimpleAction { Id = "s1", Name = "Open Notepad", Group = "Tools" },
            new SimpleAction { Id = "s2", Name = "打开记事本", Group = "工具" },
        };
        var sub = ActionSearch.Search(subActions, "opnp");
        EngineSmokeTests.Assert("子序列模糊命中 Open Notepad", sub.Count >= 1 && sub[0].Name == "Open Notepad", $"count={sub.Count}");

   // 11) 编辑距离模糊（少量错字）：『打开记事本x』(多一字符) 仍命中『打开记事本』
        var levList = new List<ActionBase> { new SimpleAction { Id = "l1", Name = "打开记事本", Group = "工具" } };
        var lev = ActionSearch.Search(levList, "打开记事本x");
        EngineSmokeTests.Assert("编辑距离模糊命中 打开记事本", lev.Count >= 1 && lev.Any(a => a.Name == "打开记事本"), $"count={lev.Count}");

   // 12) MRU 置顶：空查询按 recentIds 顺序返回（近期在前）
        var mru = new List<ActionBase>
        {
            new SimpleAction { Id = "m1", Name = "A" },
            new SimpleAction { Id = "m2", Name = "B" },
            new SimpleAction { Id = "m3", Name = "C" },
        };
        var ordered = ActionSearch.Search(mru, "", new List<string> { "m2", "m1" });
        EngineSmokeTests.Assert("MRU 空查询置顶顺序",
            ordered.Count == 3 && ordered[0].Id == "m2" && ordered[1].Id == "m1" && ordered[2].Id == "m3",
            $"{ordered[0].Id},{ordered[1].Id},{ordered[2].Id}");

   // 13) MRU 加权：同名动作在相关度相同时，最近使用者优先
        var mru2 = new List<ActionBase>
        {
            new SimpleAction { Id = "x1", Name = "记事本" },
            new SimpleAction { Id = "x2", Name = "记事本" },
        };
        var w = ActionSearch.Search(mru2, "记事本", new List<string> { "x2" });
        EngineSmokeTests.Assert("MRU 加权同名优先", w.Count == 2 && w[0].Id == "x2", $"{w[0].Id}");
    }

    private static SimpleAction Make(string name, string? group, string? hotkey)
        => new SimpleAction { Name = name, Group = group, Hotkey = hotkey };

    private static TextAction MakeText(string name, string? group)
        => new TextAction { Name = name, Group = group };
}
