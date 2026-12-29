using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 轮盘子动作双栏选择逻辑（可选 / 已选 / 添加移除 / 上移下移 / 上限 / 去重）的纯逻辑回归测试。
/// 不创建任何窗口，可完全离线运行。
/// </summary>
public static class RadialSubActionSelectionTests
{
    public static void Run()
    {
        Console.WriteLine("轮盘子动作双栏选择:");
        TestInitializationFiltersAndDedupes();
        TestAddMovesFromUnselectedToSelected();
        TestMaxSevenItems();
        TestMoveUpDown();
        TestMoveTo();
        TestRemoveAndReAdd();
        TestClear();
        TestPersistenceOrder();
    }

    private static List<string> Ids(int count) => Enumerable.Range(1, count).Select(i => $"a{i}").ToList();

    private static void TestInitializationFiltersAndDedupes()
    {
        var all = Ids(5);
        var selection = new RadialSubActionSelection(all, new[] { "a3", "a3", "unknown", " ", "a1" });

        EngineSmokeTests.AssertEq("初始化：已选顺序保持并去重/过滤未知项",
            string.Join(",", selection.SelectedIds), "a3,a1");
        EngineSmokeTests.AssertEq("初始化：未选按原始顺序",
            string.Join(",", selection.UnselectedIds), "a2,a4,a5");
        EngineSmokeTests.AssertEq("初始化：已选数量", selection.SelectedCount, 2);
    }

    private static void TestAddMovesFromUnselectedToSelected()
    {
        var selection = new RadialSubActionSelection(Ids(3));
        EngineSmokeTests.Assert("添加：未知动作拒绝", !selection.TryAdd("nope"));
        EngineSmokeTests.Assert("添加：空值拒绝", !selection.TryAdd(" "));
        EngineSmokeTests.Assert("添加：正常加入末尾", selection.TryAdd("a2"));
        EngineSmokeTests.AssertEq("添加：已选包含新项", string.Join(",", selection.SelectedIds), "a2");
        EngineSmokeTests.AssertEq("添加：未选移除新项", string.Join(",", selection.UnselectedIds), "a1,a3");
        EngineSmokeTests.Assert("添加：重复添加拒绝", !selection.TryAdd("a2"));
        EngineSmokeTests.AssertEq("添加：重复后数量不变", selection.SelectedCount, 1);

        int added = selection.TryAddMany(new[] { "a1", "a3", "a1" });
        EngineSmokeTests.AssertEq("批量添加：重复项跳过", added, 2);
        EngineSmokeTests.AssertEq("批量添加：顺序保持", string.Join(",", selection.SelectedIds), "a2,a1,a3");
        EngineSmokeTests.AssertEq("批量添加：全部选完后无可选", selection.UnselectedCount, 0);
    }

    private static void TestMaxSevenItems()
    {
        var selection = new RadialSubActionSelection(Ids(10));
        int added = selection.TryAddMany(Ids(10));
        EngineSmokeTests.AssertEq("上限：最多添加 7 项", added, RadialMenuConfig.MaxSubActions);
        EngineSmokeTests.AssertEq("上限：已选 7 项", selection.SelectedCount, 7);
        EngineSmokeTests.Assert("上限：满 7 项后不能再添加", !selection.TryAdd("a8"));
        EngineSmokeTests.Assert("上限：CanAddMore=false", !selection.CanAddMore);
        EngineSmokeTests.AssertEq("上限：未选仍有 3 项", selection.UnselectedCount, 3);

        var initial = new RadialSubActionSelection(Ids(10), Ids(10));
        EngineSmokeTests.AssertEq("上限：初始化也只保留 7 项", initial.SelectedCount, RadialMenuConfig.MaxSubActions);
    }

    private static void TestMoveUpDown()
    {
        var selection = new RadialSubActionSelection(Ids(5), new[] { "a2", "a1", "a4" });

        EngineSmokeTests.Assert("上移：首项不可上移", !selection.MoveUp("a2"));
        EngineSmokeTests.Assert("下移：末项不可下移", !selection.MoveDown("a4"));
        EngineSmokeTests.Assert("上移：未知项返回 false", !selection.MoveUp("a5"));

        EngineSmokeTests.Assert("上移：a1 上移", selection.MoveUp("a1"));
        EngineSmokeTests.AssertEq("上移：顺序变化", string.Join(",", selection.SelectedIds), "a1,a2,a4");
        EngineSmokeTests.Assert("下移：a1 下移", selection.MoveDown("a1"));
        EngineSmokeTests.AssertEq("下移：顺序恢复", string.Join(",", selection.SelectedIds), "a2,a1,a4");
        EngineSmokeTests.Assert("下移：a2 下移", selection.MoveDown("a2"));
        EngineSmokeTests.AssertEq("下移：相邻交换", string.Join(",", selection.SelectedIds), "a1,a2,a4");
        EngineSmokeTests.AssertEq("上移下移不影响未选", string.Join(",", selection.UnselectedIds), "a3,a5");
    }

