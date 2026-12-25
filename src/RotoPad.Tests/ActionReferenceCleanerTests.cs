using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 删除动作后的配置引用清理（ActionReferenceCleaner）纯逻辑测试。
/// 覆盖轮盘三圈 / 鼠标手势 / 悬浮按钮 / 事件触发（Id 与名称两种引用）/ 最近使用，
/// 以及批量清理、无引用不改动、相似 Id 不误伤。不创建窗口，可离线运行。
/// </summary>
public static class ActionReferenceCleanerTests
{
    public static void Run()
    {
        Console.WriteLine("动作删除后的引用清理:");
        TestPurgeRadial();
        TestPurgeGestures();
        TestPurgeFloatingButtons();
        TestPurgeEventTriggers();
        TestPurgeAutoRunsAndTextCommands();
        TestPurgeRecent();
        TestBatchAndSummary();
        TestNoReferenceNoChange();
        TestSimilarIdsUntouched();
    }

    private static AppConfig CreateConfig()
    {
        var cfg = new AppConfig();
        cfg.Radial.Inner[0] = "doomed";
        cfg.Radial.Inner[1] = "keep";
        cfg.Radial.Outer[3] = "doomed";
        cfg.Radial.Extension[2] = "keep2";

        cfg.MouseGestures.Gestures["L"] = "doomed";
        cfg.MouseGestures.Gestures["R"] = "keep";

        cfg.FloatingButtons.Items.Add(new FloatingButtonItem { Id = "fb1", ActionId = "doomed" });
        cfg.FloatingButtons.Items.Add(new FloatingButtonItem { Id = "fb2", ActionId = "keep" });

        cfg.EventTriggers.Add(new EventTriggerRule
        {
            Id = "r1", ActionRef = "doomed", Enabled = true, EventType = "ProcessStarted", Description = "按 Id"
        });
        cfg.EventTriggers.Add(new EventTriggerRule
        {
            Id = "r2", ActionRef = "要被删的动作", Enabled = true, EventType = "ProcessStarted", Description = "按名称"
        });
        cfg.EventTriggers.Add(new EventTriggerRule
        {
            Id = "r3", ActionRef = "keep", Enabled = true, EventType = "ProcessStarted", Description = "无关"
        });

        cfg.AutoRuns.Add(new AutoRunTask
        {
            Id = "ar1", ActionRef = "doomed", Enabled = true, Kind = AutoRunKind.Scheduled, Cron = "0 0 9 * * *"
        });
        cfg.AutoRuns.Add(new AutoRunTask
        {
            Id = "ar2", ActionRef = "要被删的动作", Enabled = true, Kind = AutoRunKind.Startup
        });
        cfg.AutoRuns.Add(new AutoRunTask
        {
            Id = "ar3", ActionRef = "keep", Enabled = true, Kind = AutoRunKind.Startup
        });

        cfg.TextCommands.Add(new TextCommand { Command = "byid", ActionRef = "doomed" });
        cfg.TextCommands.Add(new TextCommand { Command = "byname", ActionRef = "要被删的动作" });
        cfg.TextCommands.Add(new TextCommand { Command = "keepcmd", ActionRef = "keep" });

        cfg.RecentActionIds.AddRange(new[] { "doomed", "keep", "doomed", "other" });
        return cfg;
    }

    private static SimpleAction Doomed() => new() { Id = "doomed", Name = "要被删的动作" };

    private static void TestPurgeRadial()
    {
        var cfg = CreateConfig();
        var r = ActionReferenceCleaner.Purge(cfg, Doomed());

        EngineSmokeTests.Assert("轮盘：内圈命中槽位已清空", !cfg.Radial.Inner.ContainsKey(0));
        EngineSmokeTests.Assert("轮盘：外圈命中槽位已清空", !cfg.Radial.Outer.ContainsKey(3));
        EngineSmokeTests.AssertEq("轮盘：未命中的内圈槽位保留", cfg.Radial.Inner[1], "keep");
        EngineSmokeTests.AssertEq("轮盘：未命中的扩展圈槽位保留", cfg.Radial.Extension[2], "keep2");
        EngineSmokeTests.Assert("轮盘：清掉 2 处并记录位置",
            r.RadialSlots.Count == 2 && r.RadialSlots.Contains("内圈[0]") && r.RadialSlots.Contains("外圈[3]"),
            $"slots={string.Join(",", r.RadialSlots)}");
    }

    private static void TestPurgeGestures()
    {
        var cfg = CreateConfig();
        ActionReferenceCleaner.Purge(cfg, Doomed());

        EngineSmokeTests.Assert("手势：命中手势保留键、值置空（界面显示未绑定）",
            cfg.MouseGestures.Gestures.ContainsKey("L") && cfg.MouseGestures.Gestures["L"] is null);
        EngineSmokeTests.AssertEq("手势：无关手势不受影响", cfg.MouseGestures.Gestures["R"], "keep");
    }

    private static void TestPurgeFloatingButtons()
    {
        var cfg = CreateConfig();
        var r = ActionReferenceCleaner.Purge(cfg, Doomed());

        EngineSmokeTests.Assert("悬浮按钮：命中条目被移除",
            cfg.FloatingButtons.Items.All(i => i.ActionId != "doomed"));
        EngineSmokeTests.Assert("悬浮按钮：无关条目保留",
            cfg.FloatingButtons.Items.Any(i => i.ActionId == "keep"));
        EngineSmokeTests.AssertEq("悬浮按钮：回传被移除项供关窗", r.FloatingButtons.Count, 1);
    }

