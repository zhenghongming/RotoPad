using System;
using System.Diagnostics;
using System.IO;
using RotoPad.Core.Models;

namespace RotoPad.Core.Paths;

/// <summary>打开结果（供 Toast / 日志使用）。</summary>
public sealed class FileManagerLaunchResult
{
    public bool Success { get; init; }

    public string? Error { get; init; }

   /// <summary>实际使用的可执行文件（探测/回退后）。</summary>
    public string Executable { get; init; } = string.Empty;

   /// <summary>是否因为配置的可执行文件找不到而回退到资源管理器。</summary>
    public bool FellBack { get; init; }
}

/// <summary>批量打开结果（一键打开所有文件夹）。</summary>
public sealed class FileManagerBulkLaunchResult
{
   /// <summary>至少成功打开一个目标。</summary>
    public bool Success => Opened > 0;

   /// <summary>成功打开的数量。</summary>
    public int Opened { get; init; }

   /// <summary>尝试打开的数量。</summary>
    public int Total { get; init; }

   /// <summary>true 表示所有路径合并成一次进程启动（自定义程序的批量模板生效）。</summary>
    public bool Combined { get; init; }

    public string Executable { get; init; } = string.Empty;

    public bool FellBack { get; init; }

    public string? Error { get; init; }
}

/// <summary>
/// 按配置打开文件夹 / 定位文件。
/// 文件默认用系统关联程序打开（不经过文件管理器）；文件夹与 Shift 定位走文件管理器。
/// </summary>
public static class FileManagerLauncher
{
    public static FileManagerLaunchResult Open(string? rawPath, FileManagerProfile? profile, bool reveal)
    {
        string path = FolderListResolver.ExpandPath(rawPath);
        if (string.IsNullOrWhiteSpace(path))
        {
            return new FileManagerLaunchResult { Success = false, Error = "路径为空" };
        }

        bool isDir = SafeDirectoryExists(path);
        bool isFile = !isDir && SafeFileExists(path);

        if (!isDir && !isFile)
        {
            return new FileManagerLaunchResult { Success = false, Error = "路径不存在：" + path };
        }

   // 文件 + 普通点击：交给系统默认关联程序，不经过文件管理器
        if (isFile && !reveal)
        {
            try
            {
                Process.Start(BuildShellOpenStartInfo(path));
                return new FileManagerLaunchResult { Success = true, Executable = "shell" };
            }
            catch (Exception ex)
            {
                return new FileManagerLaunchResult { Success = false, Error = "打开文件失败：" + ex.Message };
            }
        }

        var cfg = profile ?? new FileManagerProfile();
        string? resolved = ResolveExecutable(cfg, out string? resolveError);
        bool fellBack = string.IsNullOrWhiteSpace(resolved);
        string exe = fellBack ? "explorer.exe" : resolved!;

        string args = FileManagerArgumentBuilder.Build(fellBack ? new FileManagerProfile { Kind = FileManagerKind.Explorer } : cfg, path, reveal);

        try
        {
            StartManager(exe, args);

            return new FileManagerLaunchResult
            {
                Success = true,
                Executable = exe,
                FellBack = fellBack,
                Error = fellBack ? (resolveError ?? "未找到配置的文件管理器，已回退资源管理器") : null
            };
        }
        catch (Exception ex)
        {
            return new FileManagerLaunchResult
            {
                Success = false,
                Executable = exe,
                FellBack = fellBack,
                Error = "启动文件管理器失败：" + ex.Message
            };
        }
    }

   /// <summary>
   /// 批量打开：预留能力——配置了批量模板的自定义文件管理器（如 <c>--tabs {paths}</c>）会**合并成一次启动**，
   /// 形如 <c>FileManager.exe --tabs "C:\" "D:\"</c>；否则回退为逐个调用 <see cref="Open"/>。
   /// 文件与文件夹都支持（是否合适由模板决定），失效路径自动跳过。
   /// </summary>
    public static FileManagerBulkLaunchResult OpenMany(IReadOnlyList<string>? rawPaths, FileManagerProfile? profile)
    {
        var targets = new List<string>();
        if (rawPaths is not null)
        {
            foreach (var raw in rawPaths)
            {
                string p = FolderListResolver.ExpandPath(raw);
                if (string.IsNullOrWhiteSpace(p))
                {
                    continue;
                }

                if (SafeDirectoryExists(p) || SafeFileExists(p))
                {
                    targets.Add(p);
                }
            }
        }

        if (targets.Count == 0)
        {
            return new FileManagerBulkLaunchResult { Total = 0, Error = "没有可打开的路径" };
        }

        var cfg = profile ?? new FileManagerProfile();
        string? resolved = ResolveExecutable(cfg, out string? resolveError);
        bool fellBack = string.IsNullOrWhiteSpace(resolved);
        string exe = fellBack ? "explorer.exe" : resolved!;
        var effective = fellBack ? new FileManagerProfile { Kind = FileManagerKind.Explorer } : cfg;

   // 1) 批量模板：一次进程启动把全部路径交出去（自定义程序专用）
        string? bulkArgs = FileManagerArgumentBuilder.BuildBulk(effective, targets);
        if (bulkArgs is not null)
        {
            try
            {
                StartManager(exe, bulkArgs);
                return new FileManagerBulkLaunchResult
                {
                    Opened = targets.Count,
                    Total = targets.Count,
                    Combined = true,
                    Executable = exe,
                    FellBack = fellBack,
                    Error = fellBack ? (resolveError ?? "未找到配置的文件管理器，已回退资源管理器") : null
                };
            }
            catch
            {
   // 批量启动失败（模板参数不被该程序接受等）→ 继续走逐个，至少能打开一部分
            }
        }

   // 2) 逐个启动（原有行为）
        int ok = 0;
        string? firstError = null;
        foreach (var p in targets)
        {
            var result = Open(p, profile, reveal: false);
            if (result.Success)
            {
                ok++;
            }
            else
            {
                firstError ??= result.Error;
            }
        }

        return new FileManagerBulkLaunchResult
        {
            Opened = ok,
            Total = targets.Count,
            Combined = false,
            Executable = exe,
            FellBack = fellBack,
            Error = firstError
        };
    }

