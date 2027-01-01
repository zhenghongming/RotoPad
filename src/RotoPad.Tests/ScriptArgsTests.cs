using System;
using System.Diagnostics;
using System.IO;
using RotoPad.Core.Scripting;

namespace RotoPad.Tests;

/// <summary>
/// PowerShell 脚本启动参数（-EncodedCommand）修复的离线验证。
///
/// 背景：旧写法 `new ProcessStartInfo("powershell.exe", "-NoProfile -Command " + script)`
/// 把字符串当**原始命令行**交给 CreateProcess，powershell.exe 的 CRT 参数解析会吃掉
/// 未转义的双引号，脚本里的 DllImport("user32.dll") 变成 DllImport(user32.dll)，
/// 编译器报「当前上下文中不存在名称"user32"」。这里同时验证：
///   1) 纯逻辑：编码/解码往返、参数串只含 Base64 安全字符；
///   2) 端到端正向：用新参数串真的能把带双引号的 Add-Type 脚本跑通；
///   3) 端到端反向：用旧参数串同样脚本必定失败（证明根因，防回退）。
/// </summary>
internal static class ScriptArgsTests
{
    public static void Run()
    {
        Console.WriteLine("脚本引擎参数（ScriptArgs）:");

   // ---------- 1) 纯逻辑：编码 / 解码 ----------
        const string quoteScript = "(Add-Type '[DllImport(\"user32.dll\")]public static extern int SendMessage(int hWnd, int hMsg, int wParam, int lParam);' -Name a -Pas)::SendMessage(-1,0x0112,0xF170,2)";

        EngineSmokeTests.AssertEq("PowerShell 编码往返一致",
            ScriptArgs.DecodePowerShell(ScriptArgs.EncodePowerShell(quoteScript)), quoteScript);

        string args = ScriptArgs.BuildPowerShellArgs(quoteScript);
        EngineSmokeTests.Assert("参数串以 -NoProfile -EncodedCommand 开头",
            args.StartsWith("-NoProfile -EncodedCommand ", StringComparison.Ordinal), args);
        EngineSmokeTests.Assert("参数串不含双引号（不会被 CRT 吃掉）", args.IndexOf('"') < 0);
        EngineSmokeTests.Assert("参数串不含单引号", args.IndexOf('\'') < 0);

        string payload = args.Substring("-NoProfile -EncodedCommand ".Length);
        bool base64Safe = payload.Length > 0;
        foreach (char c in payload)
        {
            if (!(char.IsLetterOrDigit(c) || c == '+' || c == '/' || c == '=')) { base64Safe = false; break; }
        }
        EngineSmokeTests.Assert("载荷仅由 Base64 安全字符组成", base64Safe, payload);

   // 空 / null 不抛异常
        EngineSmokeTests.AssertEq("null 脚本编码为空串", ScriptArgs.EncodePowerShell(null), string.Empty);
        EngineSmokeTests.AssertEq("空脚本编码为空串", ScriptArgs.EncodePowerShell(string.Empty), string.Empty);

   // 多行 + 中文 + 百分号等特殊字符同样能原样还原（-Command 拼接时最易出错的情况）
        const string tricky = "Write-Output \"中文 100% '单引号' `反引号`\"\r\n$a = 1\r\nWrite-Output $a";
        EngineSmokeTests.AssertEq("多行/中文/特殊字符往返一致",
            ScriptArgs.DecodePowerShell(ScriptArgs.EncodePowerShell(tricky)), tricky);

   // ---------- 2) 端到端：真实启动 powershell.exe ----------
   // 用 DllImport("user32.dll") 触发与用户报错完全相同的编译场景（只编译不调用，
   // 不产生任何副作用；用户脚本是关显示器，测试里绝不执行）。
        const string probe =
            "$t = Add-Type -MemberDefinition '[DllImport(\"user32.dll\")] public static extern int GetSystemMetrics(int i);' " +
            "-Name RotoPadScriptArgsProbe -Namespace RotoPadScriptArgsProbeNs -PassThru; " +
            "Write-Output ('ROTOPADARGS_OK:' + $t.FullName)";

        var newRun = RunPowerShell(ScriptArgs.BuildPowerShellArgs(probe));
        if (!newRun.Started)
        {
            EngineSmokeTests.Assert("端到端：powershell.exe 可用", false, newRun.Error);
            return;
        }

        EngineSmokeTests.AssertEq("端到端：新参数串退出码为 0（带双引号脚本编译通过）", newRun.ExitCode, 0);
        EngineSmokeTests.Assert("端到端：新参数串输出含成功标记",
            newRun.StdOut.Contains("ROTOPADARGS_OK:"), newRun.StdOut.Trim());
        EngineSmokeTests.Assert("端到端：DllImport 类型名正确解析",
            newRun.StdOut.Contains("RotoPadScriptArgsProbeNs"), newRun.StdOut.Trim());

   // ---------- 3) 根因证明：旧写法必然失败 ----------
        var oldRun = RunPowerShell("-NoProfile -Command " + probe);
        if (oldRun.Started)
        {
            bool failed = oldRun.ExitCode != 0 || oldRun.StdErr.Contains("user32") || oldRun.StdErr.Contains("Add-Type");
            EngineSmokeTests.Assert("根因证明：旧写法丢失双引号导致脚本失败", failed, oldRun.StdErr.Trim());
        }

        RunCmdCases();
        RunPythonCases();
    }

