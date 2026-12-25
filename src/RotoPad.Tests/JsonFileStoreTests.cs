using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>持久化安全性测试用的简单载荷。</summary>
internal sealed class Sample
{
    public int N { get; set; }
}

/// <summary>
/// JsonFileStore 持久化安全性离线测试：原子写入（不残留 .tmp、内容完整）、同一文件的并发保存串行、
/// 损坏文件改名留底、从自动备份快照恢复（较新快照里的同名文件损坏时退到更旧的快照）。
/// </summary>
public static class JsonFileStoreTests
{
    public static async Task Run()
    {
        Console.WriteLine("JsonFileStore 原子写入 / 损坏留底 / 快照回退:");
        string dir = Path.Combine(Path.GetTempPath(), "rp_jsonstore_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "sub", "config.json");   // 子目录不存在 → 保存时自动创建
            await JsonFileStore.SaveAsync(file, new Sample { N = 4 });
            AssertEq("原子保存后可读回", (await JsonFileStore.LoadAsync<Sample>(file))?.N, 4);
            Assert("保存后不残留 .tmp 文件", Directory.GetFiles(Path.GetDirectoryName(file)!, "*.tmp").Length == 0);

            await JsonFileStore.SaveAsync(file, new Sample { N = 9 });
            AssertEq("覆盖保存后读到新值", (await JsonFileStore.LoadAsync<Sample>(file))?.N, 9);

            JsonFileStore.Save(file, new Sample { N = 11 });
            AssertEq("同步保存同样生效", (await JsonFileStore.LoadAsync<Sample>(file))?.N, 11);

   // 同一文件的并发保存：全部完成、不残留临时文件、最终内容是最后一次调用的那一份
            string cfile = Path.Combine(dir, "concurrent.json");
            var saves = Enumerable.Range(1, 40)
                .Select(i => JsonFileStore.SaveAsync(cfile, new Sample { N = i }))
                .ToArray();
            await Task.WhenAll(saves);
            AssertEq("40 个并发保存后文件可解析且是最后一次的内容", (await JsonFileStore.LoadAsync<Sample>(cfile))?.N, 40);
            Assert("并发保存不残留 .tmp", Directory.GetFiles(dir, "concurrent.json*.tmp").Length == 0);

   // 损坏文件：普通加载仍抛异常（导入等场景需要知道文件坏了）；保护式加载改名留底
            string bad = Path.Combine(dir, "bad.json");
            await File.WriteAllTextAsync(bad, "{ this is not json");
            bool threw = false;
            try
            {
                await JsonFileStore.LoadAsync<Sample>(bad);
            }
            catch (JsonException)
            {
                threw = true;
            }

            Assert("损坏 JSON：普通 LoadAsync 仍抛 JsonException", threw);

            var result = await JsonFileStore.LoadProtectingCorruptAsync<Sample>(bad);
            Assert("损坏 JSON：保护式加载返回 Corrupt", result.Status == JsonLoadStatus.Corrupt, result.Status.ToString());
            Assert("损坏文件已改名留底，原位置不再有坏文件",
                result.QuarantinedPath is not null && File.Exists(result.QuarantinedPath) && !File.Exists(bad));
            AssertEq("留底文件保留原始内容",
                (await File.ReadAllTextAsync(result.QuarantinedPath!)).Trim(), "{ this is not json");

            var missing = await JsonFileStore.LoadProtectingCorruptAsync<Sample>(Path.Combine(dir, "missing.json"));
            Assert("文件不存在：Missing", missing.Status == JsonLoadStatus.Missing);

            await JsonFileStore.SaveAsync(bad, new Sample { N = 1 });
            var normal = await JsonFileStore.LoadProtectingCorruptAsync<Sample>(bad);
            AssertEq("正常文件：Ok 且带值", normal.Value?.N, 1);

            await File.WriteAllTextAsync(bad, "[[[");
            var syncResult = JsonFileStore.LoadProtectingCorrupt<Sample>(bad);
            Assert("同步保护式加载同样留底", syncResult.Status == JsonLoadStatus.Corrupt && !File.Exists(bad));

   // 从备份快照恢复
            string backups = Path.Combine(dir, "backups");
            string newer = Path.Combine(backups, "20260101_000000_000");
            string older = Path.Combine(backups, "20251231_000000_000");
            Directory.CreateDirectory(Path.Combine(newer, "pages"));
            Directory.CreateDirectory(Path.Combine(older, "pages"));
            await File.WriteAllTextAsync(Path.Combine(newer, "config.json"), JsonSerializer.Serialize(new Sample { N = 6 }));
            await File.WriteAllTextAsync(Path.Combine(newer, "pages", "p.json"), "{ nope");
            await File.WriteAllTextAsync(Path.Combine(older, "pages", "p.json"), JsonSerializer.Serialize(new Sample { N = 3 }));

            string cfgDest = Path.Combine(dir, "restored-config.json");
            string? hit = JsonFileStore.TryRestoreFromSnapshot<Sample>(backups, "config.json", cfgDest);
            AssertEq("从快照恢复 config.json（命中快照目录）", hit, "20260101_000000_000");
            AssertEq("恢复后的配置可读", (await JsonFileStore.LoadAsync<Sample>(cfgDest))?.N, 6);

            string pageDest = Path.Combine(dir, "restored-page.json");
            string? hit2 = JsonFileStore.TryRestoreFromSnapshot<Sample>(backups, Path.Combine("pages", "p.json"), pageDest);
            AssertEq("较新快照里的同名文件损坏时退到更旧的快照", hit2, "20251231_000000_000");
            AssertEq("恢复后的页面可读", (await JsonFileStore.LoadAsync<Sample>(pageDest))?.N, 3);

            string noneDest = Path.Combine(dir, "none.json");
            Assert("没有可用快照时返回 null 且不产生文件",
                JsonFileStore.TryRestoreFromSnapshot<Sample>(backups, "nothing.json", noneDest) is null
                && !File.Exists(noneDest));
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch
            {
                // 清理失败不影响测试结果
            }
        }
    }

    private static void Assert(string name, bool ok, string? detail = null) => EngineSmokeTests.Assert(name, ok, detail);

    private static void AssertEq<T>(string name, T actual, T expected) => EngineSmokeTests.AssertEq(name, actual, expected);
}