   /// <summary>启动文件管理器进程（便携版依赖自身目录下的配置，工作目录指向 exe 所在目录）。</summary>
    private static void StartManager(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        string? exeDir = SafeGetDirectory(exe);
        if (!string.IsNullOrEmpty(exeDir))
        {
            psi.WorkingDirectory = exeDir;
        }

        Process.Start(psi);
    }

   /// <summary>
   /// 构建「用系统关联程序打开文件」的启动参数。
   /// 工作目录固定为文件所在目录：不少程序（便携工具、脚本宿主）按当前目录查找同目录的
   /// 配置/依赖，若继承 RotoPad 自己的目录会出现「打不开 / 找不到配置」。
   /// 单独抽出来是为了能离线断言（不真的启动进程）。
   /// </summary>
    public static ProcessStartInfo BuildShellOpenStartInfo(string path)
    {
        var psi = new ProcessStartInfo(path) { UseShellExecute = true };

        string? fileDir = SafeGetDirectory(path);
        if (!string.IsNullOrEmpty(fileDir))
        {
            psi.WorkingDirectory = fileDir;
        }

        return psi;
    }

   /// <summary>
   /// 解析可执行文件：显式路径 → PATH → 常见安装目录。
   /// 全部失败返回 null，并在 <paramref name="error"/> 中给出原因。
   /// </summary>
    public static string? ResolveExecutable(FileManagerProfile profile, out string? error)
    {
        error = null;

        switch (profile.Kind)
        {
            case FileManagerKind.SystemDefault:
            case FileManagerKind.Explorer:
                return "explorer.exe";

            case FileManagerKind.Custom:
                if (string.IsNullOrWhiteSpace(profile.ExePath))
                {
                    error = "自定义文件管理器未填写可执行文件路径";
                    return string.Empty;
                }
                return ResolveExplicitOrPath(profile.ExePath, out error);

            case FileManagerKind.TotalCommander:
                return ResolveExplicitOrPath(profile.ExePath, out error)
                    ?? Probe(
                        new[] { "TOTALCMD64.EXE", "TOTALCMD.EXE" },
                        new[] { "totalcmd", "Total Commander", "TOTALCMD" },
                        out error);

            case FileManagerKind.QDir:
                return ResolveExplicitOrPath(profile.ExePath, out error)
                    ?? Probe(
                        new[] { "Q-Dir.exe", "Q-Dir_x64.exe" },
                        new[] { "Q-Dir", "QDir" },
                        out error);

            default:
                return "explorer.exe";
        }
    }

    private static string? ResolveExplicitOrPath(string? configured, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        string p = FolderListResolver.ExpandPath(configured);

        if (File.Exists(p))
        {
            return p;
        }

   // 只写了文件名（如 TOTALCMD64.EXE）时按 PATH 查找
        string? onPath = FindOnPath(p);
        if (onPath is not null)
        {
            return onPath;
        }

        error = "找不到文件管理器：" + p;
        return null;
    }

    private static string? Probe(string[] exeNames, string[] folderNames, out string? error)
    {
        error = null;

        foreach (var name in exeNames)
        {
            string? onPath = FindOnPath(name);
            if (onPath is not null)
            {
                return onPath;
            }
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            foreach (var folder in folderNames)
            {
                foreach (var name in exeNames)
                {
                    try
                    {
                        string candidate = Path.Combine(root, folder, name);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch
                    {
   // 非法字符等，忽略继续探测
                    }
                }
            }
        }

   // 经典安装位置（Total Commander 常见于 C:\totalcmd）
        foreach (var name in exeNames)
        {
            try
            {
                string candidate = Path.Combine(@"C:\totalcmd", name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
   // 忽略
            }
        }

        error = "未找到文件管理器（PATH 与常见安装目录均未命中）";
        return null;
    }

    private static string? FindOnPath(string fileName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

   // 已含目录分隔符的路径不再走 PATH
            if (fileName.IndexOf('\\') >= 0 || fileName.IndexOf('/') >= 0)
            {
                return File.Exists(fileName) ? fileName : null;
            }

            var path = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            foreach (var dir in path.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                try
                {
                    string candidate = Path.Combine(dir.Trim('"'), fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
   // 单个 PATH 项异常不影响其余
                }
            }
        }
        catch
        {
   // 静默：由调用方回退
        }

        return null;
    }

    private static string? SafeGetDirectory(string exe)
    {
        try
        {
            return Path.GetDirectoryName(exe);
        }
        catch
        {
            return null;
        }
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path); }
        catch { return false; }
    }

    private static bool SafeFileExists(string path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && File.Exists(path); }
        catch { return false; }
    }
}
