using System;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 轮盘扇区拖拽重排的纯逻辑测试。
/// 覆盖「目标为空则移动 / 目标有动作则互换 / 原位与空源无效 / 跨圈层搬运」，
/// 不创建任何窗口，可完全离线运行。
/// </summary>
public static class RadialSlotMoverTests
{
    public static void Run()
    {
        Console.WriteLine("轮盘扇区拖拽重排:");
        TestMoveToEmpty();
        TestSwapOccupied();
        TestSameSlotIgnored();
        TestEmptySourceIgnored();
        TestInvalidIndexIgnored();
        TestCrossRing();
        TestBlankIds();
        TestNullConfig();
    }

    private static RadialMenuConfig CreateConfig()
    {
        var cfg = new RadialMenuConfig();
        cfg.Inner[0] = "act-a";
        cfg.Inner[1] = "act-b";
        cfg.Outer[3] = "act-c";
        cfg.Extension[5] = "act-d";
        return cfg;
    }

    private static void TestMoveToEmpty()
    {
        var cfg = CreateConfig();
        var r = RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Inner, 4);

        EngineSmokeTests.AssertEq("空位：结果=移动", r.Kind, RadialSlotMoveKind.Moved);
        EngineSmokeTests.AssertEq("空位：目标已写入", cfg.Inner[4], "act-a");
        EngineSmokeTests.Assert("空位：源位置已清空", !cfg.Inner.ContainsKey(0));
        EngineSmokeTests.AssertEq("空位：搬运动作 Id 回传", r.ActionId, "act-a");
        EngineSmokeTests.Assert("空位：无被换走动作", r.SwappedActionId is null);
        EngineSmokeTests.Assert("空位：Changed=true", r.Changed);
        EngineSmokeTests.AssertEq("空位：其他位置不受影响", cfg.Inner[1], "act-b");
    }

    private static void TestSwapOccupied()
    {
        var cfg = CreateConfig();
        var r = RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Inner, 1);

        EngineSmokeTests.AssertEq("互换：结果=互换", r.Kind, RadialSlotMoveKind.Swapped);
        EngineSmokeTests.AssertEq("互换：源位置拿到目标动作", cfg.Inner[0], "act-b");
        EngineSmokeTests.AssertEq("互换：目标位置拿到源动作", cfg.Inner[1], "act-a");
        EngineSmokeTests.AssertEq("互换：回传源动作 Id", r.ActionId, "act-a");
        EngineSmokeTests.AssertEq("互换：回传被换走动作 Id", r.SwappedActionId, "act-b");
        EngineSmokeTests.AssertEq("互换：位置总数不变", cfg.Inner.Count, 2);
    }

    private static void TestSameSlotIgnored()
    {
        var cfg = CreateConfig();
        var r = RadialSlotMover.Move(cfg, RadialRing.Outer, 3, RadialRing.Outer, 3);

        EngineSmokeTests.Assert("原位：结果=忽略", !r.Changed);
        EngineSmokeTests.AssertEq("原位：动作未变", cfg.Outer[3], "act-c");
        EngineSmokeTests.AssertEq("原位：位置总数不变", cfg.Outer.Count, 1);
    }

    private static void TestEmptySourceIgnored()
    {
        var cfg = CreateConfig();
        var r = RadialSlotMover.Move(cfg, RadialRing.Inner, 5, RadialRing.Inner, 6);

        EngineSmokeTests.Assert("空源：结果=忽略", !r.Changed);
        EngineSmokeTests.Assert("空源：目标仍为空", !cfg.Inner.ContainsKey(6));
    }

    private static void TestInvalidIndexIgnored()
    {
        var cfg = CreateConfig();
        EngineSmokeTests.Assert("负索引：源为负则忽略",
            !RadialSlotMover.Move(cfg, RadialRing.Inner, -1, RadialRing.Inner, 2).Changed);
        EngineSmokeTests.Assert("负索引：目标为负则忽略",
            !RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Inner, -5).Changed);
        EngineSmokeTests.AssertEq("负索引：配置未改动", cfg.Inner[0], "act-a");
    }

    private static void TestCrossRing()
    {
        var cfg = CreateConfig();

   // 内圈 → 扩展圈空位：移动
        var moved = RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Extension, 2);
        EngineSmokeTests.AssertEq("跨圈：空位=移动", moved.Kind, RadialSlotMoveKind.Moved);
        EngineSmokeTests.AssertEq("跨圈：落到扩展圈", cfg.Extension[2], "act-a");
        EngineSmokeTests.Assert("跨圈：内圈已清空", !cfg.Inner.ContainsKey(0));

   // 外圈 → 扩展圈已有动作：互换
        var swapped = RadialSlotMover.Move(cfg, RadialRing.Outer, 3, RadialRing.Extension, 5);
        EngineSmokeTests.AssertEq("跨圈：有动作=互换", swapped.Kind, RadialSlotMoveKind.Swapped);
        EngineSmokeTests.AssertEq("跨圈：扩展圈拿到外圈动作", cfg.Extension[5], "act-c");
        EngineSmokeTests.AssertEq("跨圈：外圈拿到扩展圈动作", cfg.Outer[3], "act-d");
    }

    private static void TestBlankIds()
    {
        var cfg = CreateConfig();
        cfg.Inner[2] = "   ";   // 空白 Id 视为空位

        EngineSmokeTests.Assert("空白源：不能拖走",
            !RadialSlotMover.Move(cfg, RadialRing.Inner, 2, RadialRing.Inner, 7).Changed);

        var r = RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Inner, 2);
        EngineSmokeTests.AssertEq("空白目标：视为空位=移动", r.Kind, RadialSlotMoveKind.Moved);
        EngineSmokeTests.AssertEq("空白目标：写入动作", cfg.Inner[2], "act-a");
        EngineSmokeTests.Assert("空白目标：源位置清空", !cfg.Inner.ContainsKey(0));
    }

    private static void TestNullConfig()
    {
        EngineSmokeTests.Assert("空配置：结果为忽略",
            !RadialSlotMover.Move(null, RadialRing.Inner, 0, RadialRing.Inner, 1).Changed);
    }
}
