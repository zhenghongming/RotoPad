using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 回收站还原的放置规则（RecycleRestore）。
/// 背景：还原时把原分组 / 原槽位原样写回，原分组被删后动作会带着不存在的分组名回到页面（哪里都看不到），
/// 原槽位被占用时两个动作挤在同一格。
/// </summary>
public static class RecycleRestoreTests
{
    public static void Run()
    {
        Console.WriteLine("回收站还原放置（RecycleRestore）:");
        const int capacity = 4;

   // 1) 原分组还在、原槽位空着 → 回原分组的原槽位
        var page = NewPage("工作", "娱乐");
        page.Actions.Add(Make("占位", "工作", 0));
        var back = Make("还原A", null, null);
        string? landed = RecycleRestore.PlaceBack(page, back, "工作", 2, capacity);
        AssertEq("回原分组", landed, "工作");
        AssertEq("回原槽位", back.Position, 2);
        Assert("动作已加入页面", page.Actions.Contains(back));

   // 2) 原分组已被删除 → 回默认分组，不再是不存在的分组名
        var orphan = Make("还原B", "早已删除的分组", 1);
        landed = RecycleRestore.PlaceBack(page, orphan, "早已删除的分组", 1, capacity);
        AssertEq("原分组不存在 → 回默认分组", landed, null);
        AssertEq("动作的 Group 同步清空", orphan.Group, null);
        AssertEq("位置可用", orphan.Position, 1);

   // 3) 原槽位被后来的动作占用 → 就近安排空位，不与占用者重复
        var taken = Make("占位2", "娱乐", 1);
        page.Actions.Add(taken);
        var dup = Make("还原C", "娱乐", 1);
        RecycleRestore.PlaceBack(page, dup, "娱乐", 1, capacity);
        AssertEq("原槽位被占 → 就近空位 0", dup.Position, 0);
        AssertEq("占用者位置不变", taken.Position, 1);

   // 4) 原槽位越界（面板网格调小过）→ 修正到网格内
        var outOfRange = Make("还原D", "娱乐", 99);
        RecycleRestore.PlaceBack(page, outOfRange, "娱乐", 99, capacity);
        AssertEq("越界槽位修正到容量内", outOfRange.Position, capacity - 1);

   // 5) 原分组已满、默认分组有空位 → 溢出到默认分组（与面板的溢出规则一致）
        var full = NewPage("满组", "空组", "隐藏组");
        full.SetGroupHidden("隐藏组", true);
        for (int i = 0; i < capacity; i++)
        {
            full.Actions.Add(Make($"满组{i}", "满组", i));
        }

        var toDefault = Make("还原E", null, null);
        landed = RecycleRestore.PlaceBack(full, toDefault, "满组", 2, capacity);
        AssertEq("分组已满 → 溢出到默认分组", landed, null);
        AssertEq("溢出后有合法位置", toDefault.Position, 0);

   // 6) 默认分组也满 → 溢出到其它未满的显示中分组（跳过隐藏分组）
        for (int i = 0; i < capacity; i++)
        {
            full.Actions.Add(Make($"默认{i}", null, i));
        }

        var toOther = Make("还原F", null, null);
        landed = RecycleRestore.PlaceBack(full, toOther, "满组", 1, capacity);
        AssertEq("默认也满 → 未满的显示中分组", landed, "空组");
        AssertEq("空组里落在第 0 格", toOther.Position, 0);

   // 7) 默认分组与所有现有分组都满 → 新建「默认N」
        for (int i = 0; i < capacity; i++)
        {
            full.Actions.Add(Make($"空组{i}", "空组", i));
            full.Actions.Add(Make($"隐藏组{i}", "隐藏组", i));
        }

        var toNew = Make("还原G", null, null);
        landed = RecycleRestore.PlaceBack(full, toNew, "满组", 0, capacity);
   // 命名沿用面板的溢出规则：N = 现有分组数 + 1
        AssertEq("全满 → 新建默认4", landed, "默认4");
        Assert("新建分组已登记", full.Groups.Contains("默认4"));
        Assert("新建分组是显示的", !full.IsGroupHidden("默认4"));
        AssertEq("新分组里落在第 0 格", toNew.Position, 0);

   // 8) 重复还原（同 Id 已在页面上）→ 不重复添加
        int before = page.Actions.Count;
        RecycleRestore.PlaceBack(page, back, "工作", 2, capacity);
        AssertEq("重复还原不重复添加", page.Actions.Count, before);
    }

    private static ActionPage NewPage(params string[] groups)
    {
        return new ActionPage { Groups = groups.ToList() };
    }

    private static SimpleAction Make(string id, string? group, int? position)
    {
        return new SimpleAction { Id = id, Name = id, Group = group, Position = position };
    }

    private static void Assert(string name, bool ok) => EngineSmokeTests.Assert(name, ok);

    private static void AssertEq<T>(string name, T actual, T expected) => EngineSmokeTests.AssertEq(name, actual, expected);
}
