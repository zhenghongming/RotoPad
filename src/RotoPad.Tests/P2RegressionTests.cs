using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using RotoPad.Core.Engine;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using RotoPad.Core.Scripting;
using RotoPad.Core.Text;
using RotoPad.Storage.Backup;

namespace RotoPad.Tests;

/// <summary>
/// P2 整改的回归用例：新增/改动的纯逻辑（剪贴板格式名、代码页注册、扩展键表、全屏几何、
/// 备份轮转、Cron 跳跃取后续运行时间、溢出分流、启动参数拼接、用户正则超时、扇区搬运子动作）。
/// 全部只依赖 Core / Storage，可离线运行。
/// </summary>
public static class P2RegressionTests
{
    public static void Run()
    {
        Console.WriteLine("P2 回归：剪贴板格式名过滤（ClipboardFormats）:");
        TestClipboardFormats();

        Console.WriteLine("P2 回归：代码页编码注册（CodePagesEncodings）:");
        TestCodePagesEncodings();

        Console.WriteLine("P2 回归：扩展键判定（KeyScanCodes）:");
        TestKeyScanCodes();

        Console.WriteLine("P2 回归：全屏几何判定（ScreenCoverage）:");
        TestScreenCoverage();

        Console.WriteLine("P2 回归：备份轮转（BackupRetention）:");
        TestBackupRetention();

        Console.WriteLine("P2 回归：Cron 后续运行时间（CronExpression.NextHit）:");
        TestCronNextHits();

        Console.WriteLine("P2 回归：溢出分流（RecycleRestore.RelocateOverflow）:");
        TestRelocateOverflow();

        Console.WriteLine("P2 回归：运行参数拼接（ScriptArgs.AppendArgs）:");
        TestAppendArgs();

        Console.WriteLine("P2 回归：用户正则超时（TriggerMatcher）:");
        TestRegexTimeout();

        Console.WriteLine("P2 回归：扇区搬运转带子动作（RadialSlotMover）:");
        TestRadialSlotSubActions();
    }

   // ---------------- ClipboardFormats ----------------

    private static void TestClipboardFormats()
    {
   // 探测值（Text/Bitmap/Files）与下拉词表（text/image/files）写法不同，必须归一后再比
        Assert("image 匹配探测到的 Bitmap", ClipboardFormats.MatchesFilter("Bitmap", "image"));
        Assert("image 匹配 image 本身", ClipboardFormats.MatchesFilter("Image", "image"));
        Assert("files 匹配 Files", ClipboardFormats.MatchesFilter("Files", "files"));
        Assert("text 匹配 Text", ClipboardFormats.MatchesFilter("Text", "text"));
        Assert("any 匹配任意格式", ClipboardFormats.MatchesFilter("Bitmap", "any"));
        Assert("空过滤匹配任意格式", ClipboardFormats.MatchesFilter("Unknown", ""));
        Assert("null 过滤匹配任意格式", ClipboardFormats.MatchesFilter("Unknown", null));
        Assert("image 不匹配 Text", !ClipboardFormats.MatchesFilter("Text", "image"));
        Assert("text 不匹配 Unknown", !ClipboardFormats.MatchesFilter("Unknown", "text"));
        AssertEq("Canonical 归一图片", ClipboardFormats.Canonical("picture"), "image");
        AssertEq("Canonical 归一文件", ClipboardFormats.Canonical("file"), "files");
        AssertEq("Canonical 归一中文", ClipboardFormats.Canonical("图片"), "image");
        AssertEq("Canonical 空值返回空串", ClipboardFormats.Canonical(null), string.Empty);
    }

   // ---------------- CodePagesEncodings ----------------

