using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>
/// “自动运行 + 事件触发”离线测试：Cron 判定、条件匹配、插值、过滤表达式真值、
/// 以及 AutoRunTask / EventTriggerRule 经 JsonFileStore 的多态往返持久化。
/// 仅引用 Core / Storage，零 Windows/UI 依赖。
/// </summary>
public static class AutomationTests
{
    public static void Run()
    {
        TestCron();
        TestGestureToleranceClamp();
        TestTriggerMatcher();
        TestExpression();
        TestSerialization();
    }

   // ---------------- 过滤表达式求值（ExpressionEngine）----------------
    private static void TestExpression()
    {
        Console.WriteLine("ExpressionEngine:");

        var vars = new Dictionary<string, object?> { ["processName"] = "EverEdit" };
        Assert("= 单等号相等", ExpressionEngine.Eval("processName = \"EverEdit\"", vars) is true);
        Assert("= 单等号不等", ExpressionEngine.Eval("processName = \"calc\"", vars) is false);
        Assert("== 双等号相等（兼容旧写法）", ExpressionEngine.Eval("processName == \"EverEdit\"", vars) is true);
        Assert("!= 不等", ExpressionEngine.Eval("processName != \"EverEdit\"", vars) is false);
        Assert("字符串拼接 +", ExpressionEngine.Eval("\"a\" + \"b\"", vars) is string s && s == "ab");
    }

