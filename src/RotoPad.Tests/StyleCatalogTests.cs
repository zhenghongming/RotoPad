using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RotoPad.Core;

namespace RotoPad.Tests;

/// <summary>
/// 外观风格外部配置（StyleCatalog）的读写 / 校验 / 回退测试。
/// 覆盖：round-trip、文件缺失、坏 JSON、空 styles、重复 Id、缺 Name、两段全空、
/// 注释与尾逗号、坏文件备份，以及 PanelStyles 的 UseAll / ResetToBuiltIn。
/// </summary>
public static class StyleCatalogTests
{
    public static void Run()
    {
        Console.WriteLine("外观风格配置:");
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-style-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            TestRoundTrip(dir);
            TestMissingFile(dir);
            TestBrokenJson(dir);
            TestEmptyStyles(dir);
            TestNormalize(dir);
            TestCommentsAndTrailingComma(dir);
            TestBackupBroken(dir);
            TestPanelStylesUseAll();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 忽略清理失败 */ }
        }
    }

    private static string NewPath(string dir, string name) => Path.Combine(dir, name);

    private static StyleCatalogDocument SampleDoc() => new()
    {
        SchemaVersion = StyleCatalog.CurrentSchemaVersion,
        Styles =
        {
            new StyleEntry
            {
                Id = "parchment",
                Name = "羊皮纸 Parchment",
                IsDark = false,
                Wheel = new WheelStyleDto
                {
                    WheelBackground = "#F7DC96",
                    WheelBackgroundMid = "#E9C575",
                    WheelBackgroundMidStop = 0.82,
                    WheelBackgroundEnd = "#B4783A",
                    DiscBase = true,
                    GlowStrength = 0
                },
                Panel = new PanelStyleDto
                {
                    PanelBackground = "#F5D98C",
                    PanelBackgroundEnd = "#C99A55",
                    Accent = "#8A4A12",
                    TextPrimary = "#2E1C06"
                }
            }
        }
    };

    private static void TestRoundTrip(string dir)
    {
        string path = NewPath(dir, "styles.json");
        StyleCatalog.Save(path, SampleDoc());

        string json = File.ReadAllText(path);
        EngineSmokeTests.Assert("保存为 camelCase + 缩进", json.Contains("\"schemaVersion\"")
            && json.Contains("\"wheelBackgroundMidStop\": 0.82") && json.Contains("\n  "),
            json.Substring(0, Math.Min(120, json.Length)));

        var result = StyleCatalog.Load(path);
        EngineSmokeTests.Assert("round-trip：加载成功", result.Success && result.StyleCount == 1,
            result.Error);
        var entry = result.Document!.Styles[0];
        EngineSmokeTests.AssertEq("round-trip：Id", entry.Id, "parchment");
        EngineSmokeTests.AssertEq("round-trip：名称", entry.Name, "羊皮纸 Parchment");
        EngineSmokeTests.Assert("round-trip：轮盘中段参数保留",
            entry.Wheel?.WheelBackgroundMid == "#E9C575" && entry.Wheel?.WheelBackgroundMidStop == 0.82);
        EngineSmokeTests.Assert("round-trip：动作页颜色保留",
            entry.Panel?.Accent == "#8A4A12" && entry.Panel?.PanelBackgroundEnd == "#C99A55");
    }

    private static void TestMissingFile(string dir)
    {
        var result = StyleCatalog.Load(NewPath(dir, "not-exists.json"));
        EngineSmokeTests.Assert("文件不存在：FileExists=false 且不报成功",
            !result.FileExists && !result.Success);
    }

    private static void TestBrokenJson(string dir)
    {
        string path = NewPath(dir, "broken.json");
        File.WriteAllText(path, "{ \"styles\": [ { \"id\": \"x\", ] }");
        var result = StyleCatalog.Load(path);
        EngineSmokeTests.Assert("坏 JSON：加载失败并给出原因",
            !result.Success && result.FileExists && !string.IsNullOrWhiteSpace(result.Error),
            result.Error);
    }

    private static void TestEmptyStyles(string dir)
    {
        string path = NewPath(dir, "empty.json");
        File.WriteAllText(path, "{ \"schemaVersion\": 1, \"styles\": [] }");
        var result = StyleCatalog.Load(path);
        EngineSmokeTests.Assert("空 styles：视为无效（回退内置）",
            !result.Success && !string.IsNullOrWhiteSpace(result.Error), result.Error);
    }

    private static void TestNormalize(string dir)
    {
        string path = NewPath(dir, "normalize.json");
        File.WriteAllText(path, """
        {
          "styles": [
            { "id": "a", "name": "A", "wheel": { "wheelBackground": "#FFFFFF" } },
            { "id": "a", "name": "重复 Id 应被丢弃", "wheel": { "wheelBackground": "#000000" } },
            { "id": "", "name": "无 Id 应被丢弃", "wheel": {} },
            { "id": "b", "wheel": { "wheelBackground": "#111111" } },
            { "id": "c", "name": "两段都空应被丢弃" },
            { "id": "d", "name": "只有面板", "panel": { "accent": "#123456" } }
          ]
        }
        """);
        var result = StyleCatalog.Load(path);
        EngineSmokeTests.Assert("规整：保留 3 款（a / b / d）", result.Success && result.StyleCount == 3,
            $"count={result.StyleCount}, err={result.Error}");
        var styles = result.Document!.Styles;
        EngineSmokeTests.AssertEq("规整：重复 Id 保留第一个", styles.First(s => s.Id == "a").Name, "A");
        EngineSmokeTests.AssertEq("规整：缺 Name 用 Id 顶上", styles.First(s => s.Id == "b").Name, "b");
        EngineSmokeTests.Assert("规整：只有面板段也保留", styles.Any(s => s.Id == "d"));
    }

    private static void TestCommentsAndTrailingComma(string dir)
    {
        string path = NewPath(dir, "comments.json");
        File.WriteAllText(path, """
        {
          // 用户手写注释
          "styles": [
            { "id": "x", "name": "X", "wheel": { "wheelBackground": "#FFFFFF", }, },
          ],
        }
        """);
        var result = StyleCatalog.Load(path);
        EngineSmokeTests.Assert("允许注释与尾逗号", result.Success && result.StyleCount == 1,
            result.Error);
    }

    private static void TestBackupBroken(string dir)
    {
        string path = NewPath(dir, "backup.json");
        File.WriteAllText(path, "not json");
        string? backup = StyleCatalog.BackupBroken(path);
        EngineSmokeTests.Assert("坏文件被改名备份",
            backup is not null && File.Exists(backup) && !File.Exists(path),
            backup ?? "<null>");
    }

    private static void TestPanelStylesUseAll()
    {
        int builtinCount = PanelStyles.BuiltIn.Count;

        var custom = new List<PanelStyleProfile>
        {
            new("my-style", "我的风格", false,
                PanelStyles.BuiltIn.First(p => p.Id == PanelStyles.DefaultId).Colors)
        };
        PanelStyles.UseAll(custom);
        EngineSmokeTests.Assert("UseAll：生效列表被替换", PanelStyles.All.Count == 1
            && PanelStyles.All[0].Id == "my-style");
        EngineSmokeTests.AssertEq("UseAll：Resolve 能取到自定义款",
            PanelStyles.Resolve("my-style").Name, "我的风格");
        EngineSmokeTests.AssertEq("UseAll：配置里被删掉的默认款回退第一款",
            PanelStyles.Resolve("paperglow").Id, "my-style");

        PanelStyles.UseAll(Array.Empty<PanelStyleProfile>());
        EngineSmokeTests.AssertEq("UseAll：空列表保持内置（避免空下拉）",
            PanelStyles.All.Count, builtinCount);

        PanelStyles.ResetToBuiltIn();
        EngineSmokeTests.AssertEq("ResetToBuiltIn：恢复内置目录", PanelStyles.All.Count, builtinCount);
        EngineSmokeTests.AssertEq("ResetToBuiltIn：默认款可解析",
            PanelStyles.Resolve(PanelStyles.DefaultId).Id, PanelStyles.DefaultId);
    }
}
