using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;

namespace RotoPad.Tests;

/// <summary>
/// 文件夹/文件列表动作的纯逻辑测试。
/// 覆盖命令行引号规则、路径展开、列表解析、序列化兼容与动作特征判定；
/// 不启动任何窗口 / 第三方文件管理器，可完全离线运行。
/// </summary>
public static class FolderListTests
{
    public static void Run()
    {
        Console.WriteLine("文件（夹）列表动作:");
        TestQuotePath();
        TestArguments();
        TestExpandPath();
        TestResolve();
        TestLooksLikeDirectory();
        TestShellOpenStartInfo();
        TestSelectForBulk();
        TestBulkArguments();
        TestSerialization();
        TestTraits();
    }

   // ---------------- 引号与根目录 ----------------

    private static void TestQuotePath()
    {
        EngineSmokeTests.AssertEq("引号：普通路径", FileManagerArgumentBuilder.QuotePath(@"C:\a b"), "\"C:\\a b\"");
        EngineSmokeTests.AssertEq("引号：末尾反斜杠被去掉", FileManagerArgumentBuilder.QuotePath(@"C:\a b\"), "\"C:\\a b\"");
        EngineSmokeTests.AssertEq("引号：盘符根目录不加引号", FileManagerArgumentBuilder.QuotePath(@"C:\"), @"C:\");
        EngineSmokeTests.AssertEq("引号：UNC 共享根去尾斜杠", FileManagerArgumentBuilder.QuotePath(@"\\srv\share\"), "\"\\\\srv\\share\"");
        EngineSmokeTests.AssertEq("引号：路径中的双引号被剔除", FileManagerArgumentBuilder.QuotePath("C:\\a\"b"), "\"C:\\ab\"");
        EngineSmokeTests.AssertEq("引号：空路径", FileManagerArgumentBuilder.QuotePath(null), "\"\"");
    }

   // ---------------- 各文件管理器的命令行 ----------------

    private static void TestArguments()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_folderlist_" + Guid.NewGuid().ToString("N"));
        string sub = Path.Combine(root, "子目录 空格");
        string file = Path.Combine(root, "a b.txt");

        Directory.CreateDirectory(sub);
        File.WriteAllText(file, "x");

        try
        {
   // 资源管理器：打开目录 / 定位文件 / 打开文件
            EngineSmokeTests.AssertEq(
                "资源管理器：打开目录",
                FileManagerArgumentBuilder.Build(new FileManagerProfile { Kind = FileManagerKind.Explorer }, sub, false),
                FileManagerArgumentBuilder.QuotePath(sub));

            EngineSmokeTests.AssertEq(
                "资源管理器：定位文件（/select,）",
                FileManagerArgumentBuilder.Build(new FileManagerProfile { Kind = FileManagerKind.Explorer }, file, true),
                "/select," + FileManagerArgumentBuilder.QuotePath(file));

            EngineSmokeTests.AssertEq(
                "资源管理器：打开文件",
                FileManagerArgumentBuilder.Build(new FileManagerProfile { Kind = FileManagerKind.Explorer }, file, false),
                FileManagerArgumentBuilder.QuotePath(file));

   // Total Commander / Q-Dir
            EngineSmokeTests.AssertEq(
                "Total Commander：/O /T /L=",
                FileManagerArgumentBuilder.Build(new FileManagerProfile { Kind = FileManagerKind.TotalCommander }, sub, false),
                "/O /T /L=" + FileManagerArgumentBuilder.QuotePath(sub));

            EngineSmokeTests.AssertEq(
                "Q-Dir：直接传路径",
                FileManagerArgumentBuilder.Build(new FileManagerProfile { Kind = FileManagerKind.QDir }, sub, false),
                FileManagerArgumentBuilder.QuotePath(sub));

   // 自定义模板
            var custom = new FileManagerProfile { Kind = FileManagerKind.Custom, ArgumentTemplate = "{folder}" };
            EngineSmokeTests.AssertEq(
                "自定义模板：{folder} 取所在目录",
                FileManagerArgumentBuilder.Build(custom, file, true),
                FileManagerArgumentBuilder.QuotePath(root));

            custom.ArgumentTemplate = "{path}|{file}";
            EngineSmokeTests.AssertEq(
                "自定义模板：{path} + {file}",
                FileManagerArgumentBuilder.Build(custom, file, false),
                FileManagerArgumentBuilder.QuotePath(file) + "|a b.txt");

            custom.ArgumentTemplate = "";
            EngineSmokeTests.AssertEq(
                "自定义模板：空模板等价 {path}",
                FileManagerArgumentBuilder.Build(custom, sub, false),
                FileManagerArgumentBuilder.QuotePath(sub));

   // 默认（null）走系统/资源管理器
            EngineSmokeTests.AssertEq(
                "默认配置：目录",
                FileManagerArgumentBuilder.Build(null, sub, false),
                FileManagerArgumentBuilder.QuotePath(sub));
        }
        finally
        {
            TryDelete(root);
        }
    }

   // ---------------- 路径展开 ----------------

    private static void TestExpandPath()
    {
        EngineSmokeTests.AssertEq("展开：空值", FolderListResolver.ExpandPath("   "), string.Empty);
        EngineSmokeTests.AssertEq("展开：去包裹引号", FolderListResolver.ExpandPath("  \"C:\\x y\"  "), @"C:\x y");
        EngineSmokeTests.AssertEq(
            "展开：~ 为用户目录",
            FolderListResolver.ExpandPath("~"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        string temp = FolderListResolver.ExpandPath("%TEMP%");
        EngineSmokeTests.Assert("展开：%TEMP% 不再含百分号", temp.Length > 0 && !temp.Contains('%'), temp);
    }

   // ---------------- 列表解析 ----------------

    private static void TestResolve()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_folderlist_" + Guid.NewGuid().ToString("N"));
        string sub = Path.Combine(root, "子目录");
        string file = Path.Combine(root, "a.txt");
        string missing = Path.Combine(root, "不存在");

        Directory.CreateDirectory(sub);
        File.WriteAllText(file, "x");

        try
        {
            var def = new FolderListDef
            {
                Items = new List<FolderListItem>
                {
                    new() { Path = sub },
                    new() { Path = file },
                    new() { Separator = true },
                    new() { Path = "   " },
                    new() { Path = missing },
                    new() { Path = sub, DisplayName = "自定义名称" }
                }
            };

            var items = FolderListResolver.Resolve(def);

            EngineSmokeTests.AssertEq("解析：空路径被跳过", items.Count, 5);
            EngineSmokeTests.AssertEq("解析：目录判定", items[0].IsDirectory, true);
            EngineSmokeTests.AssertEq("解析：目录存在", items[0].Exists, true);
            EngineSmokeTests.AssertEq("解析：显示名取末段", items[0].DisplayName, "子目录");
            EngineSmokeTests.AssertEq("解析：文件判定", items[1].IsDirectory, false);
            EngineSmokeTests.AssertEq("解析：分隔线保留", items[2].IsSeparator, true);
            EngineSmokeTests.AssertEq("解析：失效路径标记", items[3].Exists, false);
            EngineSmokeTests.AssertEq("解析：失效路径按无扩展名猜为目录", items[3].IsDirectory, true);
            EngineSmokeTests.AssertEq("解析：自定义显示名", items[4].DisplayName, "自定义名称");

            def.IncludeFiles = false;
            var foldersOnly = FolderListResolver.Resolve(def);
            EngineSmokeTests.AssertEq("解析：关闭文件项后过滤文件", foldersOnly.Count, 4);
            EngineSmokeTests.Assert(
                "解析：过滤后不再含 a.txt",
                foldersOnly.All(i => !i.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase)));

            EngineSmokeTests.AssertEq(
                "解析：根目录显示名回退完整路径",
                FolderListResolver.GetFallbackDisplayName(@"D:\"),
                @"D:\");
        }
        finally
        {
            TryDelete(root);
        }
    }

   // ---------------- 失效路径的类型猜测（决定图标） ----------------

    private static void TestLooksLikeDirectory()
    {
        EngineSmokeTests.AssertEq("猜型：无扩展名视为目录", FolderListResolver.LooksLikeDirectory(@"D:\proj\bin"), true);
        EngineSmokeTests.AssertEq("猜型：结尾反斜杠视为目录", FolderListResolver.LooksLikeDirectory(@"D:\proj\bin\"), true);
        EngineSmokeTests.AssertEq("猜型：结尾正斜杠视为目录", FolderListResolver.LooksLikeDirectory("D:/proj/bin/"), true);
        EngineSmokeTests.AssertEq("猜型：有扩展名视为文件", FolderListResolver.LooksLikeDirectory(@"D:\proj\a.pdf"), false);
        EngineSmokeTests.AssertEq("猜型：带点目录名仍判文件（保守）", FolderListResolver.LooksLikeDirectory(@"D:\v1.0"), false);
        EngineSmokeTests.AssertEq("猜型：空路径", FolderListResolver.LooksLikeDirectory(""), false);
    }

   // ---------------- 打开文件时的工作目录 ----------------

    private static void TestShellOpenStartInfo()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_folderlist_" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(root, "a b.txt");

        Directory.CreateDirectory(root);
        File.WriteAllText(file, "x");

        try
        {
            var psi = FileManagerLauncher.BuildShellOpenStartInfo(file);
            EngineSmokeTests.AssertEq("打开文件：走系统关联程序", psi.UseShellExecute, true);
            EngineSmokeTests.AssertEq("打开文件：目标为文件本身", psi.FileName, file);
            EngineSmokeTests.AssertEq("打开文件：工作目录=文件所在目录", psi.WorkingDirectory, root);
        }
        finally
        {
            TryDelete(root);
        }
    }

   // ---------------- 一键打开全部（批量挑选） ----------------

   /// <summary>
   /// 自定义文件管理器的批量参数（一次进程启动传多个路径）。
   /// <c>--tabs {paths}</c> 仅作为预留示例，用于校验模板机制本身；当前常用文件管理器无需多参数也能满足需求。
   /// </summary>
    private static void TestBulkArguments()
    {
        var bulkProfile = new FileManagerProfile
        {
            Kind = FileManagerKind.Custom,
            ExePath = @"C:\Tools\FileManager\FileManager.exe",
            BulkArgumentTemplate = "--tabs {paths}"
        };

   // 1) 盘符根目录：不加引号（"C:\" 会被转义成 C:"，反而错）
        string? args = FileManagerArgumentBuilder.BuildBulk(bulkProfile, new[] { @"C:\", @"D:\" });
        EngineSmokeTests.AssertEq("批量：盘符根目录 --tabs {paths}", args, @"--tabs C:\ D:\");

   // 2) 含空格的目录 → 各自加引号
        args = FileManagerArgumentBuilder.BuildBulk(bulkProfile,
            new[] { @"C:\Program Files", @"D:\我的 文档\" });
        EngineSmokeTests.AssertEq("批量：含空格路径加引号、去尾斜杠", args,
            "--tabs \"C:\\Program Files\" \"D:\\我的 文档\"");

   // 3) {count} 占位符
        var withCount = new FileManagerProfile
        {
            Kind = FileManagerKind.Custom,
            BulkArgumentTemplate = "--tabs {paths} --count {count}"
        };
        EngineSmokeTests.AssertEq("批量：{count} 展开",
            FileManagerArgumentBuilder.BuildBulk(withCount, new[] { @"C:\", @"D:\", @"E:\" }),
            @"--tabs C:\ D:\ E:\ --count 3");

   // 4) 占位符大小写不敏感
        EngineSmokeTests.AssertEq("批量：占位符大小写不敏感",
            FileManagerArgumentBuilder.BuildBulk(
                new FileManagerProfile { Kind = FileManagerKind.Custom, BulkArgumentTemplate = "--tabs {PATHS}" },
                new[] { @"C:\" }),
            @"--tabs C:\");

   // 5) 模板留空 → 不支持批量（调用方逐个打开）
        EngineSmokeTests.Assert("批量：模板留空返回 null",
            FileManagerArgumentBuilder.BuildBulk(
                new FileManagerProfile { Kind = FileManagerKind.Custom }, new[] { @"C:\" }) is null);

   // 6) 模板漏了 {paths} → 视为不支持，避免把路径整批丢掉
        EngineSmokeTests.Assert("批量：模板缺 {paths} 返回 null",
            FileManagerArgumentBuilder.BuildBulk(
                new FileManagerProfile { Kind = FileManagerKind.Custom, BulkArgumentTemplate = "--tabs" },
                new[] { @"C:\" }) is null);

   // 7) 内置类型不参与批量（各版本参数差异太大，逐个最稳）
        foreach (var kind in new[] { FileManagerKind.SystemDefault, FileManagerKind.Explorer,
                     FileManagerKind.TotalCommander, FileManagerKind.QDir })
        {
            EngineSmokeTests.Assert($"批量：{kind} 不支持批量",
                FileManagerArgumentBuilder.BuildBulk(
                    new FileManagerProfile { Kind = kind, BulkArgumentTemplate = "--tabs {paths}" },
                    new[] { @"C:\" }) is null);
        }

   // 8) 空列表 / null / 全是空串 → null（不启动进程）
        EngineSmokeTests.Assert("批量：空列表返回 null",
            FileManagerArgumentBuilder.BuildBulk(bulkProfile, Array.Empty<string>()) is null);
        EngineSmokeTests.Assert("批量：null 列表返回 null",
            FileManagerArgumentBuilder.BuildBulk(bulkProfile, null) is null);
        EngineSmokeTests.Assert("批量：全空路径返回 null",
            FileManagerArgumentBuilder.BuildBulk(bulkProfile, new[] { "", "  " }) is null);
        EngineSmokeTests.Assert("批量：profile 为 null 返回 null",
            FileManagerArgumentBuilder.BuildBulk(null, new[] { @"C:\" }) is null);

   // 9) 序列化往返：新字段随配置保存/读取（旧配置缺该字段时为空 = 逐个打开）
        var json = JsonSerializer.Serialize(bulkProfile);
        var back = JsonSerializer.Deserialize<FileManagerProfile>(json)!;
        EngineSmokeTests.AssertEq("批量：BulkArgumentTemplate 序列化往返",
            back.BulkArgumentTemplate, "--tabs {paths}");

        var legacy = JsonSerializer.Deserialize<FileManagerProfile>(
            "{\"Kind\":4,\"ExePath\":\"x.exe\",\"ArgumentTemplate\":\"{path}\"}")!;
        EngineSmokeTests.AssertEq("批量：旧配置缺字段 = 空（逐个打开）",
            legacy.BulkArgumentTemplate, string.Empty);
    }

    private static void TestSelectForBulk()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_bulk_" + Guid.NewGuid().ToString("N"));
        string dir1 = Path.Combine(root, "目录一");
        string dir2 = Path.Combine(root, "目录二");
        string file = Path.Combine(root, "a.pdf");
        string missingDir = Path.Combine(root, "不存在目录");

        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);
        File.WriteAllText(file, "x");

        try
        {
            var def = new FolderListDef
            {
                Items = new List<FolderListItem>
                {
                    new() { Path = dir1 },
                    new() { Separator = true },
                    new() { Path = file },
                    new() { Path = missingDir },
                    new() { Path = dir2 }
                }
            };

            var items = FolderListResolver.Resolve(def);

            var folders = FolderListResolver.SelectForBulk(items, BulkOpenKind.Folders);
            EngineSmokeTests.AssertEq("批量：文件夹数量（跳过文件/分隔线/失效）", folders.Count, 2);
            EngineSmokeTests.Assert("批量：全为已存在目录", folders.All(i => i.Exists && i.IsDirectory));
            EngineSmokeTests.Assert("批量：不含失效目录", folders.All(i => i.Path != missingDir));

            var files = FolderListResolver.SelectForBulk(items, BulkOpenKind.Files);
            EngineSmokeTests.AssertEq("批量：文件数量", files.Count, 1);
            EngineSmokeTests.AssertEq("批量：文件路径", files[0].Path, file);

            EngineSmokeTests.AssertEq("批量：None 不打开任何项", FolderListResolver.SelectForBulk(items, BulkOpenKind.None).Count, 0);
            EngineSmokeTests.AssertEq("批量：空列表不抛异常", FolderListResolver.SelectForBulk(null, BulkOpenKind.Files).Count, 0);
        }
        finally
        {
            TryDelete(root);
        }
    }

   // ---------------- 序列化兼容 ----------------
    private static void TestSerialization()
    {
   // 按类型下拉顺序重排，OpenFolderList 与 RunScript 数值互换
        EngineSmokeTests.AssertEq("枚举：OpenFolderList 对调为 4", (int)SimpleActionType.OpenFolderList, 4);
        EngineSmokeTests.AssertEq("枚举：RunScript 对调为 5", (int)SimpleActionType.RunScript, 5);

        var def = new SimpleActionDef
        {
            Type = SimpleActionType.OpenFolderList,
            FolderList = new FolderListDef
            {
                IncludeFiles = false,
                AutoRunIndex = 2,
                Items = new List<FolderListItem>
                {
                    new() { Path = @"C:\one", DisplayName = "一号" },
                    new() { Path = @"D:\two" }
                },
                FileManager = new FileManagerProfile
                {
                    Kind = FileManagerKind.TotalCommander,
                    ExePath = @"C:\totalcmd\TOTALCMD64.EXE",
                    ArgumentTemplate = "/O /T /L={folder}"
                }
            }
        };

        string json = JsonSerializer.Serialize(def);
        var back = JsonSerializer.Deserialize<SimpleActionDef>(json);

        EngineSmokeTests.Assert("序列化：可为空载荷", back?.FolderList is not null);
        EngineSmokeTests.AssertEq("序列化：条目数", back!.FolderList!.Items.Count, 2);
        EngineSmokeTests.AssertEq("序列化：显示名", back.FolderList.Items[0].DisplayName, "一号");
        EngineSmokeTests.AssertEq("序列化：类型枚举", back.Type, SimpleActionType.OpenFolderList);
        EngineSmokeTests.AssertEq("序列化：IncludeFiles", back.FolderList.IncludeFiles, false);
        EngineSmokeTests.AssertEq("序列化：AutoRunIndex", back.FolderList.AutoRunIndex, 2);
        EngineSmokeTests.AssertEq("序列化：文件管理器类型", back.FolderList.FileManager!.Kind, FileManagerKind.TotalCommander);

   // 旧 JSON 没有 FolderList 字段 → null，不抛异常
        var legacy = JsonSerializer.Deserialize<SimpleActionDef>("{\"Type\":0,\"Exe\":\"notepad.exe\"}");
        EngineSmokeTests.Assert("序列化：旧配置缺字段为 null", legacy?.FolderList is null);
        EngineSmokeTests.AssertEq("序列化：旧配置类型不变", legacy!.Type, SimpleActionType.LaunchApp);
    }

   // ---------------- 动作特征 ----------------

    private static void TestTraits()
    {
        var listAction = new SimpleAction { Name = "项目", Simple = new SimpleActionDef { Type = SimpleActionType.OpenFolderList } };
        var appAction = new SimpleAction { Name = "记事本", Simple = new SimpleActionDef { Type = SimpleActionType.LaunchApp } };

        EngineSmokeTests.AssertEq("特征：列表动作可展开", ActionTraits.IsExpandable(listAction), true);
        EngineSmokeTests.AssertEq("特征：普通动作不展开", ActionTraits.IsExpandable(appAction), false);
        EngineSmokeTests.AssertEq("特征：null 不展开", ActionTraits.IsExpandable(null), false);
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
   // 临时目录清理失败不影响测试结论
        }
    }
}
