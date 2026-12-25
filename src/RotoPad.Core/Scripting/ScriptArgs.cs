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
        File.WriteAllText(path, CmdUtf8Preamble + text, CmdUtf8);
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

   /// <summary>
   /// python 的启动信息：内联脚本经 <c>-c</c> 交给解释器；脚本框里填的是一个存在的 .py 文件路径时
   /// 按文件运行（保留「填路径」的用法）。<paramref name="workingDirectory"/> 是子进程的工作目录，
   /// 相对路径按它解析，与解释器看到的一致。
   ///
   /// 【为什么需要它】
   /// 旧写法 <c>new ProcessStartInfo("python.exe", script)</c> 把整段脚本当成**一个参数**，
   /// python 把它当作脚本文件路径去打开，报「can't open file '…\print'」——内联脚本从来跑不起来。
   /// 这里脚本经 <see cref="ProcessStartInfo.ArgumentList"/> 逐个传参，不经过命令行拼接，
   /// 引号、换行、中文都会原样到达解释器。
   /// （限制：-c 方式下脚本里没有 <c>__file__</c>，命令行总长上限约 3 万字符；超长脚本请存成文件再填路径。）
   /// </summary>
    public static ProcessStartInfo BuildPythonStartInfo(string? script, string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo("python.exe");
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