    private static void TestCodePagesEncodings()
    {
   // 不依赖 TextProcessOps 的静态构造：直接取 gbk 必须真的拿到代码页 936，而不是静默回退 UTF-8
        CodePagesEncodings.EnsureRegistered();
        CodePagesEncodings.EnsureRegistered();   // 重复调用安全

        var gbk = CodePagesEncodings.GetEncoding("gbk", Encoding.UTF8);
        AssertEq("gbk 解析为代码页 936（未回退 UTF-8）", gbk.CodePage, 936);

        const string sample = "中文编码测试";
        byte[] bytes = gbk.GetBytes(sample);
        Assert("gbk 往返一致", gbk.GetString(bytes) == sample);
        Assert("gbk 字节确实不是 UTF-8（中文 2 字节）", bytes.Length == sample.Length * 2);

        var gb2312 = CodePagesEncodings.GetEncoding("gb2312", Encoding.UTF8);
        Assert("gb2312 可解析", gb2312.CodePage is 936 or 20936 or 54936);

        var fallback = new UTF8Encoding(false);
        Assert("未知编码名回退到给定编码", ReferenceEquals(CodePagesEncodings.GetEncoding("不存在的编码", fallback), fallback));
        Assert("空编码名回退到给定编码", ReferenceEquals(CodePagesEncodings.GetEncoding("  ", fallback), fallback));
        Assert("null 编码名回退到给定编码", ReferenceEquals(CodePagesEncodings.GetEncoding(null, fallback), fallback));
    }

   // ---------------- KeyScanCodes ----------------

    private static void TestKeyScanCodes()
    {
        foreach (int vk in new[] { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6C, 0x6F, 0x90, 0xA3, 0xA5, 0x2C, 0x03 })
        {
            Assert($"扩展键 0x{vk:X2}", KeyScanCodes.IsExtendedKey(vk));
        }

        foreach (int vk in new[] { 0x0D, 0x20, 0x09, 0x41, 0x5A, 0x30, 0x70, 0x7B, 0x11, 0x12, 0x10 })
        {
            Assert($"非扩展键 0x{vk:X2}", !KeyScanCodes.IsExtendedKey(vk));
        }
    }

   // ---------------- ScreenCoverage ----------------

    private static void TestScreenCoverage()
    {
   // 主屏 (0,0)-(1920,1080)
        Assert("主屏全屏窗口判为铺满", ScreenCoverage.CoversScreen(0, 0, 1920, 1080, 0, 0, 1920, 1080));
        Assert("最大化窗口略超出边缘仍算铺满", ScreenCoverage.CoversScreen(-4, -4, 1924, 1084, 0, 0, 1920, 1080));
        Assert("普通窗口不算铺满", !ScreenCoverage.CoversScreen(100, 100, 1200, 900, 0, 0, 1920, 1080));

   // 副屏在主屏左侧：坐标全为负（此前与 (0,0) 比较，副屏全屏窗口永远判为非全屏）
        Assert("左侧副屏（负坐标）全屏窗口判为铺满",
            ScreenCoverage.CoversScreen(-1920, 0, 0, 1080, -1920, 0, 0, 1080));
        Assert("上方副屏（负坐标）全屏窗口判为铺满",
            ScreenCoverage.CoversScreen(0, -1080, 1920, 0, 0, -1080, 1920, 0));
        Assert("副屏上的窗口按所在屏判定", !ScreenCoverage.CoversScreen(-1920, 0, 0, 1080, 0, 0, 1920, 1080));
        Assert("容差为 0 时略超出即不算", !ScreenCoverage.CoversScreen(-5, 0, 0, 1080, -1920, 0, 0, 1080, 0));
        Assert("负容差按 0 处理", !ScreenCoverage.CoversScreen(-5, 0, 0, 1080, -1920, 0, 0, 1080, -10));
    }

   // ---------------- BackupRetention ----------------

    private static void TestBackupRetention()
    {
        AssertEq("时间戳解析", BackupRetention.ParseStamp("20261221_100005_123"), new DateTime(2026, 12, 21, 10, 0, 5, 123));
        Assert("非时间戳目录名解析为 null", BackupRetention.ParseStamp("手工备份") is null);
        Assert("null 目录名解析为 null", BackupRetention.ParseStamp(null) is null);

        var snaps = new List<BackupSnapshotInfo>
        {
            new("A", new DateTime(2026, 12, 21, 10, 0, 0)),
            new("E", new DateTime(2026, 12, 21, 13, 0, 0)),
            new("C", new DateTime(2026, 12, 21, 10, 0, 10)),
            new("B", new DateTime(2026, 12, 21, 10, 0, 5)),
            new("D", new DateTime(2026, 12, 21, 11, 0, 0)),
        };

        var deletions = BackupRetention.SelectDeletions(snaps, 3);
        AssertEq("超出份数时删除 2 份", deletions.Count, 2);
        Assert("时间最挤的 A、B 被删", deletions.Contains("A") && deletions.Contains("B"));
        Assert("最新一份永不删除", !deletions.Contains("E"));
        Assert("其余三份保留", !deletions.Contains("C") && !deletions.Contains("D"));

        AssertEq("份数未超上限不删", BackupRetention.SelectDeletions(snaps, 5).Count, 0);
        AssertEq("份数未超上限（多于上限）不删", BackupRetention.SelectDeletions(snaps, 10).Count, 0);
        AssertEq("空列表不删", BackupRetention.SelectDeletions(Array.Empty<BackupSnapshotInfo>(), 3).Count, 0);
        AssertEq("单份且上限 1 不删", BackupRetention.SelectDeletions(new[] { snaps[0] }, 1).Count, 0);
        AssertEq("上限 0 按 1 处理只留最新", BackupRetention.SelectDeletions(snaps, 0).Count, 4);
        Assert("上限 0 保留最新一份", !BackupRetention.SelectDeletions(snaps, 0).Contains("E"));

        var again = BackupRetention.SelectDeletions(snaps.AsEnumerable().Reverse().ToList(), 3);
        Assert("同样快照不同输入顺序结果一致", again.SequenceEqual(deletions));
    }