    private static void TestMoveTo()
    {
        var selection = new RadialSubActionSelection(Ids(6), new[] { "a1", "a2", "a3", "a4" });

        EngineSmokeTests.Assert("定位移动：向前拖到首位", selection.MoveTo("a4", 0));
        EngineSmokeTests.AssertEq("定位移动：向前顺序", string.Join(",", selection.SelectedIds), "a4,a1,a2,a3");
        EngineSmokeTests.Assert("定位移动：向后拖到末位", selection.MoveTo("a4", 3));
        EngineSmokeTests.AssertEq("定位移动：向后顺序", string.Join(",", selection.SelectedIds), "a1,a2,a3,a4");
        EngineSmokeTests.Assert("定位移动：原位返回 false", !selection.MoveTo("a2", 1));
        EngineSmokeTests.Assert("定位移动：未知项返回 false", !selection.MoveTo("a6", 0));
        EngineSmokeTests.Assert("定位移动：越界下标夹紧到首位", selection.MoveTo("a3", -5));
        EngineSmokeTests.AssertEq("定位移动：夹紧首位结果", string.Join(",", selection.SelectedIds), "a3,a1,a2,a4");
        EngineSmokeTests.Assert("定位移动：越界下标夹紧到末位", selection.MoveTo("a3", 99));
        EngineSmokeTests.AssertEq("定位移动：夹紧末位结果", string.Join(",", selection.SelectedIds), "a1,a2,a4,a3");
        EngineSmokeTests.AssertEq("定位移动：未选列表不受影响", string.Join(",", selection.UnselectedIds), "a5,a6");
    }

    private static void TestRemoveAndReAdd()
    {
        var selection = new RadialSubActionSelection(Ids(4), new[] { "a1", "a3", "a2" });

        EngineSmokeTests.Assert("移除：不存在返回 false", !selection.Remove("a4"));
        EngineSmokeTests.Assert("移除：a3 成功", selection.Remove("a3"));
        EngineSmokeTests.AssertEq("移除：已选保持剩余顺序", string.Join(",", selection.SelectedIds), "a1,a2");
        EngineSmokeTests.AssertEq("移除：回到未选原始位置", string.Join(",", selection.UnselectedIds), "a3,a4");

        EngineSmokeTests.Assert("重新添加：成功", selection.TryAdd("a3"));
        EngineSmokeTests.AssertEq("重新添加：追加到已选末尾", string.Join(",", selection.SelectedIds), "a1,a2,a3");
    }

    private static void TestClear()
    {
        var selection = new RadialSubActionSelection(Ids(3), new[] { "a2", "a3" });
        selection.Clear();
        EngineSmokeTests.AssertEq("清空：已选为空", selection.SelectedCount, 0);
        EngineSmokeTests.AssertEq("清空：全部回到未选", string.Join(",", selection.UnselectedIds), "a1,a2,a3");
        EngineSmokeTests.Assert("清空：可继续添加", selection.CanAddMore);
    }

    private static void TestPersistenceOrder()
    {
        var selection = new RadialSubActionSelection(Ids(5), new[] { "a5", "a2" });
        selection.MoveUp("a2");
        selection.TryAdd("a4");

        var cfg = new RadialMenuConfig();
        int count = cfg.SetSubActionIds(RadialRing.Inner, 3, selection.SelectedIds);
        EngineSmokeTests.AssertEq("保存：条数", count, 3);
        EngineSmokeTests.AssertEq("保存：顺序写回配置",
            string.Join(",", cfg.GetSubActionIds(RadialRing.Inner, 3)), "a2,a5,a4");

        selection.Remove("a2");
        selection.Remove("a5");
        selection.Remove("a4");
        cfg.SetSubActionIds(RadialRing.Inner, 3, selection.SelectedIds);
        EngineSmokeTests.AssertEq("保存：清空后移除槽位配置", cfg.GetSubActionIds(RadialRing.Inner, 3).Count, 0);
    }
}
