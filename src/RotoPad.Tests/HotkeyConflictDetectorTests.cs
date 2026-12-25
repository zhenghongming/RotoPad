using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 热键冲突检测离线单测。纯逻辑、零 UI 依赖。
/// 验证：修饰键顺序无关、Win/Windows 归一、跨类型同键冲突、Transient 排除、位置键归一。
/// </summary>
internal static class HotkeyConflictDetectorTests
{
    public static void Run()
    {
        Console.WriteLine("HotkeyConflictDetector:");

   // 1) 修饰键顺序无关：Ctrl+Alt+Q vs Alt+Ctrl+Q 冲突
        var e1 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Panel, Combo = "Ctrl+Alt+Q", Label = "面板" },
            new() { Kind = HotkeyEntryKind.Action, Combo = "Alt+Ctrl+Q", Label = "动作A" },
        };
        var c1 = HotkeyConflictDetector.DetectConflicts(e1);
        EngineSmokeTests.Assert("修饰键顺序无关冲突", c1.Count == 1 && c1[0].Entries.Count == 2, $"count={c1.Count}");

   // 2) Win vs Windows 归一冲突
        var e2 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.RadialMenu, Combo = "Win+X", Label = "轮盘" },
            new() { Kind = HotkeyEntryKind.ContextMenu, Combo = "Windows+X", Label = "上下文" },
        };
        var c2 = HotkeyConflictDetector.DetectConflicts(e2);
        EngineSmokeTests.Assert("Win/Windows 归一冲突", c2.Count == 1, $"count={c2.Count}");

   // 3) 不同主键不冲突
        var e3 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Panel, Combo = "Ctrl+Alt+Q" },
            new() { Kind = HotkeyEntryKind.Action, Combo = "Ctrl+Alt+B" },
        };
        var c3 = HotkeyConflictDetector.DetectConflicts(e3);
        EngineSmokeTests.Assert("不同主键不冲突", c3.Count == 0, $"count={c3.Count}");

   // 4) 单条不冲突
        var e4 = new List<HotkeyEntry> { new() { Kind = HotkeyEntryKind.Panel, Combo = "Ctrl+Alt+Q" } };
        var c4 = HotkeyConflictDetector.DetectConflicts(e4);
        EngineSmokeTests.Assert("单条不冲突", c4.Count == 0, $"count={c4.Count}");

   // 5) 跨类型同键冲突（大小写不敏感）
        var e5 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Panel, Combo = "ctrl+alt+q" },
            new() { Kind = HotkeyEntryKind.Action, Combo = "Ctrl+Alt+Q" },
        };
        var c5 = HotkeyConflictDetector.DetectConflicts(e5);
        EngineSmokeTests.Assert("跨类型同键冲突(大小写)", c5.Count == 1, $"count={c5.Count}");

   // 6) 位置键 D1 / d1 冲突
        var e6 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.PositionKey, Combo = "D1" },
            new() { Kind = HotkeyEntryKind.PositionKey, Combo = "d1" },
        };
        var c6 = HotkeyConflictDetector.DetectConflicts(e6);
        EngineSmokeTests.Assert("位置键 D1/d1 冲突", c6.Count == 1, $"count={c6.Count}");

   // 7) Transient（Esc）不参与静态冲突
        var e7 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Action, Combo = "Escape" },
            new() { Kind = HotkeyEntryKind.Transient, Combo = "Escape", IsTransient = true },
        };
        var c7 = HotkeyConflictDetector.DetectConflicts(e7);
        EngineSmokeTests.Assert("Transient 不计入冲突", c7.Count == 0, $"count={c7.Count}");

   // 8) Shift+Ctrl+A vs Ctrl+Shift+A 冲突
        var e8 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Action, Combo = "Shift+Ctrl+A" },
            new() { Kind = HotkeyEntryKind.Action, Combo = "Ctrl+Shift+A" },
        };
        var c8 = HotkeyConflictDetector.DetectConflicts(e8);
        EngineSmokeTests.Assert("修饰键顺序无关(Shift+Ctrl)", c8.Count == 1, $"count={c8.Count}");

   // 9) 黑名单设置热键与面板热键同键 → 冲突；默认未绑定
        var e9 = new List<HotkeyEntry>
        {
            new() { Kind = HotkeyEntryKind.Blacklist, Combo = "Ctrl+Alt+Q", Label = "黑名单设置" },
            new() { Kind = HotkeyEntryKind.Panel, Combo = "Ctrl+Alt+Q", Label = "面板呼出" },
        };
        var c9 = HotkeyConflictDetector.DetectConflicts(e9);
        EngineSmokeTests.Assert("黑名单热键与面板同键冲突", c9.Count == 1 && c9[0].Entries.Count == 2,
            $"count={c9.Count}");
        EngineSmokeTests.Assert("黑名单热键默认未绑定", new AppConfig().BlacklistHotkey is null);

   // 10) Normalize 单测
        EngineSmokeTests.AssertEq("Normalize Ctrl+Alt+Q", HotkeyConflictDetector.Normalize("Ctrl+Alt+Q"), "alt+ctrl+q");
        EngineSmokeTests.AssertEq("Normalize Windows+X", HotkeyConflictDetector.Normalize("Windows+X"), "win+x");
        EngineSmokeTests.AssertEq("Normalize Shift+Ctrl+A", HotkeyConflictDetector.Normalize("Shift+Ctrl+A"), "ctrl+shift+a");
        EngineSmokeTests.Assert("Normalize 纯修饰键返回 null", HotkeyConflictDetector.Normalize("Ctrl+Alt") is null);
        EngineSmokeTests.Assert("Normalize 空串返回 null", HotkeyConflictDetector.Normalize("") is null);
        EngineSmokeTests.Assert("Normalize null 返回 null", HotkeyConflictDetector.Normalize(null) is null);
    }
}
