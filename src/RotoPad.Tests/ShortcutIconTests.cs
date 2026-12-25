using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using RotoPad.App.Infrastructure;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>
/// 快捷方式（.lnk）图标提取与图标库归属测试：
/// 优先使用实际目标/自定义 IconLocation 的图标（不带快捷方式小箭头），
/// 同名但不同来源的图标绝不覆盖已存在的共享文件。
/// </summary>
internal static class ShortcutIconTests
{
    public static void Run()
    {
        Console.WriteLine("ShortcutIcon:");

        string target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        if (!File.Exists(target))
            target = Path.Combine(Environment.SystemDirectory, "shell32.dll");
        EngineSmokeTests.Assert("快捷方式图标测试：系统可执行文件存在", File.Exists(target));
        if (!File.Exists(target)) return;

        string token = Guid.NewGuid().ToString("N")[..8];
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-lnk-" + token);
        Directory.CreateDirectory(dir);
        var created = new List<string>();

        void Track(string? relOrAbs)
        {
            if (string.IsNullOrEmpty(relOrAbs)) return;
            string abs = Path.IsPathRooted(relOrAbs)
                ? relOrAbs
                : Path.Combine(AppDataLocations.BaseDir, relOrAbs);
            created.Add(abs);
            created.Add(abs + ".meta.json");
        }

        try
        {
            string lnk = Path.Combine(dir, "测试快捷方式_" + token + ".lnk");
            if (!TryCreateShortcut(lnk, target))
            {
                EngineSmokeTests.Assert("快捷方式测试：可创建 .lnk 测试文件", false, "WScript.Shell COM 不可用");
                return;
            }

            // 1) 解析目标
            string resolved = ShortcutResolver.Resolve(lnk);
            EngineSmokeTests.Assert("快捷方式解析目标",
                string.Equals(resolved, target, StringComparison.OrdinalIgnoreCase));

            // 2) IconLoader.Load(.lnk) 与目标文件图标一致（无快捷方式箭头遮罩）
            var targetBmp = IconLoader.Load(target) as BitmapSource;
            var lnkBmp = IconLoader.Load(lnk) as BitmapSource;
            EngineSmokeTests.Assert("目标文件图标可加载", targetBmp is not null);
            EngineSmokeTests.Assert("快捷方式图标可加载", lnkBmp is not null);
            if (targetBmp is not null && lnkBmp is not null)
            {
                EngineSmokeTests.AssertEq("快捷方式图标像素与目标一致",
                    PngHash(lnkBmp), PngHash(targetBmp));
            }

            // 3) 首次拖入：没有同名文件时保留可读名称。
            string baseName = Path.GetFileNameWithoutExtension(lnk);
            string friendly = Path.Combine(AppDataLocations.IconsDir, baseName + ".png");
            if (File.Exists(friendly)) File.Delete(friendly);
            string? rel1 = IconStore.ImportFromFile(lnk);
            Track(rel1);
            string abs1 = rel1 is null ? string.Empty : Path.Combine(AppDataLocations.BaseDir, rel1);
            EngineSmokeTests.Assert("快捷方式图标导入成功", rel1 is not null && File.Exists(abs1));
            EngineSmokeTests.Assert("首次导入沿用快捷方式可读名称",
                string.Equals(Path.GetFileName(abs1), baseName + ".png", StringComparison.OrdinalIgnoreCase));
            EngineSmokeTests.Assert("首次导入登记快捷方式来源",
                File.Exists(abs1 + ".meta.json"));
            if (File.Exists(abs1) && targetBmp is not null)
            {
                EngineSmokeTests.AssertEq("首次导入图标像素与目标一致",
                    PngHash(LoadBitmap(abs1)), PngHash(targetBmp));
            }

            // 4) 同一快捷方式重拖：只刷新自己登记的文件。
            File.WriteAllBytes(abs1, new byte[] { 1, 2, 3, 4 });
            string? relAgain = IconStore.ImportFromFile(lnk);
            Track(relAgain);
            EngineSmokeTests.Assert("同一快捷方式重拖仍使用自己的图标路径",
                relAgain is not null && string.Equals(relAgain, rel1, StringComparison.OrdinalIgnoreCase));
            EngineSmokeTests.Assert("同一快捷方式重拖刷新了旧图标",
                relAgain is not null && targetBmp is not null
                && File.Exists(abs1) && PngHash(LoadBitmap(abs1)) == PngHash(targetBmp));

            // 5) 已存在但未登记的普通同名文件：不能被快捷方式覆盖。
            string conflictBase = "测试未登记_" + token;
            string conflictLnk = Path.Combine(dir, conflictBase + ".lnk");
            EngineSmokeTests.Assert("创建同名冲突快捷方式", TryCreateShortcut(conflictLnk, target));
            string conflictFriendly = Path.Combine(AppDataLocations.IconsDir, conflictBase + ".png");
            Directory.CreateDirectory(AppDataLocations.IconsDir);
            byte[] placeholder = { 1, 2, 3, 4 };
            File.WriteAllBytes(conflictFriendly, placeholder);
            Track(conflictFriendly);

            string? conflictRel = IconStore.ImportFromFile(conflictLnk);
            Track(conflictRel);
            string conflictAbs = conflictRel is null ? string.Empty : Path.Combine(AppDataLocations.BaseDir, conflictRel);
            EngineSmokeTests.Assert("同名未登记文件存在时改用带短哈希的新文件",
                conflictRel is not null
                && !string.Equals(Path.GetFileName(conflictAbs), conflictBase + ".png", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(conflictAbs).StartsWith(conflictBase + "-", StringComparison.OrdinalIgnoreCase));
            EngineSmokeTests.Assert("未登记的旧同名文件内容未被覆盖",
                File.ReadAllBytes(conflictFriendly).SequenceEqual(placeholder));
            EngineSmokeTests.Assert("冲突命名的快捷方式图标可加载",
                conflictRel is not null && File.Exists(conflictAbs)
                && LoadBitmap(conflictAbs) is not null);

            // 6) 两个不同来源的同名快捷方式：得到两个独立文件，互不覆盖。
            string sameBase = "同名快捷方式_" + token;
            string dirA = Path.Combine(dir, "a"), dirB = Path.Combine(dir, "b");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            string lnkA = Path.Combine(dirA, sameBase + ".lnk");
            string lnkB = Path.Combine(dirB, sameBase + ".lnk");
            EngineSmokeTests.Assert("创建两个同名快捷方式",
                TryCreateShortcut(lnkA, target) && TryCreateShortcut(lnkB, target));
            string? relA = IconStore.ImportFromFile(lnkA);
            string? relB = IconStore.ImportFromFile(lnkB);
            Track(relA);
            Track(relB);
            EngineSmokeTests.Assert("两个同名快捷方式保存到不同图标文件",
                relA is not null && relB is not null
                && !string.Equals(relA, relB, StringComparison.OrdinalIgnoreCase));
            EngineSmokeTests.Assert("同名快捷方式第二个文件带可识别前缀和短哈希",
                relB is not null
                && Path.GetFileName(relB).StartsWith(sameBase + "-", StringComparison.OrdinalIgnoreCase));

            // 7) 自定义 IconLocation（含索引）必须优先于目标文件图标。
            string shell32 = Path.Combine(Environment.SystemDirectory, "shell32.dll");
            string customLnk = Path.Combine(dir, "自定义图标_" + token + ".lnk");
            EngineSmokeTests.Assert("创建带自定义 IconLocation 的快捷方式",
                File.Exists(shell32) && TryCreateShortcut(customLnk, target, shell32 + ",3"));
            var customExpected = IconLoader.LoadIconLocation(shell32, 3) as BitmapSource;
            var customActual = IconLoader.Load(customLnk) as BitmapSource;
            EngineSmokeTests.Assert("自定义 IconLocation 可提取", customExpected is not null);
            EngineSmokeTests.Assert("快捷方式优先使用自定义 IconLocation",
                customExpected is not null && customActual is not null
                && PngHash(customActual) == PngHash(customExpected));
            if (customActual is not null && targetBmp is not null)
            {
                EngineSmokeTests.Assert("自定义图标与目标默认图标不同（避免误命中回退路径）",
                    PngHash(customActual) != PngHash(targetBmp));
            }

            string? customRel = IconStore.ImportFromFile(customLnk);
            Track(customRel);
            string customAbs = customRel is null ? string.Empty : Path.Combine(AppDataLocations.BaseDir, customRel);
            EngineSmokeTests.Assert("自定义图标导入为 PNG",
                customRel is not null && File.Exists(customAbs)
                && customAbs.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            if (customExpected is not null && File.Exists(customAbs))
            {
                EngineSmokeTests.AssertEq("自定义图标导入像素与 IconLocation 一致",
                    PngHash(LoadBitmap(customAbs)), PngHash(customExpected));
            }

            // 8) 指向文件夹的快捷方式按文件夹图标加载，不再回退为带箭头的 .lnk Shell 图标。
            string targetDir = Path.Combine(dir, "目标文件夹_" + token);
            Directory.CreateDirectory(targetDir);
            string folderLnk = Path.Combine(dir, "文件夹快捷方式_" + token + ".lnk");
            EngineSmokeTests.Assert("创建文件夹快捷方式", TryCreateShortcut(folderLnk, targetDir));
            var folderTargetBmp = IconLoader.Load(targetDir) as BitmapSource;
            var folderLnkBmp = IconLoader.Load(folderLnk) as BitmapSource;
            EngineSmokeTests.Assert("文件夹快捷方式按目标文件夹图标加载",
                folderTargetBmp is not null && folderLnkBmp is not null
                && PngHash(folderLnkBmp) == PngHash(folderTargetBmp));

            // 9) shell: 命名空间目标没有 TargetPath/IconLocation：从 Shell Link PIDL 取图标。
            string shellLnk = Path.Combine(dir, "Shell命名空间_" + token + ".lnk");
            EngineSmokeTests.Assert("创建 shell 命名空间快捷方式",
                TryCreateShortcut(shellLnk, "shell:MyComputerFolder"));
            EngineSmokeTests.Assert("shell 命名空间快捷方式无文件 TargetPath/IconLocation",
                ShortcutResolver.ResolveIconSource(shellLnk) is null);
            var shellPidlIcon = ShortcutShellIcon.Load(shellLnk) as BitmapSource;
            var shellLoadedIcon = IconLoader.Load(shellLnk) as BitmapSource;
            EngineSmokeTests.Assert("Shell Link PIDL 图标可加载", shellPidlIcon is not null);
            EngineSmokeTests.Assert("没有 TargetPath 的快捷方式走 PIDL 图标回退",
                shellPidlIcon is not null && shellLoadedIcon is not null
                && PngHash(shellPidlIcon) == PngHash(shellLoadedIcon));

            // 10) 删除图标库文件时一并清理来源登记，避免留下陈旧归属导致后续误覆盖。
            if (customRel is not null)
            {
                IconStore.DeleteLibraryFile(customAbs);
                EngineSmokeTests.Assert("删除图标时同时清理来源登记",
                    !File.Exists(customAbs) && !File.Exists(customAbs + ".meta.json"));
            }
        }
        finally
        {
            foreach (string p in created.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { /* 忽略 */ }
            }
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* 忽略 */ }
        }
    }

    /// <summary>用 Shell 的 shortcut COM 创建 .lnk（与 ShortcutResolver 同一 CLSID）。</summary>
    private static bool TryCreateShortcut(string lnkPath, string targetPath, string? iconLocation = null)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromCLSID(new Guid("72C24DD5-D70A-438B-8A42-98424B88AFB8"));
            if (shellType is null) return false;

            shell = Activator.CreateInstance(shellType);
            if (shell is null) return false;
            dynamic sh = shell;
            shortcut = (object)sh.CreateShortcut(lnkPath);
            dynamic sc = shortcut;
            sc.TargetPath = targetPath;
            if (iconLocation is not null) sc.IconLocation = iconLocation;
            sc.Save();
            return File.Exists(lnkPath);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (shortcut is not null) { try { Marshal.ReleaseComObject(shortcut); } catch { } }
            if (shell is not null) { try { Marshal.ReleaseComObject(shell); } catch { } }
        }
    }

    private static BitmapSource LoadBitmap(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.UriSource = new Uri(path, UriKind.Absolute);
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }

    private static string PngHash(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return Convert.ToHexString(SHA256.HashData(ms.ToArray()));
    }
}
