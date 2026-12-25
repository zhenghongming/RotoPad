using System;
using System.IO;
using RotoPad.Storage.Logs;

namespace RotoPad.Tests;

/// <summary>
/// 日志保留策略：启动时只保留近 N 天（默认 5 天）的按日滚动日志。
/// 重点覆盖：保留窗口边界、非日志文件不被误删、文件名解析失败时的回退、异常安全。
/// </summary>
public static class LogRetentionTests
{
    public static void Run()
    {
        Console.WriteLine("日志保留（LogRetention）:");

   // 1) 文件名识别：只认 rotopad-*.log（大小写不敏感）
        EngineSmokeTests.AssertEq("识别：标准日志名", LogRetention.IsLogFileName("rotopad-2026-09-10.log"), true);
        EngineSmokeTests.AssertEq("识别：大写前缀", LogRetention.IsLogFileName("ROTOPAD-2026-09-10.LOG"), true);
        EngineSmokeTests.AssertEq("识别：非日志扩展名", LogRetention.IsLogFileName("rotopad-2026-09-10.txt"), false);
        EngineSmokeTests.AssertEq("识别：用户自建文件", LogRetention.IsLogFileName("notes.log"), false);
        EngineSmokeTests.AssertEq("识别：归档文件", LogRetention.IsLogFileName("rotopad-archive.zip"), false);

   // 2) 日期解析
        EngineSmokeTests.Assert(
            "解析：正常日期",
            LogRetention.TryParseLogDate("rotopad-2026-09-10.log", out var d) && d == new DateTime(2026, 9, 10),
            "应解析出 2026-09-10");
        EngineSmokeTests.AssertEq("解析：日期格式非法",
            LogRetention.TryParseLogDate("rotopad-notadate.log", out _), false);
        EngineSmokeTests.AssertEq("解析：前缀正确但无日期",
            LogRetention.TryParseLogDate("rotopad-.log", out _), false);

   // 3) 目录不存在 / 空参数：不抛异常，返回 0
        EngineSmokeTests.AssertEq("空目录参数返回 0",
            LogRetention.Cleanup(null, 5, new DateTime(2026, 9, 10)), 0);
        EngineSmokeTests.AssertEq("目录不存在返回 0",
            LogRetention.Cleanup(Path.Combine(Path.GetTempPath(), "rotopad_logs_not_exist_9f3a"), 5, new DateTime(2026, 9, 10)), 0);

   // 4) 核心场景：造 7 天的日志，保留近 5 天（含当天）→ 删除最旧 2 个
        var dir = Path.Combine(Path.GetTempPath(), "rotopad_logs_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var today = new DateTime(2026, 9, 10);
            for (int i = 0; i < 7; i++)
            {
                var day = today.AddDays(-i);
                File.WriteAllText(
                    Path.Combine(dir, "rotopad-" + day.ToString("yyyy-MM-dd") + ".log"),
                    "log " + day.ToString("yyyy-MM-dd"));
            }
   // 用户放进 Logs 的其它文件：任何情况下都不应被删
            File.WriteAllText(Path.Combine(dir, "readme.txt"), "keep me");
            File.WriteAllText(Path.Combine(dir, "rotopad-2019-01-01.txt"), "wrong extension");

            var deleted = LogRetention.Cleanup(dir, 5, today);

            EngineSmokeTests.AssertEq("删除数量（7 个中删 2 个）", deleted, 2);
            EngineSmokeTests.AssertEq("保留当天", File.Exists(Path.Combine(dir, "rotopad-2026-09-10.log")), true);
            EngineSmokeTests.AssertEq("保留 -4 天（窗口边界内）", File.Exists(Path.Combine(dir, "rotopad-2026-09-06.log")), true);
            EngineSmokeTests.AssertEq("删除 -5 天（窗口边界外）", File.Exists(Path.Combine(dir, "rotopad-2026-09-05.log")), false);
            EngineSmokeTests.AssertEq("删除最旧一天", File.Exists(Path.Combine(dir, "rotopad-2026-09-04.log")), false);
            EngineSmokeTests.AssertEq("非日志文件保留", File.Exists(Path.Combine(dir, "readme.txt")), true);
            EngineSmokeTests.AssertEq("扩展名不符的文件保留", File.Exists(Path.Combine(dir, "rotopad-2019-01-01.txt")), true);
            EngineSmokeTests.AssertEq("剩余文件数（5 日志 + 2 其它）", Directory.GetFiles(dir).Length, 7);

   // 5) 幂等：再清一次不应再删
            EngineSmokeTests.AssertEq("重复清理无副作用", LogRetention.Cleanup(dir, 5, today), 0);

   // 6) 保留 1 天（退化边界）：只剩当天
            EngineSmokeTests.AssertEq("保留 1 天时删除 4 个", LogRetention.Cleanup(dir, 1, today), 4);
            EngineSmokeTests.AssertEq("保留 1 天：仅当天留存",
                Directory.GetFiles(dir, "rotopad-*.log").Length, 1);

   // 7) retentionDays < 1 按 1 处理（不因误配置把当天日志也删掉）
            EngineSmokeTests.AssertEq("retentionDays=0 视为 1 天", LogRetention.Cleanup(dir, 0, today), 0);
            EngineSmokeTests.AssertEq("retentionDays=-3 视为 1 天", LogRetention.Cleanup(dir, -3, today), 0);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录清理失败不影响断言 */ }
        }

   // 8) 文件名日期缺失时回退最后写入时间
        var dir2 = Path.Combine(Path.GetTempPath(), "rotopad_logs_fallback_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir2);
        try
        {
            var today = new DateTime(2026, 9, 10);
            var old = Path.Combine(dir2, "rotopad-legacy.log");
            File.WriteAllText(old, "old");
            File.SetLastWriteTime(old, today.AddDays(-30));

            var fresh = Path.Combine(dir2, "rotopad-.log");
            File.WriteAllText(fresh, "fresh");
            File.SetLastWriteTime(fresh, today.AddDays(-1));

            var deleted = LogRetention.Cleanup(dir2, 5, today);
            EngineSmokeTests.AssertEq("回退判定：删除超期文件", deleted, 1);
            EngineSmokeTests.AssertEq("回退判定：旧文件已删", File.Exists(old), false);
            EngineSmokeTests.AssertEq("回退判定：近期文件保留", File.Exists(fresh), true);
        }
        finally
        {
            try { Directory.Delete(dir2, true); } catch { /* 同上 */ }
        }

   // 9) 默认保留天数即产品要求的 5 天
        EngineSmokeTests.AssertEq("默认保留天数", LogRetention.DefaultRetentionDays, 5);
    }
}