   // ---------------- CronExpression.NextHit / GetNextHits ----------------

    private static void TestCronNextHits()
    {
        var t = new DateTime(2026, 12, 21, 12, 0, 0);

        var every5 = new CronExpression("0 0/5 * * * *");
        AssertEq("0 0/5：12:00 之后下一次是 12:05（不是 12:01）", every5.NextHit(t), new DateTime(2026, 12, 21, 12, 5, 0));
        var hits = every5.GetNextHits(t, 3);
        AssertEq("0 0/5：取 3 次运行时间", hits.Count, 3);
        AssertEq("0 0/5：第 2 次 12:10", hits[1], new DateTime(2026, 12, 21, 12, 10, 0));
        AssertEq("0 0/5：第 3 次 12:15", hits[2], new DateTime(2026, 12, 21, 12, 15, 0));

        var step = new CronExpression("0 5/10 * * * *");
        var stepHits = step.GetNextHits(t, 3);
        AssertEq("5/10：第一次 12:05", stepHits[0], new DateTime(2026, 12, 21, 12, 5, 0));
        AssertEq("5/10：第二次 12:15", stepHits[1], new DateTime(2026, 12, 21, 12, 15, 0));
        AssertEq("5/10：第三次 12:25", stepHits[2], new DateTime(2026, 12, 21, 12, 25, 0));

   // 严格「之后」：正好命中时刻的输入返回下一次
        AssertEq("从命中时刻起算返回下一次", step.NextHit(new DateTime(2026, 12, 21, 12, 5, 0)), new DateTime(2026, 12, 21, 12, 15, 0));

   // 工作日 9 点：周五 10:00 之后直接跳到下周一 9 点（跳过整个周末，而不是逐秒扫）
        var workday = new CronExpression("0 0 9 * * 1-5");
        AssertEq("周一至周五：周五之后是下周一",
            workday.NextHit(new DateTime(2026, 12, 18, 10, 0, 0)),
            new DateTime(2026, 12, 21, 9, 0, 0));

   // 周几 7 = 周日
        var sunday = new CronExpression("0 0 9 * * 7");
        AssertEq("周几 7 等价周日",
            sunday.NextHit(new DateTime(2026, 12, 21, 10, 0, 0)),
            new DateTime(2026, 12, 27, 9, 0, 0));

   // 闰年 2 月 29 日：2026 年之后是 2028-02-29
        var leap = new CronExpression("0 0 0 29 2 *");
        AssertEq("仅 2 月 29 日：跳到 2028-02-29",
            leap.NextHit(new DateTime(2026, 1, 1, 0, 0, 0)),
            new DateTime(2028, 2, 29, 0, 0, 0));

   // 永不命中的日期在年限内返回 null（而不是抛异常或卡死）
        Assert("2 月 30 日永不命中返回 null",
            new CronExpression("0 0 0 30 2 *").NextHit(new DateTime(2026, 1, 1)) is null);

   // Kind=Unspecified 的时间按表面时刻使用，不能被当成 UTC 换算（东八区会偏 8 小时）
        var unspecified = new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Unspecified);
        var next = new CronExpression("0 0 9 * * *").NextHit(unspecified);
        AssertEq("Unspecified 时间不做时区换算", next, new DateTime(2026, 12, 22, 9, 0, 0));

