using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>上下文动作页匹配纯逻辑测试（不依赖 WPF）。</summary>
public static class ContextPageMatcherTests
{
    public static void Run()
    {
        var rules = new List<ContextPageRule>
        {
            new() { ProcessName = "code", Group = "开发" },
            new() { ProcessName = "devenv", Group = "开发" },
            new() { ProcessName = "chrome*", Group = "浏览" },
            new() { ProcessName = "notepad", Group = "默认" },
            new() { ProcessName = "explorer", Group = "" },
        };

        EngineSmokeTests.Assert("精确匹配（code→开发）",
            ContextPageMatcher.Match("code", rules) == "开发");
        EngineSmokeTests.Assert("大小写不敏感（CODE→开发）",
            ContextPageMatcher.Match("CODE", rules) == "开发");
        EngineSmokeTests.Assert("尾部通配前缀命中（chrome→浏览）",
            ContextPageMatcher.Match("chrome", rules) == "浏览");
        EngineSmokeTests.Assert("尾部通配扩展名命中（chrome_helper→浏览）",
            ContextPageMatcher.Match("chrome_helper", rules) == "浏览");
        EngineSmokeTests.Assert("Group=默认 归一化为 null",
            ContextPageMatcher.Match("notepad", rules) is null);
        EngineSmokeTests.Assert("Group=空 归一化为 null",
            ContextPageMatcher.Match("explorer", rules) is null);
        EngineSmokeTests.Assert("未命中返回 null（explorer 无匹配，但 explorer 规则 Group 空）",
            ContextPageMatcher.Match("explorer", rules) is null);
        EngineSmokeTests.Assert("完全未命中返回 null（spotify）",
            ContextPageMatcher.Match("spotify", rules) is null);
        EngineSmokeTests.Assert("空进程名返回 null",
            ContextPageMatcher.Match("", rules) is null);
        EngineSmokeTests.Assert("null 进程名返回 null",
            ContextPageMatcher.Match(null, rules) is null);

   // 规则不存在分组时的默认分支
        var onlyDefault = new List<ContextPageRule> { new() { ProcessName = "code", Group = null } };
        EngineSmokeTests.Assert("规则 Group=null 归一化为 null",
            ContextPageMatcher.Match("code", onlyDefault) is null);

   // 上下文右键菜单默认不启用
        EngineSmokeTests.AssertEq("ContextMenuConfig.Enabled 默认=false",
            new ContextMenuConfig().Enabled, false);
        EngineSmokeTests.AssertEq("AppConfig.ContextMenu.Enabled 默认=false",
            new AppConfig().ContextMenu.Enabled, false);

   // 上下文右键菜单分组解析与默认分组回退（不受面板当前分组影响）
        var page = new ActionPage { Name = "全局", Scope = "global" };
        page.Groups.Add("开发");
        page.Groups.Add("第二页");
        page.Groups.Add("隐藏组");
        page.HiddenGroups.Add("隐藏组");
        page.Actions.Add(new SimpleAction { Name = "默认1", Group = null, Position = 1 });
        page.Actions.Add(new SimpleAction { Name = "默认2", Group = "默认", Position = 0 });
        page.Actions.Add(new SimpleAction { Name = "第二页1", Group = "第二页", Position = 0 });
        page.Actions.Add(new SimpleAction { Name = "开发1", Group = "开发", Position = 2 });
        page.Actions.Add(new SimpleAction { Name = "开发0", Group = "开发", Position = 0 });
        page.Actions.Add(new SimpleAction { Name = "隐藏1", Group = "隐藏组", Position = 0 });

        var ctxRules = new List<ContextPageRule>
        {
            new() { ProcessName = "code", Group = "开发" },
            new() { ProcessName = "deadapp", Group = "已删除分组" },
            new() { ProcessName = "secretapp", Group = "隐藏组" },
        };

        EngineSmokeTests.AssertEq("已配置应用命中目标分组",
            ContextPageMatcher.ResolveContextMenuGroup("code", ctxRules, page), "开发");
        EngineSmokeTests.Assert("未配置应用回到默认分组(null)",
            ContextPageMatcher.ResolveContextMenuGroup("chrome", ctxRules, page) is null);
        EngineSmokeTests.Assert("规则指向不存在分组时回退默认分组(null)",
            ContextPageMatcher.ResolveContextMenuGroup("deadapp", ctxRules, page) is null);
        EngineSmokeTests.Assert("规则指向隐藏分组时回退默认分组(null)",
            ContextPageMatcher.ResolveContextMenuGroup("secretapp", ctxRules, page) is null);
        EngineSmokeTests.Assert("进程名为空时回退默认分组(null)",
            ContextPageMatcher.ResolveContextMenuGroup(null, ctxRules, page) is null);

        var defaultActions = ContextPageMatcher.SelectContextMenuActions(page, null);
        EngineSmokeTests.AssertEq("默认分组仅包含默认组动作数=2", defaultActions.Count, 2);
        EngineSmokeTests.AssertEq("默认分组按Position排序[0]", defaultActions[0].Name, "默认2");
        EngineSmokeTests.AssertEq("默认分组按Position排序[1]", defaultActions[1].Name, "默认1");
        EngineSmokeTests.Assert("默认分组不混入第二页或开发组动作",
            defaultActions.All(a => a.Group is null || a.Group == "默认"));

        var devActions = ContextPageMatcher.SelectContextMenuActions(page, "开发");
        EngineSmokeTests.AssertEq("开发分组动作数=2", devActions.Count, 2);
        EngineSmokeTests.AssertEq("开发分组按Position排序[0]", devActions[0].Name, "开发0");
        EngineSmokeTests.AssertEq("开发分组按Position排序[1]", devActions[1].Name, "开发1");
    }
}