   /// <summary>
   /// python 引擎的启动参数。
   /// 旧写法 <c>new ProcessStartInfo("python.exe", script)</c> 把整段脚本当成一个参数，
   /// python 把它当作脚本文件路径去打开（can't open file）——内联脚本从来跑不起来。
   /// 修法：内联脚本经 ArgumentList 以 -c 传入；填的是存在的 .py 路径时按文件运行。
   /// 解释器由 <see cref="ScriptArgs.ResolvePythonInterpreter"/> 定位（py 启动器会带 -3 前缀）。
   /// （本机不一定装了 python，这里只验证纯逻辑，不启动解释器。）
   /// </summary>
    private static void RunPythonCases()
    {
        static int PrefixCount(ProcessStartInfo psi) => psi.ArgumentList.Count > 0 && psi.ArgumentList[0] == "-3" ? 1 : 0;

        const string inline = "import sys\nprint(\"你好 'x' 100%\", sys.argv[1:])\n";
        var psi = ScriptArgs.BuildPythonStartInfo(inline);
        int pre = PrefixCount(psi);
        EngineSmokeTests.AssertEq("python：内联脚本以 -c 交给解释器", psi.ArgumentList.Count > pre ? psi.ArgumentList[pre] : null, "-c");
        EngineSmokeTests.AssertEq("python：脚本原样作为独立参数", psi.ArgumentList.Count > pre + 1 ? psi.ArgumentList[pre + 1] : null, inline);
        EngineSmokeTests.Assert("python：进程名为 python 完整路径（未安装时回退 python.exe）",
            psi.FileName.EndsWith("python.exe", StringComparison.OrdinalIgnoreCase)
            || psi.FileName.EndsWith("python3.exe", StringComparison.OrdinalIgnoreCase)
            || psi.FileName.EndsWith("py.exe", StringComparison.OrdinalIgnoreCase), psi.FileName);
        EngineSmokeTests.Assert("python：不经命令行字符串拼接", string.IsNullOrEmpty(psi.Arguments), psi.Arguments);

        var emptyPsi = ScriptArgs.BuildPythonStartInfo(null);
        EngineSmokeTests.AssertEq("python：空脚本同样走 -c（不抛异常）",
            emptyPsi.ArgumentList.Count - PrefixCount(emptyPsi), 2);

        string dir = Path.Combine(Path.GetTempPath(), "rotopad_py_args_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "s.py");
            File.WriteAllText(file, "print(1)");

            var byFile = ScriptArgs.BuildPythonStartInfo(file);
            int fp = PrefixCount(byFile);
            EngineSmokeTests.AssertEq("python：存在的 .py 路径按文件运行", byFile.ArgumentList.Count > fp ? byFile.ArgumentList[fp] : null, file);
            EngineSmokeTests.AssertEq("python：按文件运行时不带 -c", byFile.ArgumentList.Count - fp, 1);

            var byRelative = ScriptArgs.BuildPythonStartInfo("  s.py  ", dir);
            int rp = PrefixCount(byRelative);
            EngineSmokeTests.AssertEq("python：相对路径按工作目录解析", byRelative.ArgumentList.Count > rp ? byRelative.ArgumentList[rp] : null, "s.py");

            var missing = ScriptArgs.BuildPythonStartInfo(@"Data\scripts\not_there.py", dir);
            int mp = PrefixCount(missing);
            EngineSmokeTests.Assert("python：路径不存在 → 当作内联脚本（-c）",
                missing.ArgumentList.Count - mp == 2 && missing.ArgumentList[mp] == "-c");

            var multiLine = ScriptArgs.BuildPythonStartInfo("print(1)\n# x.py", dir);
            int mlp = PrefixCount(multiLine);
            EngineSmokeTests.Assert("python：多行内容不会被当成文件路径",
                multiLine.ArgumentList.Count - mlp == 2 && multiLine.ArgumentList[mlp] == "-c");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 忽略清理失败 */ }
        }

