using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 面板搜索框的纯过滤逻辑（<see cref="PanelSearch"/>）离线验证：
/// 按动作名 / 分组 / 快捷键 匹配，忽略大小写，空白查询匹配全部。
/// </summary>
public static class PanelSearchTests
{
    public static void Run()
    {
        var browser = new SimpleAction { Name = "打开浏览器", Group = "工具", Hotkey = "Ctrl+Shift+B" };
        var notepad = new SimpleAction { Name = "记事本", Group = "工具", Hotkey = "Ctrl+N" };
        var mail = new SimpleAction { Name = "写邮件", Group = "默认", Hotkey = "Win+M" };
        var calc = new SimpleAction { Name = "Calculator 计算器", Group = "工具", Hotkey = "Ctrl+C" };
        var empty = (SimpleAction?)null;

        EngineSmokeTests.Assert("空查询匹配全部动作",
            PanelSearch.Matches(browser, "") &&
            PanelSearch.Matches(notepad, "   ") &&
            PanelSearch.Matches(mail, null));

        EngineSmokeTests.Assert("按名称匹配（含大小写不敏感）",
            PanelSearch.Matches(browser, "浏览器") &&
            PanelSearch.Matches(notepad, "记事") &&
            PanelSearch.Matches(calc, "CALCULATOR"));

        EngineSmokeTests.Assert("按分组匹配",
            PanelSearch.Matches(browser, "工具") &&
            PanelSearch.Matches(notepad, "工具") &&
            !PanelSearch.Matches(mail, "工具"));

        EngineSmokeTests.Assert("按快捷键匹配",
            PanelSearch.Matches(browser, "shift+b") &&
            PanelSearch.Matches(mail, "win+m"));

        EngineSmokeTests.Assert("不匹配时返回 false",
            !PanelSearch.Matches(browser, "计算器") &&
            !PanelSearch.Matches(notepad, "mail"));

        EngineSmokeTests.Assert("null 动作返回 false",
            !PanelSearch.Matches(empty, "任意"));
    }
}