        AssertEq("count<=0 返回空列表", every5.GetNextHits(t, 0).Count, 0);
    }

   // ---------------- RecycleRestore.RelocateOverflow ----------------

    private static void TestRelocateOverflow()
    {
        const int capacity = 2;

   // 默认分组有空位 → 溢出动作回默认分组
        var page = new ActionPage { Groups = { "A", "B" } };
        page.Actions.Add(Make("d1", null, 0));
        page.Actions.Add(Make("a1", "A", 0));
        page.Actions.Add(Make("a2", "A", 1));
        var victim = Make("溢出", "A", null);
        page.Actions.Add(victim);

        string? landed = RecycleRestore.RelocateOverflow(page, victim, capacity);
        Assert("默认分组有空位 → 进默认分组（返回 null）", landed is null);
        AssertEq("动作的 Group 清空为默认分组", victim.Group, null);
        AssertEq("落进默认分组的空位", victim.Position, 1);

   // 默认分组满、命名分组有空位 → 进该命名分组
        var page2 = new ActionPage { Groups = { "A", "B" } };
        page2.Actions.Add(Make("d1", null, 0));
        page2.Actions.Add(Make("d2", null, 1));
        page2.Actions.Add(Make("a1", "A", 0));
        page2.Actions.Add(Make("a2", "A", 1));
        page2.Actions.Add(Make("b1", "B", 0));
        var victim2 = Make("溢出2", "A", null);
        page2.Actions.Add(victim2);

        landed = RecycleRestore.RelocateOverflow(page2, victim2, capacity);
        AssertEq("默认满 → 进有空位的命名分组", landed, "B");
        AssertEq("动作归属同步", victim2.Group, "B");
        AssertEq("落在命名分组的空位", victim2.Position, 1);

   // 所有分组都满 → 新建分组并放进第 0 格
        var page3 = new ActionPage { Groups = { "A", "B" } };
        page3.Actions.Add(Make("d1", null, 0));
        page3.Actions.Add(Make("d2", null, 1));
        page3.Actions.Add(Make("a1", "A", 0));
        page3.Actions.Add(Make("a2", "A", 1));
        page3.Actions.Add(Make("b1", "B", 0));
        page3.Actions.Add(Make("b2", "B", 1));
        var victim3 = Make("溢出3", "A", null);
        page3.Actions.Add(victim3);

        landed = RecycleRestore.RelocateOverflow(page3, victim3, capacity);
        Assert("全部满 → 新建分组", landed is not null);
        Assert("新分组已加入页面", landed is not null && page3.Groups.Contains(landed));
        AssertEq("新分组里落在第 0 格", victim3.Position, 0);
        AssertEq("新分组的动作数 = 1", page3.Actions.Count(a => a.Group == landed), 1);
    }

    private static SimpleAction Make(string id, string? group, int? position) =>
        new() { Id = id, Name = id, Group = group, Position = position };

   // ---------------- ScriptArgs.AppendArgs ----------------

    private static void TestAppendArgs()
    {
        AssertEq("两边都有：以空格相接", ScriptArgs.AppendArgs("--mode fast", "-v"), "--mode fast -v");
        AssertEq("原参数为空：直接用运行参数", ScriptArgs.AppendArgs(null, "arg1"), "arg1");
        AssertEq("原参数为空白：直接用运行参数", ScriptArgs.AppendArgs("   ", " arg1 "), "arg1");
        AssertEq("运行参数为空：原样返回", ScriptArgs.AppendArgs("--mode fast", null), "--mode fast");
        AssertEq("运行参数为空白：原样返回", ScriptArgs.AppendArgs("--mode fast", "   "), "--mode fast");
        AssertEq("两边都空：返回原参数（null）", ScriptArgs.AppendArgs(null, null), null);
        AssertEq("原参数尾部空白被裁掉再接", ScriptArgs.AppendArgs("--mode fast   ", " -v "), "--mode fast -v");
    }

   // ---------------- TriggerMatcher 正则超时 ----------------

    private static void TestRegexTimeout()
    {
        var okConds = new Dictionary<string, string> { ["text"] = "regex:^hello" };
        var okOut = new Dictionary<string, object?> { ["text"] = "HELLO world" };
        Assert("普通正则仍能匹配", TriggerMatcher.MatchConditions(okConds, okOut));

        var multi = new Dictionary<string, string> { ["format"] = "text;files" };
        Assert("多值条件仍可用", TriggerMatcher.MatchConditions(multi, new Dictionary<string, object?> { ["format"] = "Files" }));

   // 灾难性回溯 + 长串：没有超时的话会卡住整个界面线程
        var evilConds = new Dictionary<string, string> { ["text"] = "regex:(a+)+$" };
        var evilOut = new Dictionary<string, object?> { ["text"] = new string('a', 40) + "!" };
        var sw = Stopwatch.StartNew();
        bool matched = TriggerMatcher.MatchConditions(evilConds, evilOut);
        sw.Stop();
        Assert("回溯超时按不匹配处理", !matched);
        Assert($"回溯被超时截断（耗时 {sw.ElapsedMilliseconds}ms < 3000ms）", sw.ElapsedMilliseconds < 3000);
    }

   // ---------------- RadialSlotMover 子动作 ----------------

    private static void TestRadialSlotSubActions()
    {
   // 互换：两边子动作配置跟着对调
        var cfg = new RadialMenuConfig();
        cfg.Inner[0] = "a";
        cfg.Inner[1] = "b";
        cfg.SetSubActionIds(RadialRing.Inner, 0, new[] { "s1", "s2" });
        cfg.SetSubActionIds(RadialRing.Inner, 1, new[] { "t1" });

        var r = RadialSlotMover.Move(cfg, RadialRing.Inner, 0, RadialRing.Inner, 1);
        AssertEq("互换成功", r.Kind, RadialSlotMoveKind.Swapped);
        Assert("源位拿到目标位子动作", cfg.GetSubActionIds(RadialRing.Inner, 0).SequenceEqual(new[] { "t1" }));
        Assert("目标位拿到源位子动作", cfg.GetSubActionIds(RadialRing.Inner, 1).SequenceEqual(new[] { "s1", "s2" }));

   // 移到空位：子动作随动作走，源位清空
        var cfg2 = new RadialMenuConfig();
        cfg2.Inner[0] = "a";
        cfg2.SetSubActionIds(RadialRing.Inner, 0, new[] { "s1" });
        var r2 = RadialSlotMover.Move(cfg2, RadialRing.Inner, 0, RadialRing.Inner, 4);
        AssertEq("移到空位成功", r2.Kind, RadialSlotMoveKind.Moved);
        Assert("空位拿到子动作", cfg2.GetSubActionIds(RadialRing.Inner, 4).SequenceEqual(new[] { "s1" }));
        AssertEq("源位子动作已清空", cfg2.GetSubActionIds(RadialRing.Inner, 0).Count, 0);
        Assert("源位槽键已移除", !cfg2.SubActions.ContainsKey(RadialMenuConfig.SlotKey(RadialRing.Inner, 0)));

   // 无子动作的动作换到有子动作的位置：目标位旧子动作被清掉，不残留
        var cfg3 = new RadialMenuConfig();
        cfg3.Inner[0] = "a";
        cfg3.Inner[1] = "b";
        cfg3.SetSubActionIds(RadialRing.Inner, 1, new[] { "t1" });
        RadialSlotMover.Move(cfg3, RadialRing.Inner, 0, RadialRing.Inner, 1);
        Assert("互换后源位（现在是 b）保留子动作", cfg3.GetSubActionIds(RadialRing.Inner, 0).SequenceEqual(new[] { "t1" }));
        Assert("互换后目标位（现在是 a）无子动作", cfg3.GetSubActionIds(RadialRing.Inner, 1).Count == 0);

   // 移到空位（空位上有陈旧子动作配置）：被源位置的子动作覆盖；源位无子动作则目标位的旧配置清掉
        var cfg4 = new RadialMenuConfig();
        cfg4.Inner[0] = "a";
        cfg4.SetSubActionIds(RadialRing.Inner, 4, new[] { "stale" });
        RadialSlotMover.Move(cfg4, RadialRing.Inner, 0, RadialRing.Inner, 4);
        AssertEq("目标空位的陈旧子动作被清掉", cfg4.GetSubActionIds(RadialRing.Inner, 4).Count, 0);
    }

    private static void Assert(string name, bool ok) => EngineSmokeTests.Assert(name, ok);

    private static void AssertEq<T>(string name, T actual, T expected) => EngineSmokeTests.AssertEq(name, actual, expected);
}