        RunPythonResolverCases();
    }

   /// <summary>
   /// Python 解释器定位回归测试（复现「明明装了 Store 版 Python，PATH 里却漏了 WindowsApps，
   /// 结果运行示例报找不到 python.exe」的场景，以及 py 启动器与经典安装目录回退）。
   /// </summary>
    private static void RunPythonResolverCases()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_py_resolve_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string pathDir = Path.Combine(root, "bin");
            string winApps = Path.Combine(root, "Local", "Microsoft", "WindowsApps");
            string winDir = Path.Combine(root, "Win");
            string pfDir = Path.Combine(root, "PF");
            Directory.CreateDirectory(pathDir);
            Directory.CreateDirectory(winApps);
            Directory.CreateDirectory(winDir);
            Directory.CreateDirectory(pfDir);

            string sep = Path.PathSeparator.ToString();
            string winAppsPathValue = winApps; // 仅 WindowsApps 在 PATH
            string emptyPathValue = Path.Combine(root, "empty-bin"); // 连 WindowsApps 都不在 PATH

            // 1) 真实复现场景：PATH 里没有 WindowsApps，Store Python 别名按 LOCALAPPDATA 兜底命中
            string aliasPy = Path.Combine(winApps, "python.exe");
            File.WriteAllText(aliasPy, "alias");
            var byAliasFallback = ScriptArgs.ResolvePythonInterpreter(emptyPathValue, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：PATH 缺 WindowsApps 时按 LOCALAPPDATA 找到 Store 别名",
                byAliasFallback.FileName, aliasPy);
            EngineSmokeTests.AssertEq("python定位：Store 别名无需额外前缀", byAliasFallback.PrefixArgs.Length, 0);

            // 2) WindowsApps 别名在 PATH 中：优先返回真实安装路径而非 0 字节占位（若同 PATH 有真 python）
            string realDir = Path.Combine(root, "real-python");
            Directory.CreateDirectory(realDir);
            string realPy = Path.Combine(realDir, "python.exe");
            File.WriteAllText(realPy, "real");
            var realFirst = ScriptArgs.ResolvePythonInterpreter(winAppsPathValue + sep + realDir, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：PATH 中的真实 python.exe 优先于 Store 占位", realFirst.FileName, realPy);

            // 3) py 启动器优先级高于 Store 别名，且前缀为 -3
            string pyExe = Path.Combine(winDir, "py.exe");
            File.WriteAllText(pyExe, "py");
            File.Delete(realPy);
            var byPy = ScriptArgs.ResolvePythonInterpreter(winAppsPathValue, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：py.exe 优先于 Store 别名", byPy.FileName, pyExe);
            EngineSmokeTests.Assert("python定位：py.exe 带 -3 前缀", byPy.PrefixArgs.Length == 1 && byPy.PrefixArgs[0] == "-3");

            // 4) py 也不存在时回落 Store 别名（PATH 里的）
            File.Delete(pyExe);
            var byPathStub = ScriptArgs.ResolvePythonInterpreter(winAppsPathValue, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：无真实 python 与 py 时使用 PATH 中 Store 别名", byPathStub.FileName, aliasPy);

            // 5) 经典安装目录回退：按数字版本倒序（Python313 优先于 Python39）
            string localPyRoot = Path.Combine(root, "Local", "Programs", "Python");
            string py39 = Path.Combine(localPyRoot, "Python39");
            string py313 = Path.Combine(localPyRoot, "Python313");
            Directory.CreateDirectory(py39);
            Directory.CreateDirectory(py313);
            File.WriteAllText(Path.Combine(py39, "python.exe"), "39");
            string py313Exe = Path.Combine(py313, "python.exe");
            File.WriteAllText(py313Exe, "313");
            File.Delete(aliasPy); // 排除前面用例创建的 Store 别名，单独验证经典目录回退
            var byClassic = ScriptArgs.ResolvePythonInterpreter(emptyPathValue, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：经典安装目录按版本号倒序选择", byClassic.FileName, py313Exe);

            // 6) 全部不存在：同步纯路径接口回退裸 python.exe，不抛异常
            var none = ScriptArgs.ResolvePythonInterpreter(emptyPathValue, Path.Combine(root, "NoLocal"), Path.Combine(root, "NoPF"), Path.Combine(root, "NoWin"));
            EngineSmokeTests.AssertEq("python定位：完全未安装时回退 python.exe", none.FileName, "python.exe");

            // 7) WindowsApps 跳转别名与经典安装共存（无 py.exe）：经典安装必须优先，不能被 0 字节/重定向占位遮蔽
            File.WriteAllText(aliasPy, "redirector-stub");
            var classicBeforeAlias = ScriptArgs.ResolvePythonInterpreter(emptyPathValue, Path.Combine(root, "Local"), pfDir, winDir);
            EngineSmokeTests.AssertEq("python定位：经典安装目录优先于 WindowsApps 别名（防商店跳转占位遮蔽）", classicBeforeAlias.FileName, py313Exe);

            RunPythonWorkingResolutionCases(root, pfDir, winDir);
            RunPythonAsyncBuildCase();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* 忽略清理失败 */ }
        }
    }

   /// <summary>
   /// 运行时可用性解析：WindowsApps 别名可能是商店跳转占位或已关闭别名，必须逐个探测、跳过坏别名；
   /// 全部不可用时由 ScriptArgs 统一抛出 PythonNotFoundMessage（调用方不再各自判断裸文件名）。
   /// </summary>
    private static void RunPythonWorkingResolutionCases(string root, string pfDir, string winDir)
    {
        string localOnly = Path.Combine(root, "LocalStoreOnly");
        string winAppsOnly = Path.Combine(localOnly, "Microsoft", "WindowsApps");
        string emptyPath = Path.Combine(root, "NoPythonInPath");
        Directory.CreateDirectory(winAppsOnly);

        string badStub = Path.Combine(winAppsOnly, "python.exe");
        string goodStub = Path.Combine(winAppsOnly, "python3.exe");
        File.WriteAllBytes(badStub, Array.Empty<byte>());
        File.WriteAllBytes(goodStub, Array.Empty<byte>());

        var probed = new List<string>();
        var picked = ScriptArgs.ResolveWorkingPythonInterpreterAsync(
            emptyPath, localOnly, pfDir, winDir,
            probeAsync: (psi, _) =>
            {
                probed.Add(psi.FileName);
                // 模拟 python.exe 是商店跳转占位（返回 false），python3.exe 是真实 Store Python。
                return Task.FromResult(string.Equals(psi.FileName, goodStub, StringComparison.OrdinalIgnoreCase));
            },
            useCache: false).GetAwaiter().GetResult();

        EngineSmokeTests.AssertEq("python可用性：跳过不可用的 python.exe 商店占位", picked.FileName, goodStub);
        EngineSmokeTests.Assert("python可用性：两个 WindowsApps 候选按顺序都尝试过",
            probed.Count == 2 && probed[0] == badStub && probed[1] == goodStub, string.Join(" -> ", probed));

        // 真实经典安装候选在前：直接信任文件路径，不额外启动进程探测 Store 别名
        string classicLocal = Path.Combine(root, "Local");
        int probeCount = 0;
        var classicPicked = ScriptArgs.ResolveWorkingPythonInterpreterAsync(
            emptyPath, classicLocal, pfDir, winDir,
            probeAsync: (_, _) => { probeCount++; return Task.FromResult(true); },
            useCache: false).GetAwaiter().GetResult();
        EngineSmokeTests.Assert("python可用性：存在经典安装目录时直接命中且不触发别名探测",
            classicPicked.FileName.EndsWith("Python313\\python.exe", StringComparison.OrdinalIgnoreCase) && probeCount == 0,
            classicPicked.FileName + ", probes=" + probeCount);

        // 残留 py.exe 存在但没有可用 Python 3（py -3 探测失败）：回退到经典安装目录而不是直接启动失败
        string leftoverPy = Path.Combine(winDir, "py.exe");
        File.WriteAllText(leftoverPy, "leftover-py-launcher");
        var afterBadPy = ScriptArgs.ResolveWorkingPythonInterpreterAsync(
            emptyPath, classicLocal, pfDir, winDir,
            probeAsync: (psi, _) => Task.FromResult(!string.Equals(psi.FileName, leftoverPy, StringComparison.OrdinalIgnoreCase)),
            useCache: false).GetAwaiter().GetResult();
        EngineSmokeTests.Assert("python可用性：py -3 探测失败后回退经典安装目录",
            afterBadPy.FileName.EndsWith("Python313\\python.exe", StringComparison.OrdinalIgnoreCase), afterBadPy.FileName);
        File.Delete(leftoverPy);

        // 所有别名均不可用：统一抛 PythonNotFoundMessage
        bool gotFriendlyError = false;
        string? unexpected = null;
        try
        {
            ScriptArgs.ResolveWorkingPythonInterpreterAsync(
                emptyPath, localOnly, pfDir, winDir,
                probeAsync: (_, _) => Task.FromResult(false), useCache: false).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex)
        {
            gotFriendlyError = ex.Message == ScriptArgs.PythonNotFoundMessage;
            unexpected = ex.Message;
        }
        catch (Exception ex)
        {
            unexpected = ex.ToString();
        }
        EngineSmokeTests.Assert("python可用性：全部别名不可用时统一抛友好缺失提示", gotFriendlyError, unexpected);

        // 外部取消不应被吞掉并误报成“未安装 Python”
        bool cancelledPropagated = false;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try
        {
            ScriptArgs.ResolveWorkingPythonInterpreterAsync(
                emptyPath, localOnly, pfDir, winDir,
                probeAsync: (_, token) => Task.FromCanceled<bool>(token), useCache: false, ct: cts.Token)
                .GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            cancelledPropagated = true;
        }
        EngineSmokeTests.Assert("python可用性：取消令牌优先于别名失败结果向上传递", cancelledPropagated);

        // 默认真实进程探测（不注入 probeAsync）：用非 Python 程序冒充 WindowsApps python.exe，
        // 应因退出码非 0 被默认 ProbePythonAsync 跳过，而不是仅凭 File.Exists 选中。
        string systemWhoami = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "whoami.exe");
        if (File.Exists(systemWhoami))
        {
            File.Copy(systemWhoami, badStub, overwrite: true);
            bool defaultProbeRejected = false;
            try
            {
                ScriptArgs.ResolveWorkingPythonInterpreterAsync(
                    winAppsOnly, localOnly, pfDir, Path.Combine(root, "NoWinPy"),
                    probeAsync: null, useCache: false).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException ex) when (ex.Message == ScriptArgs.PythonNotFoundMessage)
            {
                defaultProbeRejected = true;
            }
            catch { /* 其他异常视为失败 */ }
            EngineSmokeTests.Assert("python可用性：默认进程探测会拒绝伪装成 python.exe 的非 Python 程序", defaultProbeRejected);
        }
    }

    private static void RunPythonAsyncBuildCase()
    {
        try
        {
            const string probeScript = "import sys; print('RP_PY_OK', sys.version_info.major)";
            var psi = ScriptArgs.BuildPythonStartInfoAsync(probeScript).GetAwaiter().GetResult();
            int dashC = psi.ArgumentList.IndexOf("-c");
            EngineSmokeTests.Assert("python异步构建：有可用解释器时生成 -c 参数",
                dashC >= 0 && psi.ArgumentList.Count == dashC + 2 && psi.ArgumentList[dashC + 1] == probeScript, psi.FileName);

            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            var run = ScriptProcessRunner.RunAsync(psi).GetAwaiter().GetResult();
            EngineSmokeTests.Assert("python异步构建：构建出的启动信息能真实运行 Python 3 脚本",
                run.ExitCode == 0 && run.StdOut.Contains("RP_PY_OK 3"), $"exit={run.ExitCode}, out={run.StdOut}, err={run.StdErr}");
        }
        catch (InvalidOperationException ex)
        {
            EngineSmokeTests.AssertEq("python异步构建：无可用解释器时抛出统一友好错误", ex.Message, ScriptArgs.PythonNotFoundMessage);
        }
    }

   /// <summary>
   /// cmd 引擎的 /c 引号规则。
   /// cmd 规定：/c 后面整段**以引号开头**、又不满足「恰好两个引号 + 引号之间是空白分隔的
   /// 可执行文件路径」时，会剥掉整段的第一个引号和最后一个引号 —— 于是
   /// <c>"C:\Program Files\X\x.exe" -s "abc"</c> 变成 <c>C:\Program Files\X\x.exe" -s "abc</c>，
   /// 路径里的空格把它切成 <c>C:\Program</c>，报「不是内部或外部命令」，脚本一行都没跑。
   /// 修法（<see cref="ScriptArgs.BuildCmdArgs"/>）：整段再包一层引号，剥掉外层后正好还原。
   /// </summary>
    private static void RunCmdCases()
    {
        const string quoted = "\"C:\\Program Files\\X\\x.exe\" -s \"abc\"";

        EngineSmokeTests.AssertEq("cmd：以引号开头的脚本再包一层引号",
            ScriptArgs.BuildCmdArgs(quoted), "/c \"" + quoted + "\"");
        EngineSmokeTests.AssertEq("cmd：普通脚本原样加 /c",
            ScriptArgs.BuildCmdArgs("echo hi"), "/c echo hi");
        EngineSmokeTests.AssertEq("cmd：前导空白同样按引号处理",
            ScriptArgs.BuildCmdArgs("  \"C:\\a b\\x.exe\""), "/c \"  \"C:\\a b\\x.exe\"\"");
        EngineSmokeTests.AssertEq("cmd：null 得到空脚本", ScriptArgs.BuildCmdArgs(null), "/c ");

   // 多行脚本：cmd /c 只执行命令串第一行，后续行被静默丢弃（旧实现只跑 @echo off → 表现为“没反应”）。
        EngineSmokeTests.Assert("cmd：仅末尾换行的单行不算多行", !ScriptArgs.HasMultipleCmdLines("echo hi\r\n"));
        EngineSmokeTests.Assert("cmd：两行有效命令判定为多行", ScriptArgs.HasMultipleCmdLines("echo a\r\necho b"));

        var singlePsi = ScriptArgs.BuildCmdStartInfo("echo hi", out string? singleTemp);
        EngineSmokeTests.Assert("cmd：单行不生成临时文件",
            singleTemp is null && singlePsi.Arguments == "/c echo hi");

        const string multiScript = "@echo off\r\nset RP_CMD_TEST=ok\r\necho first\r\necho [%RP_CMD_TEST%]";
        var multiPsi = ScriptArgs.BuildCmdStartInfo(multiScript, out string? batFile);
        EngineSmokeTests.Assert("cmd 多行：生成临时批处理文件", batFile is not null && File.Exists(batFile));
        EngineSmokeTests.Assert("cmd 多行：临时文件内容完整（末尾补换行，防 cmd 丢末行）",
            batFile is not null && File.ReadAllText(batFile) == ScriptArgs.CmdUtf8Preamble + multiScript + "\r\n");
        var multiRes = RunCmd(multiPsi.Arguments);
        EngineSmokeTests.AssertEq("cmd 多行：退出码 0", multiRes.ExitCode, 0);
        EngineSmokeTests.Assert("cmd 多行：后续行确实执行",
            multiRes.StdOut.Contains("first") && multiRes.StdOut.Contains("[ok]"),
            $"stdOut={multiRes.StdOut.Trim()} stdErr={multiRes.StdErr.Trim()}");
        ScriptArgs.DeleteTempFile(batFile);
        EngineSmokeTests.Assert("cmd 多行：清理后临时文件已删除",
            batFile is not null && !File.Exists(batFile));

   // 多行版改为 UTF-8 无 BOM + 首行 chcp 65001；中文和 Emoji 不能再被 CP936 有损替换为 '?'。
        const string unicodeScript = "@echo off\r\necho 你好 ✅";
        var unicodePsi = ScriptArgs.BuildCmdStartInfo(unicodeScript, out string? unicodeBat);
        EngineSmokeTests.Assert("cmd 多行：末行无换行时自动补换行（否则 cmd 在 UTF-8 代码页下静默丢弃末行）",
            unicodeBat is not null && File.ReadAllText(unicodeBat).EndsWith("\r\n", StringComparison.Ordinal));
        ScriptArgs.ConfigureCmdUtf8Output(unicodePsi);
        var unicodeRes = RunCmd(unicodePsi);
        EngineSmokeTests.AssertEq("cmd 多行：Unicode 脚本退出码 0", unicodeRes.ExitCode, 0);
        EngineSmokeTests.Assert("cmd 多行：中文与 Emoji 输出完整",
            unicodeRes.StdOut.Contains("你好 ✅"),
            $"stdOut={unicodeRes.StdOut.Trim()} stdErr={unicodeRes.StdErr.Trim()}");
        ScriptArgs.DeleteTempFile(unicodeBat);

   // 端到端：同一段 4 个引号的脚本，旧参数串把路径拆坏、新参数串正常执行
        const string dotnet = @"C:\Program Files\dotnet\dotnet.exe";
        if (!System.IO.File.Exists(dotnet))
        {
            Console.WriteLine("  [skip] 本机没有 dotnet.exe，跳过 cmd 端到端");
            return;
        }

        const string script = "\"C:\\Program Files\\dotnet\\dotnet.exe\" \"--version\"";
        var oldStyle = RunCmd("/c " + script);
        EngineSmokeTests.Assert("cmd 端到端：旧写法退出码非 0（路径被截断）",
            oldStyle.ExitCode != 0, oldStyle.StdErr.Trim());

        var newStyle = RunCmd(ScriptArgs.BuildCmdArgs(script));
        EngineSmokeTests.AssertEq("cmd 端到端：BuildCmdArgs 后退出码为 0", newStyle.ExitCode, 0);
        EngineSmokeTests.Assert("cmd 端到端：新写法拿到了版本号",
            newStyle.StdOut.Trim().Length > 0 && newStyle.StdErr.Trim().Length == 0,
            $"stdOut={newStyle.StdOut.Trim()} stdErr={newStyle.StdErr.Trim()}");
    }

    private readonly struct CmdResult
    {
        public int ExitCode { get; init; }
        public string StdOut { get; init; }
        public string StdErr { get; init; }
    }

    private static CmdResult RunCmd(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            return RunCmd(psi);
        }
        catch (Exception ex)
        {
            return new CmdResult { ExitCode = -1, StdOut = string.Empty, StdErr = ex.Message };
        }
    }

    private static CmdResult RunCmd(ProcessStartInfo psi)
    {
        try
        {
            using var p = Process.Start(psi)!;
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(30000))
            {
                try { p.Kill(true); } catch { /* 忽略 */ }
                return new CmdResult { ExitCode = -1, StdOut = stdout, StdErr = "cmd 超时未退出" };
            }

            return new CmdResult { ExitCode = p.ExitCode, StdOut = stdout, StdErr = stderr };
        }
        catch (Exception ex)
        {
            return new CmdResult { ExitCode = -1, StdOut = string.Empty, StdErr = ex.Message };
        }
    }

    private readonly struct PsResult
    {
        public bool Started { get; init; }
        public int ExitCode { get; init; }
        public string StdOut { get; init; }
        public string StdErr { get; init; }
        public string Error { get; init; }
    }

    private static PsResult RunPowerShell(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var p = Process.Start(psi);
            if (p is null) return new PsResult { Error = "Process.Start 返回 null" };

            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(30000))
            {
                try { p.Kill(true); } catch { /* 忽略 */ }
                return new PsResult { Error = "powershell 超时未退出" };
            }

            return new PsResult { Started = true, ExitCode = p.ExitCode, StdOut = stdout, StdErr = stderr, Error = string.Empty };
        }
        catch (Exception ex)
        {
            return new PsResult { Error = ex.Message };
        }
    }
}
