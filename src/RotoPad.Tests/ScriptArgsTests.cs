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
   /// （本机不一定装了 python，这里只验证纯逻辑，不启动解释器。）
   /// </summary>
    private static void RunPythonCases()
    {
        const string inline = "import sys\nprint(\"你好 'x' 100%\", sys.argv[1:])\n";
        var psi = ScriptArgs.BuildPythonStartInfo(inline);
        EngineSmokeTests.AssertEq("python：内联脚本以 -c 交给解释器", psi.ArgumentList.Count > 0 ? psi.ArgumentList[0] : null, "-c");
        EngineSmokeTests.AssertEq("python：脚本原样作为独立参数", psi.ArgumentList.Count > 1 ? psi.ArgumentList[1] : null, inline);
        EngineSmokeTests.AssertEq("python：进程名", psi.FileName, "python.exe");
        EngineSmokeTests.Assert("python：不经命令行字符串拼接", string.IsNullOrEmpty(psi.Arguments), psi.Arguments);

        EngineSmokeTests.AssertEq("python：空脚本同样走 -c（不抛异常）",
            ScriptArgs.BuildPythonStartInfo(null).ArgumentList.Count, 2);

        string dir = Path.Combine(Path.GetTempPath(), "rotopad_py_args_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "s.py");
            File.WriteAllText(file, "print(1)");

            var byFile = ScriptArgs.BuildPythonStartInfo(file);
            EngineSmokeTests.AssertEq("python：存在的 .py 路径按文件运行", byFile.ArgumentList.Count > 0 ? byFile.ArgumentList[0] : null, file);
            EngineSmokeTests.AssertEq("python：按文件运行时不带 -c", byFile.ArgumentList.Count, 1);

            var byRelative = ScriptArgs.BuildPythonStartInfo("  s.py  ", dir);
            EngineSmokeTests.AssertEq("python：相对路径按工作目录解析", byRelative.ArgumentList.Count > 0 ? byRelative.ArgumentList[0] : null, "s.py");

            var missing = ScriptArgs.BuildPythonStartInfo(@"Data\scripts\not_there.py", dir);
            EngineSmokeTests.Assert("python：路径不存在 → 当作内联脚本（-c）", missing.ArgumentList.Count == 2 && missing.ArgumentList[0] == "-c");

            var multiLine = ScriptArgs.BuildPythonStartInfo("print(1)\n# x.py", dir);
            EngineSmokeTests.Assert("python：多行内容不会被当成文件路径", multiLine.ArgumentList.Count == 2 && multiLine.ArgumentList[0] == "-c");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 忽略清理失败 */ }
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
        EngineSmokeTests.Assert("cmd 多行：临时文件内容完整",
            batFile is not null && File.ReadAllText(batFile) == ScriptArgs.CmdUtf8Preamble + multiScript);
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
