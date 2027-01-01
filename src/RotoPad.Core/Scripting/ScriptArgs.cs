using System.Diagnostics;
using System.Text;

namespace RotoPad.Core.Scripting;

/// <summary>
/// 脚本引擎启动参数构造（纯逻辑，便于离线测试）。
///
/// 【为什么需要它 / 】
/// 以往 PowerShell 脚本是直接拼进命令行参数的：
///     new ProcessStartInfo("powershell.exe", "-NoProfile -Command " + script)
/// 这条字符串最终作为**原始命令行**交给 CreateProcess。powershell.exe 是原生程序，
/// 它的参数由 CRT 按 Windows 命令行规则（反斜杠转义 + 双引号配对）解析，**未被转义的
/// 双引号会被吃掉**，因此脚本里的
///     Add-Type '[DllImport("user32.dll")]...'
/// 送到 PowerShell 时双引号已消失，变成 [DllImport(user32.dll)]，编译器把 user32
/// 当成标识符 → 报「当前上下文中不存在名称"user32"」。
/// （在 PowerShell 终端里手敲没有二次解析，所以看起来"直接运行是有效的"。）
///
/// 改用 -EncodedCommand + Base64(UTF-16LE)：参数只含 A-Za-z0-9+/= ，
/// 从根本上免疫双引号、空格、换行、中文、% 等一切转义问题。
/// </summary>
public static class ScriptArgs
{
    /// <summary>多行 cmd 批处理的前导代码页命令；与 UTF-8 无 BOM 文件内容配套。</summary>
    public const string CmdUtf8Preamble = "@chcp 65001>nul 2>&1\r\n";

    private static readonly UTF8Encoding CmdUtf8 = new(encoderShouldEmitUTF8Identifier: false);
   /// <summary>
   /// 把 PowerShell 脚本文本编码成 -EncodedCommand 需要的 Base64 字符串（UTF-16LE）。
   /// </summary>
    public static string EncodePowerShell(string? script)
        => Convert.ToBase64String(Encoding.Unicode.GetBytes(script ?? string.Empty));

   /// <summary>
   /// PowerShell 的完整启动参数：-NoProfile -EncodedCommand &lt;base64&gt;。
   /// </summary>
    public static string BuildPowerShellArgs(string? script)
        => "-NoProfile -EncodedCommand " + EncodePowerShell(script);