    private static void TestPurgeEventTriggers()
    {
        var cfg = CreateConfig();
        ActionReferenceCleaner.Purge(cfg, Doomed());

        var byId = cfg.EventTriggers.First(t => t.Id == "r1");
        var byName = cfg.EventTriggers.First(t => t.Id == "r2");
        var keep = cfg.EventTriggers.First(t => t.Id == "r3");

        EngineSmokeTests.Assert("事件触发：按 Id 引用 → 目标清空并停用",
            byId.ActionRef is null && !byId.Enabled);
        EngineSmokeTests.Assert("事件触发：按动作名称引用同样被清（保留条件，仅停用）",
            byName.ActionRef is null && !byName.Enabled && byName.EventType == "ProcessStarted");
        EngineSmokeTests.Assert("事件触发：无关规则保持不变",
            keep.ActionRef == "keep" && keep.Enabled);
    }

    private static void TestPurgeRecent()
    {
        var cfg = CreateConfig();
        var r = ActionReferenceCleaner.Purge(cfg, Doomed());

        EngineSmokeTests.Assert("最近使用：该动作的重复条目全部移除",
            cfg.RecentActionIds.All(id => id != "doomed"));
        EngineSmokeTests.AssertEq("最近使用：其它条目保留", cfg.RecentActionIds.Count, 2);
        EngineSmokeTests.AssertEq("最近使用：移除数统计", r.RecentIds, 2);
    }

    private static void TestPurgeAutoRunsAndTextCommands()
    {
        var cfg = CreateConfig();
        var r = ActionReferenceCleaner.Purge(cfg, Doomed());

        var autoById = cfg.AutoRuns.First(t => t.Id == "ar1");
        var autoByName = cfg.AutoRuns.First(t => t.Id == "ar2");
        var autoKeep = cfg.AutoRuns.First(t => t.Id == "ar3");
        EngineSmokeTests.Assert("自动运行：按 Id / 名称引用都被清空并停用",
            autoById.ActionRef is null && !autoById.Enabled
            && autoByName.ActionRef is null && !autoByName.Enabled);
        EngineSmokeTests.Assert("自动运行：无关任务保持不变",
            autoKeep.ActionRef == "keep" && autoKeep.Enabled);

        var cmdById = cfg.TextCommands.First(c => c.Command == "byid");
        var cmdByName = cfg.TextCommands.First(c => c.Command == "byname");
        var cmdKeep = cfg.TextCommands.First(c => c.Command == "keepcmd");
        EngineSmokeTests.Assert("文本指令：按 Id / 名称引用都解除绑定",
            cmdById.ActionRef is null && cmdByName.ActionRef is null);
        EngineSmokeTests.Assert("文本指令：无关指令保持不变", cmdKeep.ActionRef == "keep");

        EngineSmokeTests.Assert("Changed 统计自动运行与文本指令",
            r.Changed && r.DisabledAutoRuns.Count == 2 && r.ClearedTextCommands.Count == 2
            && r.Summary.Contains("自动运行 2 条") && r.Summary.Contains("文本指令 2 条"),
            r.Summary);
    }

    private static void TestBatchAndSummary()
    {
        var cfg = CreateConfig();
        cfg.Radial.Outer[4] = "second";
        cfg.MouseGestures.Gestures["D"] = "second";

        var list = new List<ActionBase>
        {
            new SimpleAction { Id = "doomed", Name = "要被删的动作" },
            new SimpleAction { Id = "second", Name = "第二个" }
        };
        var r = ActionReferenceCleaner.Purge(cfg, list);

        EngineSmokeTests.Assert("批量：两个动作的轮盘槽位都被清",
            !cfg.Radial.Inner.ContainsKey(0) && !cfg.Radial.Outer.ContainsKey(3) && !cfg.Radial.Outer.ContainsKey(4));
        EngineSmokeTests.Assert("批量：两个动作的手势都被置空",
            cfg.MouseGestures.Gestures["L"] is null && cfg.MouseGestures.Gestures["D"] is null);
        EngineSmokeTests.Assert("批量：Summary 汇总各类引用",
            r.Changed && r.Summary.Contains("轮盘 3 处") && r.Summary.Contains("手势 2 个"),
            r.Summary);
    }

    private static void TestNoReferenceNoChange()
    {
        var cfg = CreateConfig();
        var r = ActionReferenceCleaner.Purge(cfg, new SimpleAction { Id = "nobody", Name = "无人引用" });

        EngineSmokeTests.Assert("无引用：Changed=false 且 Summary 明确", !r.Changed && r.Summary.Contains("无引用"));
        EngineSmokeTests.AssertEq("无引用：配置保持不变", cfg.Radial.Inner[0], "doomed");
    }

    private static void TestSimilarIdsUntouched()
    {
        var cfg = new AppConfig();
        cfg.Radial.Inner[0] = "doomed-2";
        cfg.Radial.Inner[1] = "doom";

        ActionReferenceCleaner.Purge(cfg, new SimpleAction { Id = "doomed", Name = "x" });

        EngineSmokeTests.AssertEq("相似 Id：严格相等，不做前缀匹配（doomed-2 保留）", cfg.Radial.Inner[0], "doomed-2");
        EngineSmokeTests.AssertEq("相似 Id：doom 保留", cfg.Radial.Inner[1], "doom");
    }
}
