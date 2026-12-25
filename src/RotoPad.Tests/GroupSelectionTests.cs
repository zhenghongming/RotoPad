using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 面板「当前分组」有效性。
/// 用户上次看的分组被删除/改名/隐藏后，必须回退默认分组，否则面板按不存在的分组过滤 = 整页空白。
/// </summary>
public static class GroupSelectionTests
{
    public static void Run()
    {
        Console.WriteLine("面板当前分组有效性（GroupSelection）:");

        var groups = new List<string> { "常用", "test" };

   // 1) 空白 → 默认分组
        EngineSmokeTests.Assert("null → 默认分组", GroupSelection.Normalize(null, groups) is null);
        EngineSmokeTests.Assert("空白 → 默认分组", GroupSelection.Normalize("   ", groups) is null);

   // 2) 存在的分组原样保留（含首尾空格会 trim）
        EngineSmokeTests.AssertEq("存在分组保留", GroupSelection.Normalize("常用", groups), "常用");
        EngineSmokeTests.AssertEq("存在分组 trim 后保留", GroupSelection.Normalize("  test  ", groups), "test");

   // 3) 分组被删除 → 回退默认（这正是“删掉 test 后面板空白”的根因）
        EngineSmokeTests.Assert("分组已删除 → 回退默认",
            GroupSelection.Normalize("test", new List<string> { "常用" }) is null);

   // 4) 分组被隐藏 → 回退默认（隐藏页不在面板显示）
        EngineSmokeTests.Assert("分组已隐藏 → 回退默认",
            GroupSelection.Normalize("test", groups, g => g == "test") is null);
        EngineSmokeTests.AssertEq("其它分组未隐藏仍保留",
            GroupSelection.Normalize("常用", groups, g => g == "test"), "常用");

   // 5) 分组名大小写敏感（与面板 GroupTabs 的 Ordinal 比较口径一致）
        EngineSmokeTests.Assert("大小写不同视为不存在",
            GroupSelection.Normalize("TEST", groups) is null);

   // 6) 分组集合为空（页面还没分组）→ 回退默认
        EngineSmokeTests.Assert("无任何分组 → 回退默认",
            GroupSelection.Normalize("test", new List<string>()) is null);

   // 7) groups 传 null 时只做「非空白」判断（不误杀）
        EngineSmokeTests.AssertEq("未知分组集合时保留名称",
            GroupSelection.Normalize("test", null), "test");

   // 8) 面板刚弹出时的滚轮不切分组（防中键鼠标顺带发出的 WM_MOUSEWHEEL 误切页）
        Console.WriteLine("面板滚轮防误触（WheelGroupSwitchPolicy）:");
        EngineSmokeTests.Assert("弹出后 0ms 的滚轮忽略", RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(0));
        EngineSmokeTests.Assert("弹出后 120ms 的滚轮忽略", RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(120));
        EngineSmokeTests.Assert("宽限期边界内忽略",
            RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(
                RotoPad.Core.Input.WheelGroupSwitchPolicy.GraceMs - 1));
        EngineSmokeTests.Assert("宽限期后的滚轮生效",
            !RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(
                RotoPad.Core.Input.WheelGroupSwitchPolicy.GraceMs + 1));
        EngineSmokeTests.Assert("NaN（未初始化计时）按忽略处理",
            RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(double.NaN));
        EngineSmokeTests.Assert("中键按住时即使已过宽限期也忽略（中键鼠标噪声）",
            RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(
                RotoPad.Core.Input.WheelGroupSwitchPolicy.GraceMs + 2000, middleButtonHeld: true));
        EngineSmokeTests.Assert("中键松开且过宽限期 → 正常切分组",
            !RotoPad.Core.Input.WheelGroupSwitchPolicy.ShouldIgnore(
                RotoPad.Core.Input.WheelGroupSwitchPolicy.GraceMs + 2000, middleButtonHeld: false));
    }
}