   /// <summary>
   /// 反向解码（仅供校验 / 测试使用）。
   /// </summary>
    public static string DecodePowerShell(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded)) return string.Empty;
        return Encoding.Unicode.GetString(Convert.FromBase64String(encoded));
    }

   /// <summary>
   /// cmd.exe 的 <c>/c</c> 参数（「引号包住的带空格路径被拆坏」）。
   ///
   /// 【为什么需要它】
   /// <c>new ProcessStartInfo("cmd.exe", "/c " + script)</c> 里 script 是**原始命令行片段**，
   /// 交给 cmd 后要过它自己的引号规则：当 /c 后面整段**以双引号开头**、且不满足
   /// 「恰好两个引号 + 引号之间是空白分隔的可执行文件路径」时，cmd 会**剥掉整段的第一个引号
   /// 和最后一个引号**（文档里的 "old behavior"）。于是
   ///     "D:\Program Files\Everything\everything.exe" -s "季度报告"
   /// 被改成
   ///     D:\Program Files\Everything\everything.exe" -s "季度报告
   /// 路径里的空格把它切成 `D:\Program`，cmd 报「'D:\Program' 不是内部或外部命令」——
   /// 脚本一行都没执行，用户看到的就是「动作完全没反应」。
   ///
   /// 【修法】
   /// 脚本以引号开头时，整段再包一层引号：cmd 剥掉外层那对之后**正好还原**成原脚本。
   /// 这条对 `"…\a.exe" & echo done` 之类含特殊字符的脚本同样成立（外层剥掉后仍是原样）。
   /// </summary>
    public static string BuildCmdArgs(string? script)
    {
        string s = script ?? string.Empty;
        return s.TrimStart().StartsWith('"')
            ? "/c \"" + s + "\""
            : "/c " + s;
    }

   /// <summary>脚本是否含多行内容（首行之后还有非空行）。</summary>
    public static bool HasMultipleCmdLines(string? script)
    {
        foreach (string line in SplitLines(script).Skip(1))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                return true;
            }
        }

        return false;
    }

   /// <summary>
   /// 创建 cmd 引擎的启动信息。
   /// <para>
   /// 【为什么多行必须落到临时 .bat】
   /// cmd.exe 的 <c>/c</c> 只把命令串的**第一行**当命令执行，后面所有行直接被丢弃（退出码仍为 0，
   /// 无任何报错）。此前把整个多行脚本拼在 <c>/c</c> 后面，用户填
   /// <c>@echo off\nset ...\nstart ...</c> 时只执行了第一行 <c>@echo off</c>，
   /// 表现为「动作点了完全没反应」，且退出码 0、捕获输出也是空。
   /// 修法：单行仍走 /c 参数（行为不变）；多行写入临时 .bat 文件后
   /// <c>cmd.exe /c ""临时.bat""</c> 执行，批处理文件的逐行语义（%VAR% 逐行展开、多行、goto 等）
   /// 完整保留。中文/Emoji 采用 UTF-8 无 BOM，并在批处理首行 <c>chcp 65001</c>，避免 CP936 等 OEM 代码页
   /// 有损替换成 <c>?</c>；需要读取输出的调用方须在重定向前调用 <see cref="ConfigureCmdUtf8Output"/>。
    /// 调用方在进程结束后必须调用 <see cref="DeleteTempFile"/> 清理
    /// <paramref name="tempFilePath"/>。
   /// </para>
   /// </summary>
    public static ProcessStartInfo BuildCmdStartInfo(string? script, out string? tempFilePath)
    {
        tempFilePath = null;
        string text = script ?? string.Empty;
        if (!HasMultipleCmdLines(text))
        {
            return new ProcessStartInfo("cmd.exe", BuildCmdArgs(text));
        }

        string path = Path.Combine(Path.GetTempPath(), "rotopad-cmd-" + Guid.NewGuid().ToString("N") + ".bat");
        // UTF-8 无 BOM + 首行 chcp 65001：cmd 逐行读取批处理，首行执行后后续行按 UTF-8 解码。
        // 之前按系统 OEM 代码页写盘，图标/Emoji/中文在非对应代码页下会静默变成 '?'。
        string content = CmdUtf8Preamble + text;
        // cmd.exe 在 UTF-8 代码页下解析「末尾没有换行」的批处理时，会静默丢掉最后一行
        // （退出码仍为 0、stdout/stderr 全空），末行含多字节字符（如 "echo 你" / "echo 你好 ✅"）时必现，
        // 而 "echo 你好" / "echo 😀" 等又可能碰巧正常，非常隐蔽。统一补一个 CRLF 保证末行被执行。
        if (content.Length > 0 && content[^1] != '\n' && content[^1] != '\r')
        {
            content += "\r\n";
        }

        File.WriteAllText(path, content, CmdUtf8);
        tempFilePath = path;
   // 双层引号：cmd 剥掉外层引号后正好还原成带引号的脚本路径（路径含空格也安全）。
        return new ProcessStartInfo("cmd.exe", "/c \"\"" + path + "\"\"");
    }

    /// <summary>
    /// 多行 cmd 的批处理切到 UTF-8 代码页后，必须同时把重定向输出的解码器设为 UTF-8。
    /// 调用前会设置两个重定向开关（未重定向时设置 StandardOutputEncoding 会抛异常）。
    /// </summary>
    public static void ConfigureCmdUtf8Output(ProcessStartInfo psi)
    {
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = CmdUtf8;
        psi.StandardErrorEncoding = CmdUtf8;
    }

   /// <summary>删除 <see cref="BuildCmdStartInfo"/> 生成的临时批处理文件（不存在或删除失败时静默忽略）。</summary>
    public static void DeleteTempFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 进程尚未完全释放文件或已被清理：下次系统清理临时目录时兜底。
        }
    }

    private static IEnumerable<string> SplitLines(string? script)
        => (script ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

   /// <summary>未找到 Python 解释器时的友好提示（替代裸 Win32Exception「系统找不到指定的文件」）。</summary>
    public const string PythonNotFoundMessage =
        "未找到 Python 3 解释器（python.exe）。请安装 Python 3（勾选 Add python.exe to PATH），" +
        "或在「设置 → 应用 → 高级应用设置 → 应用执行别名」中启用 Python 的 python.exe 别名后重试。";

    private const string PythonProbeScript =
        "import sys; raise SystemExit(0 if sys.version_info.major == 3 else 1)";

    private static readonly TimeSpan ProbedPythonCacheLifetime = TimeSpan.FromMinutes(5);
    private static readonly object PythonProbeCacheGate = new();
    private static string? _cachedProbedPythonPath;
    private static DateTimeOffset _cachedProbedPythonExpiryUtc;

    internal sealed record PythonCandidate(string FileName, string[] PrefixArgs, bool NeedsProbe);

   /// <summary>
   /// python 的启动信息（纯路径解析，不启动进程探测）：内联脚本经 <c>-c</c> 交给解释器；
   /// 脚本框里填的是一个存在的 .py 文件路径时按文件运行（保留「填路径」的用法）。
   /// <paramref name="workingDirectory"/> 是子进程的工作目录，相对路径按它解析。
   /// 生产执行请使用 <see cref="BuildPythonStartInfoAsync"/>，它会验证 WindowsApps 别名确实可运行并统一抛出友好缺失错误。
   /// </summary>
    public static ProcessStartInfo BuildPythonStartInfo(string? script, string? workingDirectory = null)
    {
        var (fileName, prefixArgs) = ResolvePythonInterpreter();
        return CreatePythonStartInfo(fileName, prefixArgs, script, workingDirectory);
    }

   /// <summary>
   /// 构建可直接执行的 Python 启动信息：统一在 Core 完成解释器选择与 Store 别名可用性验证；
   /// 若所有候选都不可用（含商店跳转占位/已关闭别名），直接抛 <see cref="InvalidOperationException"/>（消息为
   /// <see cref="PythonNotFoundMessage"/>），调用方无需再按裸 <c>python.exe</c> 文件名各自判断。
   /// </summary>
    public static async Task<ProcessStartInfo> BuildPythonStartInfoAsync(
        string? script, string? workingDirectory = null, CancellationToken ct = default)
    {
        var (fileName, prefixArgs) = await ResolveWorkingPythonInterpreterAsync(ct: ct).ConfigureAwait(false);
        return CreatePythonStartInfo(fileName, prefixArgs, script, workingDirectory);
    }

    private static ProcessStartInfo CreatePythonStartInfo(
        string fileName, IEnumerable<string> prefixArgs, string? script, string? workingDirectory)
    {
        var psi = new ProcessStartInfo(fileName);
        foreach (string arg in prefixArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        string text = (script ?? string.Empty).Trim();
        if (text.EndsWith(".py", StringComparison.OrdinalIgnoreCase) && text.IndexOfAny(new[] { '\r', '\n' }) < 0)
        {
            string candidate = !string.IsNullOrEmpty(workingDirectory) && !Path.IsPathRooted(text)
                ? Path.Combine(workingDirectory, text)
                : text;
            if (File.Exists(candidate))
            {
                psi.ArgumentList.Add(text);
                return psi;
            }
        }

        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(script ?? string.Empty);
        return psi;
    }

    /// <summary>
    /// 按顺序返回 Python 3 候选解释器（纯文件查找，不启动进程）：
    /// <list type="number">
    /// <item>PATH 中非 WindowsApps 的真实 <c>python.exe</c> / <c>python3.exe</c>（尊重虚拟环境/自定义安装优先）；</item>
    /// <item>Python 官方启动器 <c>py.exe</c>（PATH 或 %WINDIR%\py.exe），参数前缀 <c>-3</c>（运行时探测是否有 Python 3）；</item>
    /// <item>经典安装目录 <c>%LOCALAPPDATA%\Programs\Python\Python3*\python.exe</c> 与 <c>%ProgramFiles%\Python3*\python.exe</c>（按版本号倒序）；</item>
    /// <item>WindowsApps 应用执行别名（含 PATH 与 %LOCALAPPDATA% 兜底；可能是 App Installer 商店跳转占位或已关闭别名，需实跑探测）。</item>
    /// </list>
    /// 注：解释器路径参数化仅用于测试；传 null 时读取当前进程环境变量。
    /// </summary>
    public static (string FileName, string[] PrefixArgs) ResolvePythonInterpreter(
        string? pathValue = null, string? localAppData = null, string? programFiles = null, string? windowsDir = null)
    {
        var candidates = EnumeratePythonCandidates(pathValue, localAppData, programFiles, windowsDir);
        return candidates.Count > 0
            ? (candidates[0].FileName, candidates[0].PrefixArgs)
            : ("python.exe", Array.Empty<string>());
    }

    internal static List<PythonCandidate> EnumeratePythonCandidates(
        string? pathValue = null, string? localAppData = null, string? programFiles = null, string? windowsDir = null)
    {
        pathValue ??= Environment.GetEnvironmentVariable("PATH");
        localAppData ??= Environment.GetEnvironmentVariable("LOCALAPPDATA");
        programFiles ??= Environment.GetEnvironmentVariable("ProgramFiles");
        windowsDir ??= Environment.GetEnvironmentVariable("WINDIR");

        var dirs = new List<string>();
        foreach (string raw in (pathValue ?? string.Empty).Split(Path.PathSeparator))
        {
            string d = raw.Trim().Trim('"');
            if (d.Length > 0)
            {
                dirs.Add(d);
            }
        }

        var result = new List<PythonCandidate>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddCandidate(string file, string[] prefixArgs, bool needsProbe)
        {
            if (File.Exists(file) && seenPaths.Add(file))
            {
                result.Add(new PythonCandidate(file, prefixArgs, needsProbe));
            }
        }

        // 1) PATH 中 WindowsApps 以外的真实 python.exe / python3.exe。
        foreach (string d in dirs)
        {
            if (IsWindowsAppsDir(d)) continue;
            foreach (string name in new[] { "python.exe", "python3.exe" })
            {
                AddCandidate(Path.Combine(d, name), Array.Empty<string>(), needsProbe: false);
            }
        }

        // 2) py 启动器（PATH 优先，其次 %WINDIR%\py.exe）：py -3 也可能只剩残留启动器而没有 Python 3，需实跑验证。
        foreach (string d in dirs)
        {
            AddCandidate(Path.Combine(d, "py.exe"), new[] { "-3" }, needsProbe: true);
        }
        if (!string.IsNullOrEmpty(windowsDir))
        {
            AddCandidate(Path.Combine(windowsDir, "py.exe"), new[] { "-3" }, needsProbe: true);
        }

        // 3) 经典安装目录：必须排在 WindowsApps 别名之前——Windows 自带的 App Installer 重定向别名
        //    在未安装商店 Python 或别名被关闭时也可能存在，不能让它遮蔽本机真实 Python。
        //    跨 local / ProgramFiles 两个根目录统一按版本号倒序。
        var installRoots = new List<string>();
        if (!string.IsNullOrEmpty(localAppData))
        {
            installRoots.Add(Path.Combine(localAppData, "Programs", "Python"));
        }
        if (!string.IsNullOrEmpty(programFiles))
        {
            installRoots.Add(programFiles);
        }

        var classicExes = new List<(int Version, string Exe)>();
        foreach (string root in installRoots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (string sub in Directory.EnumerateDirectories(root, "Python3*"))
            {
                string name = Path.GetFileName(sub);
                if (int.TryParse(name.AsSpan("Python3".Length), out int ver))
                {
                    string exe = Path.Combine(sub, "python.exe");
                    if (File.Exists(exe))
                    {
                        classicExes.Add((ver, exe));
                    }
                }
            }
        }
        foreach (var (_, exe) in classicExes.OrderByDescending(x => x.Version))
        {
            AddCandidate(exe, Array.Empty<string>(), needsProbe: false);
        }

        // 4) WindowsApps 应用执行别名（放最后；运行时逐个短超时探测，跳过商店跳转占位和已关闭别名）。
        foreach (string d in dirs)
        {
            if (!IsWindowsAppsDir(d)) continue;
            foreach (string name in new[] { "python.exe", "python3.exe" })
            {
                AddCandidate(Path.Combine(d, name), Array.Empty<string>(), needsProbe: true);
            }
        }
        if (!string.IsNullOrEmpty(localAppData))
        {
            string aliasDir = Path.Combine(localAppData, "Microsoft", "WindowsApps");
            foreach (string name in new[] { "python.exe", "python3.exe" })
            {
                AddCandidate(Path.Combine(aliasDir, name), Array.Empty<string>(), needsProbe: true);
            }
        }

        return result;
    }

    /// <summary>
    /// 解析实际可用的 Python 3 解释器：PATH 中非 WindowsApps 的真实可执行文件 / 经典安装目录直接采用；
    /// py 启动器（验证 -3 可用性）与 WindowsApps 别名做短超时 Python 3 实跑探测（结果短时缓存，避免每次脚本都多启动一次解释器）。
    /// 全部不可用时统一抛 <see cref="PythonNotFoundMessage"/>。
    /// </summary>
    internal static async Task<(string FileName, string[] PrefixArgs)> ResolveWorkingPythonInterpreterAsync(
        string? pathValue = null, string? localAppData = null, string? programFiles = null, string? windowsDir = null,
        Func<ProcessStartInfo, CancellationToken, Task<bool>>? probeAsync = null,
        bool useCache = true, CancellationToken ct = default)
    {
        bool defaultEnvironment = pathValue is null && localAppData is null && programFiles is null && windowsDir is null;
        var candidates = EnumeratePythonCandidates(pathValue, localAppData, programFiles, windowsDir);
        probeAsync ??= ProbePythonAsync;

        // 优先复用上次探测成功的候选，避免每次都重新探测排在前面的坏别名。
        if (useCache && defaultEnvironment)
        {
            string? cachedPath;
            DateTimeOffset expiry;
            lock (PythonProbeCacheGate)
            {
                cachedPath = _cachedProbedPythonPath;
                expiry = _cachedProbedPythonExpiryUtc;
            }
            if (cachedPath is not null && DateTimeOffset.UtcNow < expiry)
            {
                var cachedCandidate = candidates.FirstOrDefault(c =>
                    c.NeedsProbe && string.Equals(c.FileName, cachedPath, StringComparison.OrdinalIgnoreCase));
                if (cachedCandidate is not null)
                {
                    return (cachedCandidate.FileName, cachedCandidate.PrefixArgs);
                }
            }
        }

        foreach (PythonCandidate candidate in candidates)
        {
            if (!candidate.NeedsProbe)
            {
                return (candidate.FileName, candidate.PrefixArgs);
            }

            var probePsi = new ProcessStartInfo(candidate.FileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string arg in candidate.PrefixArgs) probePsi.ArgumentList.Add(arg);
            probePsi.ArgumentList.Add("-c");
            probePsi.ArgumentList.Add(PythonProbeScript);

            bool usable;
            try
            {
                usable = await probeAsync(probePsi, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                usable = false;
            }

            if (!usable) continue;

            if (useCache && defaultEnvironment)
            {
                lock (PythonProbeCacheGate)
                {
                    _cachedProbedPythonPath = candidate.FileName;
                    _cachedProbedPythonExpiryUtc = DateTimeOffset.UtcNow + ProbedPythonCacheLifetime;
                }
            }
            return (candidate.FileName, candidate.PrefixArgs);
        }

        throw new InvalidOperationException(PythonNotFoundMessage);
    }

    private static async Task<bool> ProbePythonAsync(ProcessStartInfo psi, CancellationToken ct)
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;

        Process? p = null;
        try
        {
            p = Process.Start(psi);
            if (p is null) return false;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            Task<string> outTask = p.StandardOutput.ReadToEndAsync();
            Task<string> errTask = p.StandardError.ReadToEndAsync();

            await p.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            return p.ExitCode == 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryKillProbe(p);
            throw;
        }
        catch
        {
            // 超时、商店跳转占位（通常退出码 9009）或已关闭别名无法启动：跳过该候选。
            TryKillProbe(p);
            return false;
        }
        finally
        {
            p?.Dispose();
        }
    }

    private static void TryKillProbe(Process? p)
    {
        if (p is null) return;
        try
        {
            if (!p.HasExited) p.Kill(entireProcessTree: true);
        }
        catch
        {
            // 进程已退出或无权限时忽略
        }
    }

    private static bool IsWindowsAppsDir(string dir)
    {
        string norm = dir.Replace('/', '\\').TrimEnd('\\');
        return norm.EndsWith("microsoft\\windowsapps", StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>
   /// 把「运行参数」（自动运行 / 事件触发里填的参数）接到启动程序已有的命令行参数之后。
   /// 两边都是原始命令行片段：原参数为空就直接用运行参数，否则以空格相接；运行参数为空时原样返回。
   /// </summary>
    public static string? AppendArgs(string? args, string? extra)
    {
        if (string.IsNullOrWhiteSpace(extra))
        {
            return args;
        }

        return string.IsNullOrWhiteSpace(args)
            ? extra.Trim()
            : args.TrimEnd() + " " + extra.Trim();
    }
}