   // ---------------- Cron ----------------
    private static void TestCron()
    {
        Console.WriteLine("CronExpression:");

        var always = new CronExpression("* * * * * *");
        Assert("任意时刻命中", always.IsHit(Local(2026, 8, 10, 12, 34, 56)));

        var noon = new CronExpression("0 0 12 * * *");
        Assert("12:00:00 命中", noon.IsHit(Local(2026, 8, 10, 12, 0, 0)));
        Assert("12:00:05 不命中(秒)", !noon.IsHit(Local(2026, 8, 10, 12, 0, 5)));
        Assert("13:00:00 不命中(时)", !noon.IsHit(Local(2026, 8, 10, 13, 0, 0)));

        var every15 = new CronExpression("*/15 * * * * *");
        Assert("每15秒 :00 命中", every15.IsHit(Local(2026, 8, 10, 0, 0, 0)));
        Assert("每15秒 :15 命中", every15.IsHit(Local(2026, 8, 10, 0, 0, 15)));
        Assert("每15秒 :07 不命中", !every15.IsHit(Local(2026, 8, 10, 0, 0, 7)));

        var at1305 = new CronExpression("0 5 13 * * *");
        Assert("13:05:00 命中", at1305.IsHit(Local(2026, 8, 10, 13, 5, 0)));
        Assert("13:05:01 不命中(秒)", !at1305.IsHit(Local(2026, 8, 10, 13, 5, 1)));
        Assert("13:06:00 不命中(分)", !at1305.IsHit(Local(2026, 8, 10, 13, 6, 0)));

        var firstDay = new CronExpression("0 0 0 1 * *");
        Assert("每月1号零点命中", firstDay.IsHit(Local(2026, 8, 1, 0, 0, 0)));
        Assert("每月2号零点不命中", !firstDay.IsHit(Local(2026, 8, 2, 0, 0, 0)));

   // 周几：0=周日…6=周六，也接受 7=周日
        var monday9 = new CronExpression("0 0 9 * * 1");
        var monday = NextWeekday(new DateTime(2026, 1, 1), DayOfWeek.Monday);
        Assert("周一 09:00 命中", monday9.IsHit(Local(monday.Year, monday.Month, monday.Day, 9, 0, 0)));
        Assert("周一 09:00:01 不命中(秒)", !monday9.IsHit(Local(monday.Year, monday.Month, monday.Day, 9, 0, 1)));
        var tuesday = monday.AddDays(1);
        Assert("周二 09:00 不命中(周几)", !monday9.IsHit(Local(tuesday.Year, tuesday.Month, tuesday.Day, 9, 0, 0)));

   // 非法表达式应抛 FormatException（字段数不足）
        bool threw = false;
        try { _ = new CronExpression("0 0 12 * *"); }
        catch (FormatException) { threw = true; }
        Assert("字段数不足抛 FormatException", threw);

   // 步长 a/n（不带区间）按 a-上限/n 展开（标准 cron 语义）：0 0/5 等价于 0 0-59/5
        var every5min = new CronExpression("0 0/5 * * * *");
        Assert("每5分 :00 命中", every5min.IsHit(Local(2026, 8, 10, 9, 0, 0)));
        Assert("每5分 :05 命中", every5min.IsHit(Local(2026, 8, 10, 9, 5, 0)));
        Assert("每5分 :07 不命中", !every5min.IsHit(Local(2026, 8, 10, 9, 7, 0)));

   // 周几取值 0-7，7 等于周日（0）：5-7 → 周五 / 周六 / 周日
        var friToSun = new CronExpression("0 0 9 * * 5-7");
        Assert("周 5-7 周六(2026-12-19) 09:00 命中", friToSun.IsHit(Local(2026, 12, 19, 9, 0, 0)));
        Assert("周 5-7 周日(2026-12-20) 09:00 命中", friToSun.IsHit(Local(2026, 12, 20, 9, 0, 0)));
        Assert("周 5-7 周一(2026-12-21) 09:00 不命中", !friToSun.IsHit(Local(2026, 12, 21, 9, 0, 0)));

   // 周 1-7 覆盖周一到周日；0-7 同样是全部
        var allWeek = new CronExpression("0 0 9 * * 1-7");
        bool allHit = true;
        for (int d = 14; d <= 20; d++)
        {
            allHit = allHit && allWeek.IsHit(Local(2026, 12, d, 9, 0, 0));
        }

        Assert("周 1-7 周一到周日都命中", allHit);
        Assert("周 0-7 周二(2026-12-15) 09:00 命中", new CronExpression("0 0 9 * * 0-7").IsHit(Local(2026, 12, 15, 9, 0, 0)));

   // 单独的 7 即周日
        var sunday7 = new CronExpression("0 0 9 * * 7");
        Assert("周 7 周日(2026-12-20) 09:00 命中", sunday7.IsHit(Local(2026, 12, 20, 9, 0, 0)));
        Assert("周 7 周一(2026-12-21) 09:00 不命中", !sunday7.IsHit(Local(2026, 12, 21, 9, 0, 0)));

   // ToString() 输出（周几已归一化为 0-6）应仍可被自身解析
        var roundTrip = new CronExpression(friToSun.ToString());
        Assert("ToString 可被重新解析", roundTrip.IsHit(Local(2026, 12, 20, 9, 0, 0)) && !roundTrip.IsHit(Local(2026, 12, 21, 9, 0, 0)));

   // LatestHit：在「上次轮询 → 这次轮询」区间里找最晚的命中时刻（调度器据此补判，不再只看此刻）
        var hourly5 = new CronExpression("0 5 * * * *");
        AssertEq("区间跨过计划点 → 命中 12:05:00",
            hourly5.LatestHit(Local(2026, 8, 10, 12, 4, 59), Local(2026, 8, 10, 12, 5, 5)),
            Local(2026, 8, 10, 12, 5, 0));
        AssertEq("区间不含计划点 → null",
            hourly5.LatestHit(Local(2026, 8, 10, 12, 6, 0), Local(2026, 8, 10, 12, 59, 59)),
            (DateTime?)null);
        AssertEq("计划点恰为区间起点 → 命中",
            hourly5.LatestHit(Local(2026, 8, 10, 12, 5, 0), Local(2026, 8, 10, 12, 5, 0)),
            Local(2026, 8, 10, 12, 5, 0));
        AssertEq("起点晚于终点（时钟回拨）→ null",
            hourly5.LatestHit(Local(2026, 8, 10, 12, 6, 0), Local(2026, 8, 10, 12, 5, 0)),
            (DateTime?)null);

   // 睡眠唤醒：23:00 → 次日 08:00:03 之间整点计划出现了 9 次，只报最晚的一次（调度器据此只补跑一次）
        var hourly = new CronExpression("0 0 * * * *");
        AssertEq("长区间取最晚命中（补跑一次）",
            hourly.LatestHit(Local(2026, 8, 10, 23, 0, 1), Local(2026, 8, 11, 8, 0, 3)),
            Local(2026, 8, 11, 8, 0, 0));
        AssertEq("长区间不含计划点 → null",
            hourly.LatestHit(Local(2026, 8, 10, 8, 0, 1), Local(2026, 8, 10, 8, 59, 59)),
            (DateTime?)null);

   // 秒级计划与毫秒截断
        var every30s = new CronExpression("*/30 * * * * *");
        AssertEq("秒级计划在区间内取最晚",
            every30s.LatestHit(Local(2026, 8, 10, 12, 0, 10), Local(2026, 8, 10, 12, 0, 45)),
            Local(2026, 8, 10, 12, 0, 30));
        var alwaysHit = new CronExpression("* * * * * *");
        var t = Local(2026, 8, 10, 23, 59, 59);
        AssertEq("跨日区间、毫秒输入按秒截断",
            alwaysHit.LatestHit(t.AddHours(-2).AddMilliseconds(400), t.AddMilliseconds(999)),
            t);

   // 与 IsHit 口径一致：LatestHit 命中的时刻本身一定 IsHit；区间内逐秒判定与 LatestHit 一致
        var spot = new CronExpression("15,45 */10 * * * *");
        var from = Local(2026, 12, 20, 23, 50, 0);
        var to = Local(2026, 12, 21, 0, 21, 30);
        DateTime? brute = null;
        for (DateTime s = from; s <= to; s = s.AddSeconds(1))
        {
            if (spot.IsHit(s)) brute = s;
        }

        var fast = spot.LatestHit(from, to);
        Assert("粗筛结果与逐秒扫描一致", brute == fast && (fast is null || spot.IsHit(fast.Value)));
        AssertEq("逐秒扫描的期望值（0:20 这一分钟里最晚的命中是 :45）", brute, Local(2026, 12, 21, 0, 20, 45));

   // Kind=Unspecified 的时间按表面时刻判定，不能被 ToLocalTime 当成 UTC 换算（东八区 09:00 会变 17:00）
        var plain = new DateTime(2026, 12, 21, 0, 20, 45);   // Kind = Unspecified
        Assert("Unspecified 时刻按表面时间命中", spot.IsHit(plain));
        AssertEq("Unspecified 区间按表面时间补判", spot.LatestHit(plain, plain), plain);

        var utc = new DateTime(2026, 8, 10, 4, 0, 0, DateTimeKind.Utc);
        AssertEq("Utc 时刻换算到本地后判定（返回本地时间）", alwaysHit.LatestHit(utc, utc), utc.ToLocalTime());
    }

