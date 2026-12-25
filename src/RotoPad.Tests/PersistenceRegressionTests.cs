using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using RotoPad.App.Services;
using RotoPad.Core.Models;
using RotoPad.Storage.Backup;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>
/// 备份、恢复与回收站的提交顺序回归。所有测试用独立临时目录，不碰真实用户 Data。
/// </summary>
public static class PersistenceRegressionTests
{
    public static async Task Run()
    {
        Console.WriteLine("持久化提交回归:");
        await TestBackupSnapshotAtomicity();
        await TestBackupCatchUpAndFlush();
        TestRestoreStagingAndRollback();
        TestRecycleBinFailureRollback();
    }

    private static string NewTempBase()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-persist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch { /* 临时目录清理失败不影响测试结果 */ }
    }

    private static async Task TestBackupSnapshotAtomicity()
    {
        string root = NewTempBase();
        try
        {
            string data = Path.Combine(root, "Data");
            Directory.CreateDirectory(Path.Combine(data, "icons"));
            File.WriteAllText(Path.Combine(data, "config.json"), "{}");
            string locked = Path.Combine(data, "icons", "locked.png");
            File.WriteAllText(locked, "probe");

            bool threw = false;
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { await DataBackupService.SnapshotAsync(10, throwOnFailure: true, baseDir: root); }
                catch { threw = true; }
            }

            string backups = Path.Combine(data, "backups");
            bool noPartial = !Directory.Exists(backups) || Directory.GetDirectories(backups).Length == 0;
            EngineSmokeTests.Assert("手动备份：文件被占用时如实报告失败", threw);
            EngineSmokeTests.Assert("手动备份：失败不留下半份正式快照", noPartial);

            await DataBackupService.SnapshotAsync(10, throwOnFailure: true, baseDir: root);
            var snapshotDirs = Directory.GetDirectories(backups);
            EngineSmokeTests.Assert("手动备份：解除占用后生成完整快照",
                snapshotDirs.Length == 1
                && File.Exists(Path.Combine(snapshotDirs[0], "icons", "locked.png")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestRestoreStagingAndRollback()
    {
        string root = NewTempBase();
        try
        {
            string data = Path.Combine(root, "Data");
            Directory.CreateDirectory(data);
            string config = Path.Combine(data, "config.json");
            File.WriteAllText(config, "{}");
            string zip = Path.Combine(root, "backup.rotopadbak");
            var service = new DataMaintenanceService(root);
            service.BackupData(zip);

            File.WriteAllText(config, "{\"online\":true}");
            string extra = Path.Combine(data, "online-extra.txt");
            File.WriteAllText(extra, "x");

            service.RestoreData(zip);
            EngineSmokeTests.Assert("恢复：合法备份完整替换线上数据",
                File.ReadAllText(config) == "{}" && !File.Exists(extra));

            string before = File.ReadAllText(config);
            string badZip = Path.Combine(root, "bad.zip");
            using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("config.json");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("not-json");
            }

            bool rejected = false;
            try { service.RestoreData(badZip); }
            catch { rejected = true; }

            EngineSmokeTests.Assert("恢复：无效备份被拒绝", rejected);
            EngineSmokeTests.Assert("恢复：拒绝时线上数据完全未改动", File.ReadAllText(config) == before);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static async Task TestBackupCatchUpAndFlush()
    {
        string root = NewTempBase();
        try
        {
            string data = Path.Combine(root, "Data");
            Directory.CreateDirectory(data);
            string config = Path.Combine(data, "config.json");
            File.WriteAllText(config, "{\"version\":1}");

            await DataBackupService.BackupAsync(5, root);
            File.WriteAllText(config, "{\"version\":2}");
            await DataBackupService.BackupAsync(5, root);
            File.WriteAllText(config, "{\"version\":3}");
            await DataBackupService.BackupAsync(5, root);

            bool flushed = await DataBackupService.FlushPendingAsync(5, root);
            string backups = Path.Combine(data, "backups");
            var latest = Directory.Exists(backups)
                ? Directory.GetDirectories(backups).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault()
                : null;
            EngineSmokeTests.Assert("自动备份：退出前 Flush 立即补拍未覆盖的最新修改",
                flushed && latest is not null
                && File.Exists(Path.Combine(latest, "config.json"))
                && File.ReadAllText(Path.Combine(latest, "config.json")).Contains("\"version\":3"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestRecycleBinFailureRollback()
    {
        string root = NewTempBase();
        try
        {
            string data = Path.Combine(root, "Data");
            Directory.CreateDirectory(data);
            string file = Path.Combine(data, "recyclebin.json");
            var stored = new List<RecycledItem>();
            for (int i = 0; i < 200; i++)
            {
                stored.Add(new RecycledItem
                {
                    Action = new SimpleAction { Id = "old-" + i, Name = "old-" + i },
                    DeletedAt = new DateTime(2026, 1, 1).AddMinutes(i)
                });
            }

            JsonFileStore.Save(file, stored);
            var bin = new RecycleBinService(data);
            bin.Load();

            bool threw = false;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try
                {
                    bin.Add(new SimpleAction { Id = "new-entry", Name = "new-entry" }, null, null);
                }
                catch
                {
                    threw = true;
                }
            }

            EngineSmokeTests.Assert("回收站：写盘失败会抛出异常", threw);
            EngineSmokeTests.Assert("回收站：写盘失败不提前裁剪/污染内存",
                bin.Items.Count == 200 && bin.Items.Any(x => x.Action.Id == "old-0")
                && bin.Items.All(x => x.Action.Id != "new-entry"));

            // 文件锁释放后做一次无关正常保存；旧实现会在下一次成功保存时把已裁剪的状态写盘。
            bin.Remove("not-present");
            var reloaded = new RecycleBinService(data);
            reloaded.Load();
            EngineSmokeTests.Assert("回收站：后续保存不会把失败操作扩散落盘",
                reloaded.Items.Count == 200 && reloaded.Items.Any(x => x.Action.Id == "old-0"));
        }
        finally
        {
            TryDelete(root);
        }
    }
}
