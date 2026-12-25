using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 动作位置（Position）与固定网格容量的关系。
/// 背景：面板只渲染 0..(Rows×Columns-1)。位置越界的动作在面板里彻底不可见，
/// 而分组管理视图会把它塞进第一个空位（看起来“往前跳”）。两个视图必须同口径。
/// </summary>
public static class SlotPositionTests
{
    public static void Run()
    {
        Console.WriteLine("网格位置修正（SlotPositionNormalizer）:");

   // 1) 合法且不冲突 → 原样保留（空洞保留，不压缩）
        var ok = new List<ActionBase>
        {
            Make("A", 3), Make("B", 0), Make("C", 7)
        };
        var unresolved = SlotPositionNormalizer.Normalize(ok, 20);
        EngineSmokeTests.AssertEq("合法位置保持不变 A", ok[0].Position, 3);
        EngineSmokeTests.AssertEq("合法位置保持不变 B", ok[1].Position, 0);
        EngineSmokeTests.AssertEq("合法位置保持不变 C", ok[2].Position, 7);
        EngineSmokeTests.AssertEq("没有溢出", unresolved.Count, 0);

   // 2) 越界（Position ≥ 容量）→ **就近回填**（这就是 iGene耳机 在 5×4 网格里消失的原因）
        var outOfRange = new List<ActionBase>
        {
            Make("填满0", 0), Make("填满1", 1), Make("iGene耳机", 20)
        };
        SlotPositionNormalizer.Normalize(outOfRange, 20);
        EngineSmokeTests.AssertEq("越界位置就近回填到 19", outOfRange[2].Position, 19);
        EngineSmokeTests.Assert("越界动作不再溢出", outOfRange.TrueForAll(a => a.Position is not null));

   // 3) 容量缩小：原来 5×5=25 的第 20 位，缩到 5×4=20 后应落到**最后一个格子**，而不是被搬到第 0 格
        var shrunk = new List<ActionBase> { Make("iGene耳机", 20) };
        SlotPositionNormalizer.Normalize(shrunk, 20);
        EngineSmokeTests.AssertEq("容量缩到 20 后越界动作落到 19", shrunk[0].Position, 19);

   // 4) 重复位置 → 后一个就近回填
        var dup = new List<ActionBase> { Make("A", 5), Make("B", 5) };
        SlotPositionNormalizer.Normalize(dup, 20);
        EngineSmokeTests.AssertEq("重复的第一个保留原位", dup[0].Position, 5);
        EngineSmokeTests.AssertEq("重复的第二个就近回填到 4", dup[1].Position, 4);

   // 5) 负数位置 → 视为无效
        var negative = new List<ActionBase> { Make("A", -3) };
        SlotPositionNormalizer.Normalize(negative, 20);
        EngineSmokeTests.AssertEq("负数位置修正为 0", negative[0].Position, 0);

   // 6) 无位置的动作按顺序填空位
        var missing = new List<ActionBase> { Make("A", null), Make("B", 1), Make("C", null) };
        SlotPositionNormalizer.Normalize(missing, 3);
        EngineSmokeTests.AssertEq("缺失位置 A 填 0", missing[0].Position, 0);
        EngineSmokeTests.AssertEq("缺失位置 C 填 2", missing[2].Position, 2);

   // 7) 容量不足：多出来的动作 Position 置空并作为“溢出”返回，供调用方搬到别的分组
        var overfull = new List<ActionBase>
        {
            Make("A", 0), Make("B", 1), Make("C", 2), Make("D", 3)
        };
        var overflow = SlotPositionNormalizer.Normalize(overfull, 2);
        EngineSmokeTests.AssertEq("容量不足时返回溢出动作数", overflow.Count, 2);
        EngineSmokeTests.Assert("放不下的动作位置为 null",
            overfull.TrueForAll(a => a.Position is null || a.Position < 2));

   // 8) 容量 0（异常配置）不应抛异常
        var zero = new List<ActionBase> { Make("A", 0) };
        var zeroOverflow = SlotPositionNormalizer.Normalize(zero, 0);
        EngineSmokeTests.AssertEq("容量 0 时全部算溢出", zeroOverflow.Count, 1);

   // 9) 溢出优先复用「已有空位分组」，不要每改一次行列就新建分组
        Console.WriteLine("溢出收容分组（SlotOverflowPlanner）:");
        var keys = new List<string?> { null, "工作", "游戏" };
        var counts = new Dictionary<string, int> { ["<default>"] = 20, ["工作"] = 3, ["游戏"] = 20 };
        int CountOf(string? k) => counts[k ?? "<default>"];

        var pick = SlotOverflowPlanner.PickTarget(keys, CountOf, "<default>", 20);
        EngineSmokeTests.Assert("默认组溢出 → 复用有空位的「工作」",
            !pick.NeedsNewGroup && pick.Group == "工作", $"{pick.Group}/{pick.NeedsNewGroup}");

   // 原分组自己即使有空位也不能再塞（它就是因为放不下才溢出的）
        var self = SlotOverflowPlanner.PickTarget(keys, CountOf, "工作", 20);
        EngineSmokeTests.Assert("跳过动作原所在分组",
            self.Group != "工作", $"{self.Group}/{self.NeedsNewGroup}");

   // 所有分组都满 → 需要新建
        counts["工作"] = 20;
        var full = SlotOverflowPlanner.PickTarget(keys, CountOf, "<default>", 20);
        EngineSmokeTests.Assert("全部满 → 新建分组", full.NeedsNewGroup, $"{full.Group}/{full.NeedsNewGroup}");

   // 容量为 0 时任何分组都塞不进去
        var zeroCap = SlotOverflowPlanner.PickTarget(keys, CountOf, null, 0);
        EngineSmokeTests.Assert("容量 0 → 新建分组", zeroCap.NeedsNewGroup, $"{zeroCap.Group}/{zeroCap.NeedsNewGroup}");
    }

    private static ActionBase Make(string name, int? position)
        => new SimpleAction { Name = name, Position = position };
}