   /// <summary>方向容差上限：相邻方向相隔 45°，配置里的容差过大时按 44 生效。</summary>
    private static void TestGestureToleranceClamp()
    {
        Console.WriteLine("手势容差钳制（MouseGestureConfig.EffectiveToleranceDeg）:");
        var cfg = new MouseGestureConfig();
        AssertEq("默认 30 原样生效", cfg.EffectiveToleranceDeg, 30);

        cfg.ToleranceDeg = 50;
        AssertEq("超过 45 的容差钳制到 44", cfg.EffectiveToleranceDeg, 44);

        cfg.ToleranceDeg = 0;
        AssertEq("0 钳制到 1", cfg.EffectiveToleranceDeg, 1);

        cfg.ToleranceDeg = 35;
        AssertEq("范围内的值不变", cfg.EffectiveToleranceDeg, 35);
    }

   // ---------------- 条件匹配 / 插值 / 真值 ----------------
    private static void TestTriggerMatcher()
    {
        Console.WriteLine("TriggerMatcher:");

        var outn = new Dictionary<string, object?> { ["processName"] = "notepad" };
        Assert("精确匹配", TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "notepad" }, outn));
        Assert("忽略大小写", TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "NOTEPAD" }, outn));
        Assert("去 .exe 等价", TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "notepad.exe" }, outn));
        Assert("值不符不匹配", !TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "calc" }, outn));

        var multi = new Dictionary<string, object?> { ["processName"] = "b" };
        Assert("多值 ; 命中", TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "a;b" }, multi));
        Assert("多值 ; 不命中", !TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["processName"] = "a;c" }, multi));

        var nameOut = new Dictionary<string, object?> { ["name"] = "foobar" };
        Assert("regex 命中", TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["name"] = "regex:^foo" }, nameOut));
        Assert("regex 不命中", !TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["name"] = "regex:^bar" }, nameOut));

        Assert("缺键不匹配", !TriggerMatcher.MatchConditions(new Dictionary<string, string> { ["missing"] = "x" }, outn));
        Assert("空条件恒匹配", TriggerMatcher.MatchConditions(new Dictionary<string, string>(), outn));

   // 插值
        var ip = new Dictionary<string, object?> { ["name"] = "cmd", ["time"] = "12:00" };
        AssertEq("插值替换", TriggerMatcher.Interpolate("run {name} at {time}", ip), "run cmd at 12:00");
        AssertEq("插值空模板", (TriggerMatcher.Interpolate("", ip) ?? string.Empty), string.Empty);
        AssertEq("插值 null 模板", (TriggerMatcher.Interpolate(null, ip) ?? string.Empty), string.Empty);

   // 真值
        Assert("null 为假", !TriggerMatcher.IsTruthy(null));
        Assert("true 为真", TriggerMatcher.IsTruthy(true));
        Assert("false 为假", !TriggerMatcher.IsTruthy(false));
        Assert("空串为假", !TriggerMatcher.IsTruthy(string.Empty));
        Assert("非空串为真", TriggerMatcher.IsTruthy("x"));
        Assert("0 为假", !TriggerMatcher.IsTruthy(0));
        Assert("1 为真", TriggerMatcher.IsTruthy(1));
    }

   // ---------------- JSON 往返持久化 ----------------
    private static void TestSerialization()
    {
        Console.WriteLine("AutoRun / EventTrigger 持久化:");

        var cfg = new AppConfig();
        cfg.AutoRuns.Add(new AutoRunTask
        {
            Kind = AutoRunKind.Scheduled,
            ActionRef = "act-123",
            Cron = "0 5 13 * * *",
            DelaySeconds = 3,
            LimitHost = "HOST",
            Enabled = true,
        });
        cfg.AutoRuns.Add(new AutoRunTask
        {
            Kind = AutoRunKind.Startup,
            ActionRef = "act-456",
            Enabled = true,
            OnlyOncePerBoot = true,
        });
        cfg.EventTriggers.Add(new EventTriggerRule
        {
            EventType = "ProcessStarted",
            Description = "记事本启动",
            Conditions = new Dictionary<string, string> { ["processName"] = "notepad" },
            FilterExpression = "1 == 1",
            ActionRef = "act-123",
            Params = "{processName}",
            DelaySeconds = 1,
            LimitHost = string.Empty,
            Enabled = true,
            StopAfterMatch = true,
        });

        string tmp = Path.GetTempFileName();
        try
        {
            JsonFileStore.SaveAsync(tmp, cfg).GetAwaiter().GetResult();
            var back = JsonFileStore.LoadAsync<AppConfig>(tmp).GetAwaiter().GetResult();
            Assert("配置反序列化非 null", back is not null);
            if (back is null) return;

            AssertEq("AutoRuns 数量", back.AutoRuns.Count, 2);
            AssertEq("EventTriggers 数量", back.EventTriggers.Count, 1);

            var ar = back.AutoRuns[0];
            AssertEq("AutoRun.Kind 往返", (int)ar.Kind, (int)AutoRunKind.Scheduled);
            AssertEq("AutoRun.Cron 往返", ar.Cron ?? string.Empty, "0 5 13 * * *");
            AssertEq("AutoRun.DelaySeconds 往返", ar.DelaySeconds, 3);
            AssertEq("AutoRun.LimitHost 往返", ar.LimitHost ?? string.Empty, "HOST");
            AssertEq("AutoRun.Enabled 往返", ar.Enabled, true);

            var ar2 = back.AutoRuns[1];
            AssertEq("AutoRun2.Kind 往返", (int)ar2.Kind, (int)AutoRunKind.Startup);
            AssertEq("AutoRun2.OnlyOncePerBoot 往返", ar2.OnlyOncePerBoot, true);

            var tr = back.EventTriggers[0];
            AssertEq("EventType 往返", tr.EventType, "ProcessStarted");
            AssertEq("Conditions 往返", tr.Conditions.TryGetValue("processName", out var pn) ? pn : string.Empty, "notepad");
            AssertEq("FilterExpression 往返", tr.FilterExpression ?? string.Empty, "1 == 1");
            AssertEq("StopAfterMatch 往返", tr.StopAfterMatch, true);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

   // ---------------- 辅助 ----------------
    private static DateTime Local(int y, int mo, int d, int h, int mi, int s) =>
        new DateTime(y, mo, d, h, mi, s, DateTimeKind.Local);

    private static DateTime NextWeekday(DateTime start, DayOfWeek target)
    {
        int add = ((int)target - (int)start.DayOfWeek + 7) % 7;
        return start.AddDays(add);
    }

    private static void Assert(string name, bool ok) => EngineSmokeTests.Assert(name, ok);
    private static void AssertEq<T>(string name, T actual, T expected) => EngineSmokeTests.AssertEq(name, actual, expected);
}
