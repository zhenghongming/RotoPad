using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Core.Scripting;
using RotoPad.Storage.Json;
using QRCoder;

namespace RotoPad.App.Modules;

/// <summary>
/// 首批内置模块。所有模块实现 IActionModule，由 ComboEngine 通过
/// IModuleRegistry 分发执行；流控（If/Each/Repeat/...）由引擎内置处理，无需模块。
/// </summary>
internal sealed class LaunchAppModule : IActionModule
{
    public string Type => "LaunchApp";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ctx.GetParam("target", ctx.GetParam("exe")),
                Arguments = ctx.GetParam("args"),
                WorkingDirectory = ctx.GetParam("workDir"),
                UseShellExecute = true
            };
            var p = Process.Start(psi);
            r.Outputs["ok"] = true;
            if (ctx.GetParam("wait").Equals("true", StringComparison.OrdinalIgnoreCase) && p is not null)
            {
   // 异步等待，避免阻塞调用方（UI）线程导致整个程序无响应。
                await p.WaitForExitAsync(ct).ConfigureAwait(false);
                r.Outputs["exitCode"] = p.ExitCode;
            }
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"LaunchApp 失败：{ex.Message}");
        }

        return r;
    }
}

internal sealed class OpenUrlModule : IActionModule
{
    public string Type => "OpenUrl";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ctx.GetParam("url"),
                UseShellExecute = true
            });
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
        }

        return Task.FromResult(r);
    }
}

internal sealed class SendKeysModule : IActionModule
{
    public string Type => "SendKeys";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        string keys = ctx.GetParam("text");
        bool ok = await Task.Run(() => KeyboardSimulator.SendKeys(ctx.TargetHwnd, keys), ct).ConfigureAwait(false);
        var r = new ModuleResult();
        r.Outputs["ok"] = ok;
        if (!ok) r.Outputs["error"] = "按键注入失败（目标窗口可能权限更高或前台切换失败）";
        return r;
    }
}

internal sealed class SendTextModule : IActionModule
{
    public string Type => "SendText";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        string text = ctx.GetParam("text");
        bool ok = await Task.Run(() => KeyboardSimulator.SendText(ctx.TargetHwnd, text), ct).ConfigureAwait(false);
        var r = new ModuleResult();
        r.Outputs["ok"] = ok;
        if (!ok) r.Outputs["error"] = "文本注入失败（目标窗口可能权限更高或前台切换失败）";
        return r;
    }
}

internal sealed class RunScriptModule : IActionModule
{
    public string Type => "RunScript";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string engine = ctx.GetParam("engine", "PowerShell").ToLowerInvariant();
        string script = ctx.GetParam("script");
        bool capture = ctx.GetParam("captureOutput").Equals("true", StringComparison.OrdinalIgnoreCase);

        ProcessStartInfo psi;
        string? cmdTempFile = null;
        if (engine == "cmd")
        {
   // 多行脚本必须落临时 .bat：cmd /c 只执行命令串第一行，后续行被静默丢弃
   //（详见 ScriptArgs.BuildCmdStartInfo 注释）。
            psi = ScriptArgs.BuildCmdStartInfo(script, out cmdTempFile);
        }
        else if (engine == "python")
        {
            try
            {
                psi = await ScriptArgs.BuildPythonStartInfoAsync(script, AppDataLocations.BaseDir, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = ex.Message;
                return r;
            }
        }
        else
        {
   // 改用 -EncodedCommand，避免脚本里的双引号被命令行解析器吃掉
   //（详见 RotoPad.Core.Scripting.ScriptArgs 的注释）。
            psi = new ProcessStartInfo("powershell.exe", ScriptArgs.BuildPowerShellArgs(script));
        }

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        if (cmdTempFile is not null)
        {
            // 多行批处理内部会切到 UTF-8（见 ScriptArgs.BuildCmdStartInfo）；输出必须按同样编码解码。
            ScriptArgs.ConfigureCmdUtf8Output(psi);
        }

   // 显式指定工作目录为 exe 所在目录。
   // 否则子进程继承“本进程当前目录”——自启动时那是 %SystemRoot%\System32，
   // 脚本里 .\Data\scripts\xxx.ps1 这类相对路径就找不到文件（动作表现成“没反应”）。
        try
        {
            psi.WorkingDirectory = AppDataLocations.BaseDir;
        }
        catch (Exception ex)
        {
            Logger.Warn($"[脚本] 设置工作目录失败：{ex.Message}");
        }

        try
        {
            if (capture)
            {
   // 捕获输出必须异步等待。旧实现同步 ReadToEnd + WaitForExit，
   // 若脚本同步向本程序窗口发消息（如关屏的 WM_SYSCOMMAND 广播），
   // 会与该窗口互等，导致整个程序假死（钩子/托盘全部无响应）。
   // 详见 RotoPad.Core.Scripting.ScriptProcessRunner 类注释。
                var run = await ScriptProcessRunner.RunAsync(
                    psi, ct, () => ScriptArgs.DeleteTempFile(cmdTempFile)).ConfigureAwait(false);
                r.Outputs["stdOut"] = run.StdOut;
                r.Outputs["stdErr"] = run.StdErr;
                r.Outputs["exitCode"] = run.ExitCode;
   // explorer 成功时也返回退出码 1（见 ScriptExitPolicy），不再误报失败。
                bool benign = ScriptExitPolicy.IsBenignExplorerExit(engine, script, run.ExitCode);
                r.Outputs["ok"] = run.ExitCode == 0 || benign;
                if (run.ExitCode != 0)
                {
                    if (benign)
                    {
                        Logger.Info($"[脚本] explorer 退出码 {run.ExitCode} 属正常现象（已打开资源管理器），不视为失败");
                    }
                    else
                    {
                        ReportFailure(ctx, engine, run.ExitCode, run.StdErr);
                    }
                }
            }
            else
            {
   // 不捕获输出时也把 stdout/stderr 落日志。
   // 旧实现直接 Process.Start 后不管，脚本失败（路径不存在、语法错、权限不足）完全静默，
   // 用户只看到“动作没反应”，日志里也查不到任何线索。
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                var proc = Process.Start(psi);
                r.Outputs["ok"] = proc is not null;
                if (proc is not null)
                {
   // 临时批处理文件要等 cmd 执行完才能删除：交给后台任务在进程退出后清理。
                    string? tempForTask = cmdTempFile;
                    cmdTempFile = null;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                            Task<string> errTask = proc.StandardError.ReadToEndAsync();
                            // cmd 退出后立刻删除临时 .bat；等待 stdout/stderr EOF 可能被
                            // start /b 启动的后台子进程拖住（继承管道句柄），不能与清理绑定。
                            await proc.WaitForExitAsync().ConfigureAwait(false);
                            ScriptArgs.DeleteTempFile(tempForTask);
                            tempForTask = null;

                            string stdout = await outTask.ConfigureAwait(false);
                            string stderr = await errTask.ConfigureAwait(false);
                            if (!string.IsNullOrWhiteSpace(stdout))
                            {
                                Logger.Info($"[脚本] 输出：{stdout.Trim()}");
                            }

                            if (!string.IsNullOrWhiteSpace(stderr))
                            {
                                Logger.Warn($"[脚本] 错误输出：{stderr.Trim()}");
                            }

                            if (proc.ExitCode != 0)
                            {
                                if (ScriptExitPolicy.IsBenignExplorerExit(engine, script, proc.ExitCode))
                                {
                                    Logger.Info($"[脚本] explorer 退出码 {proc.ExitCode} 属正常现象（已打开资源管理器），不视为失败");
                                }
                                else
                                {
                                    ReportFailure(ctx, engine, proc.ExitCode, stderr);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn($"[脚本] 读取输出失败：{ex.Message}");
                        }
                        finally
                        {
                            try { proc.Dispose(); } catch { /* 忽略 */ }
                            ScriptArgs.DeleteTempFile(tempForTask);
                        }
                    });
                }
            }
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
        }
        finally
        {
            ScriptArgs.DeleteTempFile(cmdTempFile);
        }

        return r;
    }
   /// <summary>
   /// 脚本非零退出时的统一反馈：写日志 + 弹一条 Toast。
   /// 以前只写日志，界面上完全没动静（“动作点了没反应”）；最典型的就是 cmd 把带空格的
   /// 引号路径拆坏后报「不是内部或外部命令」，进程秒退、退出码 1。
   /// </summary>
    private static void ReportFailure(StepContext ctx, string engine, int exitCode, string? stderr)
    {
        string detail = FirstLine(stderr);
        Logger.Warn($"[脚本] 退出码 {exitCode}（{engine}）" + (detail.Length > 0 ? $"：{detail}" : string.Empty));
        ctx.Notify?.Invoke(detail.Length > 0
            ? $"脚本执行失败（退出码 {exitCode}）：{detail}"
            : $"脚本执行失败（退出码 {exitCode}）");
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string s = text.Trim();
        int nl = s.IndexOfAny(new[] { '\r', '\n' });
        if (nl > 0)
        {
            s = s[..nl].Trim();
        }

        return s.Length > 120 ? s[..120] + "…" : s;
    }
}

internal sealed class SetClipboardModule : IActionModule
{
    public string Type => "SetClipboard";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
   // 标记为自己写入：「剪贴板变化」事件规则不响应本程序写进去的内容（否则「变化 → 处理 → 写回」会无限自触发）
            ClipboardSelfWrite.Mark();
            System.Windows.Clipboard.SetText(ctx.GetParam("text"));
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
        }

        return Task.FromResult(r);
    }
}

internal sealed class GetClipboardTextModule : IActionModule
{
    public string Type => "GetClipboardText";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            string t = System.Windows.Clipboard.GetText();
            r.Outputs["text"] = t;
            r.Outputs["ok"] = !string.IsNullOrEmpty(t);
        }
        catch (Exception ex)
        {
            r.Outputs["text"] = string.Empty;
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
        }

        return Task.FromResult(r);
    }
}

/// <summary>
/// 获取选中文本：向目标窗口发送 Ctrl+C，读取剪贴板得到选中内容。
/// 适用于记事本/浏览器等支持复制选中内容的程序。
/// </summary>
internal sealed class GetSelectedTextModule : IActionModule
{
    public string Type => "GetSelectedText";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            bool hasExternalTarget = ctx.TargetHwnd != IntPtr.Zero && !IsOwnProcessWindow(ctx.TargetHwnd);

   // **本程序窗口里的选区**只在“没有明确外部目标”时才考虑，
   // 且必须编辑器自己处于活动状态（见 ComboEditorWindow.ReadOwnSelection）。
   // 否则：在编辑器里选过一次后，从面板触发动作时焦点还在编辑器那个文本框上，
   // 就会一直返回那条旧文字（用户实测：切到别的程序选中新文字，结果还是“搜索”）。
            if (!hasExternalTarget)
            {
                string own = RotoPad.App.Infrastructure.InputTargetBridge.GetOwnWindowSelection();
                if (!string.IsNullOrEmpty(own))
                {
                    r.Outputs["text"] = own;
                    r.Outputs["ok"] = true;
                    r.Outputs["source"] = "editor";
                    EngineTrace.Log($"获取选中文本（编辑器内选中）：{own.Length} 字");
                    Logger.Info($"[取词] 成功（编辑器内选中）：{own.Length} 字");
                    return r;
                }
            }

   // （方案 A）：再走 **UI Automation 直读选区**——不按 Ctrl+C、不抢前台、不动剪贴板。
   // UIA 放**后台线程**跑并设硬超时（UIA 遇到忙的程序会阻塞，曾把编辑器卡住）。
            string viaUia = await TryReadSelectionByUiaAsync(ctx.TargetHwnd, hasExternalTarget, ct);
            if (!string.IsNullOrEmpty(viaUia))
            {
                r.Outputs["text"] = viaUia;
                r.Outputs["ok"] = true;
                r.Outputs["source"] = "uia";
                EngineTrace.Log($"获取选中文本（UIA 直读）：{viaUia.Length} 字");
                Logger.Info($"[取词] 成功（UIA）：{viaUia.Length} 字");
                return r;
            }

   // UIA 拿不到（程序不支持 TextPattern / 权限受阻）才回退 Ctrl+C，
   // 按顺序尝试窗口：上下文目标（外部程序）→ 当前前台（含本程序）→ 记忆的外部前台。
            var candidates = BuildCandidates(ctx.TargetHwnd);
            var tried = new List<string>();
            bool anyCopied = false;

            foreach (var cand in candidates)
            {
                var attempt = await TryCopyAsync(cand, ct);
                tried.Add(DescribeWindow(cand) + (attempt.Copied ? "(写过剪贴板)" : "(无变化)"));
                anyCopied |= attempt.Copied;

                if (attempt.Copied && !string.IsNullOrEmpty(attempt.Text))
                {
                    r.Outputs["text"] = attempt.Text;
                    r.Outputs["ok"] = true;
                    EngineTrace.Log($"获取选中文本：{attempt.Text.Length} 字（来自 hwnd=0x{cand.ToInt64():X}）");
                    Logger.Info($"[取词] 成功：{attempt.Text.Length} 字（hwnd=0x{cand.ToInt64():X}，尝试过 {string.Join(" / ", tried)}）");
                    return r;
                }
            }

            r.Outputs["text"] = string.Empty;
            r.Outputs["ok"] = false;
            r.Outputs["error"] = candidates.Count == 1 && candidates[0] == IntPtr.Zero
                ? "没有可用的目标窗口（请从面板/热键触发，或在编辑器里先选中文字再运行）"
                : anyCopied
                    ? "窗口写了剪贴板但内容为空（可能是非文本内容）"
                    : "没有取到内容：这些窗口可能都没有选区，或复制被拦截";
            EngineTrace.Warn($"获取选中文本失败：{r.Outputs["error"]}（尝试过 {string.Join(" / ", tried)}）");
            Logger.Warn($"[取词] 失败：{r.Outputs["error"]}（尝试过 {string.Join(" / ", tried)}）");
        }
        catch (Exception ex)
        {
            r.Outputs["text"] = string.Empty;
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            EngineTrace.Warn($"获取选中文本异常：{ex.Message}");
        }

        return r;
    }

   /// <summary>
   /// UIA 读选区的**异步包装**：放到线程池上跑，最多等 <paramref name="budgetMs"/> 毫秒。
   /// 超时就直接放弃（后台那次调用自己跑完就回收），绝不让 UI 线程跟着卡住。
   /// </summary>
    private static async Task<string> TryReadSelectionByUiaAsync(
        IntPtr fromContext, bool hasExternalTarget, CancellationToken ct)
    {
        const int budgetMs = 900;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        Task<string> work;
        try
        {
            work = Task.Run(() => TryReadSelectionByUia(fromContext, hasExternalTarget));
        }
        catch
        {
            return string.Empty;
        }

        var finished = await Task.WhenAny(work, Task.Delay(budgetMs, ct)).ConfigureAwait(false);
        if (!ReferenceEquals(finished, work))
        {
            Logger.Info($"[取词] UIA 直读超时（>{budgetMs}ms），改用 Ctrl+C");
            return string.Empty;
        }

        try
        {
            string text = await work.ConfigureAwait(false);
            Logger.Info($"[取词] UIA 直读耗时 {sw.ElapsedMilliseconds}ms，结果 {text.Length} 字");
            return text;
        }
        catch
        {
            return string.Empty;
        }
    }

   /// <summary>
   /// 用 UI Automation 读「当前选区」文本：不动剪贴板、不切前台。
   /// 顺序：① 焦点控件（编辑器里选中文字时就在这儿）② 上下文指定的外部窗口 ③ 记忆的外部前台窗口
   ///（在别的程序里选中后跑编辑器运行时，它虽已失去焦点，选区通常还在）。
   /// 返回空串表示拿不到 —— 程序不支持 TextPattern、权限受阻，或确实没有选区。
   /// </summary>
    private static string TryReadSelectionByUia(IntPtr fromContext, bool hasExternalTarget)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

   // ① 上下文明确指了外部目标（面板/热键/悬浮按钮触发）→ **只**读它的选区，最精确；
   //    绝不读“焦点控件”：面板不抢焦点，焦点可能还留在编辑器的旧选区上。
        if (hasExternalTarget)
        {
   // 先读目标进程里**当前真正聚焦**的控件（Chrome 里就是网页正文），
   // 再扫整棵控件树 —— 否则地址栏里残留的选区会盖掉网页里的选区。
            try
            {
                var focused = AutomationElement.FocusedElement;
                NativeMethods.GetWindowThreadProcessId(fromContext, out uint targetPid);
                if (focused is not null && targetPid != 0 && focused.Current.ProcessId == targetPid)
                {
                    string focusedText = ReadSelectionFrom(focused, sw, 350);
                    if (focusedText.Length > 0)
                    {
                        return focusedText;
                    }
                }
            }
            catch
            {
   // 落到下面的整窗扫描
            }

            string text = ReadSelectionFromWindow(fromContext, sw, 600);
            if (text.Length > 0)
            {
                return text;
            }
        }

   // ② 没有外部目标时：焦点控件（但必须是**外部进程**的控件，别读自己的）
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && focused.Current.ProcessId != Environment.ProcessId)
            {
                string text = ReadSelectionFrom(focused, sw, 400);
                if (text.Length > 0)
                {
                    return text;
                }
            }
        }
        catch
        {
   // UIA 在系统忙/权限不足时会抛：直接走下一步
        }

        var external = RotoPad.App.Infrastructure.InputTargetBridge.GetLastExternalForeground();
        if (external != IntPtr.Zero && external != fromContext)
        {
            string text = ReadSelectionFromWindow(external, sw, 500);
            if (text.Length > 0)
            {
                return text;
            }
        }

        return string.Empty;
    }

    private static string ReadSelectionFromWindow(IntPtr hwnd, System.Diagnostics.Stopwatch sw, int budgetMs)
    {
        try
        {
            return ReadSelectionFrom(AutomationElement.FromHandle(hwnd), sw, budgetMs);
        }
        catch
        {
            return string.Empty;
        }
    }

   /// <summary>
   /// 从一个元素（及其内部支持 TextPattern 的子控件）里读选区文本。
   /// 只在这个元素自己或后代身上找，不会跑到别的窗口去。
   /// </summary>
    private static string ReadSelectionFrom(AutomationElement? root, System.Diagnostics.Stopwatch sw, int budgetMs)
    {
        if (root is null)
        {
            return string.Empty;
        }

        long deadline = sw.ElapsedMilliseconds + budgetMs;
        var elements = new List<AutomationElement>(48);

        try
        {
            if (root.TryGetCurrentPattern(TextPattern.Pattern, out _))
            {
                elements.Add(root);
            }
        }
        catch
        {
   // 忽略：该元素不支持或已失效
        }

        try
        {
            var condition = new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true);
            foreach (AutomationElement child in root.FindAll(TreeScope.Descendants, condition))
            {
                elements.Add(child);
                if (elements.Count >= 48)
                {
                    break;
                }
            }
        }
        catch
        {
   // 找子树失败就用已收集到的
        }

        foreach (var element in elements)
        {
            if (sw.ElapsedMilliseconds > deadline)
            {
                break;
            }

            try
            {
                if (!element.TryGetCurrentPattern(TextPattern.Pattern, out object? pattern)
                    || pattern is not TextPattern textPattern)
                {
                    continue;
                }

                var selection = textPattern.GetSelection();
                if (selection.Length == 0)
                {
                    continue;
                }

                var sb = new StringBuilder();
                foreach (var range in selection)
                {
                    sb.Append(range.GetText(-1));
                }

   // 只有光标没有选中（退化区间）时 GetText 返回空串，跳过即可
                if (sb.Length > 0)
                {
                    return sb.ToString();
                }
            }
            catch
            {
   // 单个控件读失败不影响其它
            }
        }

        return string.Empty;
    }

   /// <summary>
   /// 把窗口描述成 <c>0x1A2B3C「标题」(进程名)</c>，写进日志/错误里。
   /// 取词失败最常见的原因是“发给了错的窗口”——没有标题就只能看到一串句柄，根本判断不了。
   /// </summary>
    internal static string DescribeWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return "0x0(无窗口)";
        }

        string title = string.Empty;
        string proc = string.Empty;
        try
        {
            title = GetWindowTitle(hwnd);
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0)
            {
                try
                {
                    proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                }
                catch
                {
                    proc = $"pid{pid}";
                }
            }
        }
        catch
        {
   // 描述失败不影响主流程
        }

        string name = string.IsNullOrWhiteSpace(title) ? string.Empty : "「" + Trim(title, 24) + "」";
        string p = string.IsNullOrWhiteSpace(proc) ? string.Empty : "(" + proc + ")";
        return $"0x{hwnd.ToInt64():X}{name}{p}";
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        try
        {
            var sb = new StringBuilder(512);
            int len = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
            if (len <= 0)
            {
                return string.Empty;
            }

            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Trim(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";

   /// <summary>
   /// 依次试哪几个窗口：上下文目标（外部程序）→ 当前前台（**包含本程序**，编辑器内选中就靠它）
   /// → 记忆的外部前台窗口。去重，最后兜底一个 0（= 发给当时的前台）。
   /// </summary>
    private static List<IntPtr> BuildCandidates(IntPtr fromContext)
    {
        var list = new List<IntPtr>();

        void Add(IntPtr h)
        {
            if (!list.Contains(h))
            {
                list.Add(h);
            }
        }

        if (fromContext != IntPtr.Zero && !IsOwnProcessWindow(fromContext))
        {
            Add(fromContext);
        }

   // 记忆的外部前台优先于“当前前台”：在编辑器里点运行时，当前前台就是编辑器自己，
   // 而真正有选区的是刚刚用过的那个程序。忘记顺序会把 Ctrl+C 发给编辑器（无选区 → 必然失败）。
        var external = RotoPad.App.Infrastructure.InputTargetBridge.GetLastExternalForeground();
        if (external != IntPtr.Zero)
        {
            Add(external);
        }

        Add(NativeMethods.GetForegroundWindow());

        if (list.Count == 0)
        {
            Add(IntPtr.Zero);
        }

        return list;
    }

   /// <summary>
   /// 向一个窗口发 Ctrl+C，靠**剪贴板序号**判断复制是否发生（内容比对会把“复制了同样的文字”误判成失败）。
   /// 序号变了但文本为空时再等几轮（有些程序是“先清空再写内容”）。
   /// </summary>
    private static async Task<(bool Copied, string Text)> TryCopyAsync(IntPtr target, CancellationToken ct)
    {
        uint beforeSeq = NativeMethods.GetClipboardSequenceNumber();
        KeyboardSimulator.SendKeys(target, "^c");

   // WM_COPY 兜底：EverEdit 这类 Win32 编辑器对模拟 Ctrl+C 不响应，
   // 但直接给它的**焦点子控件**发 WM_COPY 能复制选区 —— 不需要抢前台、也不受焦点归属影响。
        bool messageTried = false;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 600)
        {
            await Task.Delay(50, ct);
            if (NativeMethods.GetClipboardSequenceNumber() != beforeSeq)
            {
                break;
            }

   // 前 200ms 是给 Ctrl+C 自己的机会；仍无变化就试 WM_COPY
            if (!messageTried && sw.ElapsedMilliseconds >= 200)
            {
                messageTried = true;
                TryCopyByMessage(target);
            }
        }

        if (NativeMethods.GetClipboardSequenceNumber() == beforeSeq)
        {
            return (false, string.Empty);
        }

        string text = SafeClipboardText();
        for (int i = 0; i < 3 && string.IsNullOrEmpty(text); i++)
        {
            await Task.Delay(80, ct);
            text = SafeClipboardText();
        }

        return (true, text);
    }

   /// <summary>向目标窗口的焦点控件发 WM_COPY；失败/无响应直接返回 false。</summary>
    private static bool TryCopyByMessage(IntPtr target)
    {
        try
        {
            uint tid = NativeMethods.GetWindowThreadProcessId(target, out _);
            if (tid == 0)
            {
                return false;
            }

            var info = new NativeMethods.GUITHREADINFO
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.GUITHREADINFO>()
            };
            if (!NativeMethods.GetGUIThreadInfo(tid, ref info) || info.hwndFocus == IntPtr.Zero)
            {
                return false;
            }

            NativeMethods.SendMessageTimeoutForCopy(info.hwndFocus, 0x0301 /* WM_COPY */,
                IntPtr.Zero, IntPtr.Zero, 0x0002 /* SMTO_ABORTIFHUNG */, 300, out _);
            Logger.Info($"[取词] Ctrl+C 无效，改向焦点控件 0x{info.hwndFocus.ToInt64():X} 发 WM_COPY");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsOwnProcessWindow(IntPtr hwnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch
        {
            return false;
        }
    }

    private static string SafeClipboardText()
    {
        try
        {
            return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : string.Empty;
        }
        catch
        {
   // 剪贴板被别的程序锁住时会抛异常：当作“还没读到”，下一轮再试
            return string.Empty;
        }
    }
}

internal sealed class ShowMessageModule : IActionModule
{
    public string Type => "ShowMessage";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string buttons = ctx.GetParam("buttons", "OK");
        string icon = ctx.GetParam("icon", "Information");

        var mb = buttons.Trim().ToLowerInvariant() switch
        {
            "okcancel" => MessageBoxButton.OKCancel,
            "yesno" => MessageBoxButton.YesNo,
            _ => MessageBoxButton.OK
        };
        var mi = icon.Trim().ToLowerInvariant() switch
        {
            "warning" or "exclamation" => MessageBoxImage.Warning,
            "error" => MessageBoxImage.Error,
            "question" or "?" => MessageBoxImage.Question,
            _ => MessageBoxImage.Information
        };

        MessageBoxResult res = AppMessageBox.Show(
            ctx.GetParam("message"), ctx.GetParam("caption", "RotoPad"), mb, mi);
        r.Outputs["result"] = res.ToString();
        return Task.FromResult(r);
    }
}

internal sealed class NotifyModule : IActionModule
{
    public string Type => "Notify";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        ctx.Notify?.Invoke(ctx.GetParam("message"));
        return Task.FromResult(new ModuleResult { Outputs = { ["ok"] = true } });
    }
}

/// <summary>
/// Toast 通知：用 ToastService 弹出一个非阻塞、自动消失的轻量提示（带类型配色），
/// 适合作为动作执行成功/失败反馈，替代托盘提示。支持 Info/Success/Warning/Error 与自定义停留时长。
/// </summary>
internal sealed class ToastModule : IActionModule
{
    public string Type => "Toast";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string message = ctx.GetParam("message");
        if (string.IsNullOrWhiteSpace(message))
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = "message 为空";
            ctx.Notify?.Invoke("Toast 通知失败：请先填写 message");
            return Task.FromResult(r);
        }

        ToastType type = ctx.GetParam("type", "Info").Trim().ToLowerInvariant() switch
        {
            "success" or "ok" => ToastType.Success,
            "warning" or "warn" => ToastType.Warning,
            "error" or "err" => ToastType.Error,
            _ => ToastType.Info
        };

        int duration = 3000;
        string durRaw = ctx.GetParam("duration");
        if (!string.IsNullOrWhiteSpace(durRaw) && int.TryParse(durRaw, out int d) && d > 0)
        {
            duration = d;
        }

        ToastService.Show(message, type, duration);
        r.Outputs["ok"] = true;
        return Task.FromResult(r);
    }
}

/// <summary>
/// 生成二维码：把文本/链接编码为 PNG（依赖 QRCoder）。
/// 用 PngByteQRCode 直接产出 PNG 字节，避免引入 System.Drawing。
/// </summary>
internal sealed class QrCodeModule : IActionModule
{
    public string Type => "QrCode";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string text = ctx.GetParam("text");
        if (string.IsNullOrWhiteSpace(text))
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = "text 为空";
   // 给出明确反馈，避免“点了没反应”却不知原因。
            ctx.Notify?.Invoke("二维码生成失败：请先在步骤参数中填写 text（要编码的文本/链接）");
            return r;
        }

        try
        {
            int px = 10;
            if (int.TryParse(ctx.GetParam("pixelsPerModule"), out int v) && v > 0)
            {
                px = v;
            }

            string dir = Path.Combine(AppDataLocations.BaseDir, "Data", "QrCodes");
            Directory.CreateDirectory(dir);
            string path = ctx.GetParam("path");
            if (string.IsNullOrWhiteSpace(path))
            {
                path = Path.Combine(dir, $"qr_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            }

            byte[] png = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var generator = new QRCodeGenerator();
                using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
                return new PngByteQRCode(data).GetGraphic(px);
            }, ct);
            await File.WriteAllBytesAsync(path, png, ct);
            r.Outputs["path"] = path;
            r.Outputs["ok"] = true;

   // 默认复制到剪贴板（除非 clipboard=false），并给出提示，避免“点了没反应”。
            if (!ctx.GetParam("clipboard").Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                ClipboardImageHelper.SetPngBytes(png);
                ctx.Notify?.Invoke($"二维码已生成并复制到剪贴板：{path}");
            }
            else
            {
                ctx.Notify?.Invoke($"二维码已生成：{path}");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"QrCode 失败：{ex.Message}");
            ctx.Notify?.Invoke($"二维码生成失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>集中注册首批模块与流控元信息。</summary>
internal static class ModuleRegistrar
{
    public static void RegisterAll(IModuleRegistry reg)
    {
   // 1) 元信息（含参数说明、是否容器）先行注册，避免下方 RegisterModule 再建默认占位导致重复。
        foreach (var m in BuildMetas())
        {
            reg.Register(m);
        }

   // 2) 可执行模块实例（引擎据此分发步骤）。
        reg.RegisterModule(new LaunchAppModule());
        reg.RegisterModule(new OpenUrlModule());
        reg.RegisterModule(new SendKeysModule());
        reg.RegisterModule(new SendTextModule());
        reg.RegisterModule(new RunScriptModule());
        reg.RegisterModule(new SetClipboardModule());
        reg.RegisterModule(new GetClipboardTextModule());
        reg.RegisterModule(new GetSelectedTextModule());
        reg.RegisterModule(new ShowMessageModule());
        reg.RegisterModule(new NotifyModule());
        reg.RegisterModule(new ToastModule());
        reg.RegisterModule(new QrCodeModule());

   // 模块库扩展：文件与系统 + 交互/UI
        reg.RegisterModule(new ReadFileModule());
        reg.RegisterModule(new WriteTextFileModule());
        reg.RegisterModule(new FileOperationModule());
        reg.RegisterModule(new CheckPathExistsModule());
        reg.RegisterModule(new GetTempPathModule());
        reg.RegisterModule(new ProgressBarModule());
        reg.RegisterModule(new CustomFormModule());
        reg.RegisterModule(new RunCSharpModule());
        reg.RegisterModule(new RunCSharpExprModule());

   // 模块库扩展：鼠标 / 系统路径 / 前台进程 / 图片Base64 / 文本处理
        reg.RegisterModule(new MouseInputModule());
        reg.RegisterModule(new GetSystemPathModule());
        reg.RegisterModule(new GetActiveProcessInfoModule());
        reg.RegisterModule(new ImageBase64Module());
        reg.RegisterModule(new TextProcessModule());

   // 剪贴板相关：获取剪贴板图片 / 等待剪贴板内容改变
        reg.RegisterModule(new GetClipboardImageModule());
        reg.RegisterModule(new WaitClipboardChangeModule());

   // 模块库扩展：按键操作 / 显示进度条
        reg.RegisterModule(new KeyOperationModule());
        reg.RegisterModule(new ReportProgressModule());

   // 循环鼠标单击（自动点击器）
        reg.RegisterModule(new AutoClickerModule());
    }

   /// <summary>构建全部模块元信息（含参数说明 + 容器标记），供工具箱与属性面板使用。</summary>
    private static IEnumerable<ModuleMeta> BuildMetas()
    {
        yield return new ModuleMeta
        {
            Type = "LaunchApp",
            DisplayName = "启动程序",
            Category = "动作",
            Description = "用 Shell 启动一个程序或文档。",
            Params =
            {
                new ParamSpec { Key = "target", Label = "程序路径/名称", Required = true, Hint = "如 C:\\Windows\\notepad.exe 或 notepad" },
                new ParamSpec { Key = "args", Label = "命令行参数", Hint = "传给程序的参数" },
                new ParamSpec { Key = "workDir", Label = "工作目录", Hint = "可选，如 C:\\Windows；支持 $$= / @变量；留空使用当前目录" },
                new ParamSpec { Key = "wait", Label = "等待结束", Hint = "true 表示等程序退出（可拿到 exitCode）", IsBool = true }
            }
        };

        yield return new ModuleMeta
        {
            Type = "OpenUrl",
            DisplayName = "打开网址",
            Category = "动作",
            Description = "用默认浏览器打开一个 URL。",
            Params =
            {
                new ParamSpec { Key = "url", Label = "网址", Required = true, Hint = "如 https://www.bing.com" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "SendKeys",
            DisplayName = "发送按键",
            Category = "动作",
            Description = "向目标窗口发送按键序列（SendKeys 语法：^=Ctrl，+=Shift，%=Alt，三者不同且可叠加；如 ^c=Ctrl+C 复制、^a=Ctrl+A 全选、%{F4}=Alt+F4）。",
            Params =
            {
                new ParamSpec
                {
                    Key = "text", Label = "按键序列", Required = true,
                    Hint = "修饰键（三者含义不同，可叠加）：\r\n" +
                           "  ^ = Ctrl　　+ = Shift　　% = Alt\r\n" +
                           "示例：^c = Ctrl+C 复制；^a = Ctrl+A 全选；^v = Ctrl+V 粘贴；\r\n" +
                           "　　　+a = Shift+A；^+s = Ctrl+Shift+S；^%{DELETE} = Ctrl+Alt+Delete；\r\n" +
                           "　　　%{F4} = Alt+F4 关闭窗口；%{TAB} = Alt+Tab 切换窗口。\r\n" +
                           "特殊键用花括号：{ENTER} 回车、{TAB}、{ESC}、{BACKSPACE}、{DELETE}、\r\n" +
                           "{F1}–{F12}、{UP}/{DOWN}/{LEFT}/{RIGHT}、{HOME}/{END}、{PGUP}/{PGDN}。\r\n" +
                           "要输入普通文字/中文请改用「输入文本」步骤。"
                }
            }
        };

        yield return new ModuleMeta
        {
            Type = "SendText",
            DisplayName = "输入文本",
            Category = "动作",
            Description = "向目标窗口逐字符输入文本（支持中文）。",
            Params =
            {
                new ParamSpec { Key = "text", Label = "要输入的文本", Required = true, Hint = "如 你好，RotoPad！" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "RunScript",
            DisplayName = "运行脚本",
            Category = "动作",
            Description = "运行 PowerShell / cmd / python 脚本。",
            Params =
            {
                new ParamSpec { Key = "engine", Label = "引擎", Default = "PowerShell", Hint = "PowerShell / cmd / python", Options = new List<string> { "PowerShell", "cmd", "python" } },
                new ParamSpec { Key = "script", Label = "脚本内容", Required = true, Multiline = true, Hint = "示例（cmd）：explorer /select, @path\r\n示例（PowerShell）：Get-Process | Select-Object -First 5\r\n支持 $$= 插值 / @变量" },
                new ParamSpec { Key = "captureOutput", Label = "捕获输出", Hint = "true 时把 stdout/stderr 写入输出变量", IsBool = true }
            }
        };

        yield return new ModuleMeta
        {
            Type = "SetClipboard",
            DisplayName = "写入剪贴板",
            Category = "动作",
            Description = "把文本写入系统剪贴板。",
            Params =
            {
                new ParamSpec { Key = "text", Label = "文本", Required = true, Hint = "支持 $= / $$= / @变量" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "GetClipboardText",
            DisplayName = "读取剪贴板",
            Category = "动作",
            Description = "读取剪贴板文本，输出到变量 text。",
            Params = { }
        };

        yield return new ModuleMeta
        {
            Type = "GetSelectedText",
            DisplayName = "获取选中文本",
            Category = "动作",
            Description = "向目标窗口发 Ctrl+C 再读剪贴板，得到选中内容（输出 text）。",
            Params = { }
        };

        yield return new ModuleMeta
        {
            Type = "ShowMessage",
            DisplayName = "弹出消息框",
            Category = "动作",
            Description = "弹出一个 Windows 消息框。",
            Params =
            {
                new ParamSpec { Key = "message", Label = "消息内容", Required = true, Hint = "支持 $= / $$= / @变量，如 $$=处理完成：{result}" },
                new ParamSpec { Key = "caption", Label = "标题", Default = "RotoPad" },
                new ParamSpec { Key = "buttons", Label = "按钮", Default = "OK", Hint = "OK / OKCancel / YesNo", Options = new List<string> { "OK", "OKCancel", "YesNo" } },
                new ParamSpec { Key = "icon", Label = "图标", Default = "Information", Hint = "Information / Warning / Error / Question", Options = new List<string> { "Information", "Warning", "Error", "Question" } }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Notify",
            DisplayName = "托盘提示",
            Category = "动作",
            Description = "在系统托盘弹出气泡提示（不阻塞）。注意：在组合动作编辑器中点「运行」调试时不会真正弹出托盘气泡，只在底部「运行日志」显示「[提示] …」；保存后在真实触发动作时才会弹出。",
            Params =
            {
                new ParamSpec
                {
                    Key = "message", Label = "提示内容", Required = true,
                    Hint = "支持 $$= 插值，如 计数：{n}。\r\n" +
                           "注意：在组合动作编辑器中点「运行」试运行时不会真正弹出托盘气泡，\r\n" +
                           "只在底部「运行日志」显示「[提示] …」；\r\n" +
                           "保存后由动作真实触发时才会弹出托盘通知。"
                }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Toast",
            DisplayName = "Toast 通知",
            Category = "动作",
            Description = "用 ToastService 弹出非阻塞、自动消失的轻量提示（带类型配色），适合动作执行反馈。",
            Params =
            {
                new ParamSpec { Key = "message", Label = "提示内容", Required = true, Hint = "支持 $$= 插值，如 计数：{n}" },
                new ParamSpec { Key = "type", Label = "类型", Default = "Info", Hint = "Info / Success / Warning / Error", Options = new List<string> { "Info", "Success", "Warning", "Error" } },
                new ParamSpec { Key = "duration", Label = "停留毫秒", Default = "3000", Hint = "提示停留时间，默认 3000" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "QrCode",
            DisplayName = "生成二维码",
            Category = "工具",
            Description = "把文本/链接编码为二维码 PNG（依赖 QRCoder）。",
            Params =
            {
                new ParamSpec { Key = "text", Label = "文本/链接", Required = true, Hint = "要编码的内容，如 https://..." },
                new ParamSpec { Key = "path", Label = "保存路径", Hint = "留空则存到 Data/QrCodes/时间戳.png" },
                new ParamSpec { Key = "pixelsPerModule", Label = "每模块像素", Default = "10", Hint = "数值越大图片越大" },
                new ParamSpec { Key = "clipboard", Label = "复制到剪贴板", Default = "true", Hint = "默认 true（生成后把二维码图片放入剪贴板）；填 false 仅保存文件", IsBool = true }
            }
        };

   // ---------------- 模块库扩展：文件与系统 ----------------

        yield return new ModuleMeta
        {
            Type = "ReadFile",
            DisplayName = "读取文件",
            Category = "文件",
            Description = "读取文本文件内容到变量 content。",
            Params =
            {
                new ParamSpec { Key = "path", Label = "文件路径", Required = true, Hint = "支持 $= / $$= / @变量，如 $$=C:\\Users\\{user}\\Desktop\\a.txt" },
                new ParamSpec { Key = "encoding", Label = "编码", Default = "utf-8", Hint = "如 utf-8 / gbk / ascii" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "WriteTextFile",
            DisplayName = "写入文本文件",
            Category = "文件",
            Description = "把文本写入文件（可追加）。",
            Params =
            {
                new ParamSpec { Key = "path", Label = "文件路径", Required = true, Hint = "支持 $= / $$= / @变量，如 $$=C:\\Users\\{user}\\Desktop\\out.txt" },
                new ParamSpec { Key = "content", Label = "文本内容", Required = true, Hint = "支持 $$= 插值，如 $$=处理完成：{result}" },
                new ParamSpec { Key = "encoding", Label = "编码", Default = "utf-8", Hint = "如 utf-8 / gbk / ascii" },
                new ParamSpec { Key = "append", Label = "追加模式", Default = "false", Hint = "true 时追加到文件末尾", IsBool = true }
            }
        };

        yield return new ModuleMeta
        {
            Type = "FileOperation",
            DisplayName = "文件/目录操作",
            Category = "文件",
            Description = "复制/移动/重命名/删除文件，或创建目录。",
            Params =
            {
                new ParamSpec { Key = "operation", Label = "操作", Required = true, Hint = "copy / move / rename / delete / createdir", Options = new List<string> { "copy", "move", "rename", "delete", "createdir" } },
                new ParamSpec { Key = "source", Label = "源路径", Required = true, Hint = "支持 $$= / @变量，如 $$=D:\\temp\\a.txt" },
                new ParamSpec { Key = "dest", Label = "目标路径", Hint = "copy/move/rename 时必填" },
                new ParamSpec { Key = "overwrite", Label = "覆盖已存在", Default = "true", Hint = "false 时目标已存在会失败", IsBool = true }
            }
        };

        yield return new ModuleMeta
        {
            Type = "CheckPathExists",
            DisplayName = "检查路径是否存在",
            Category = "文件",
            Description = "检查路径是否存在，并区分文件/目录（输出 exists/isFile/isDir）。",
            Params =
            {
                new ParamSpec { Key = "path", Label = "路径", Required = true, Hint = "支持 $$= / @变量；可查文件或目录，如 $$=C:\\Windows\\notepad.exe" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "GetTempPath",
            DisplayName = "获取临时路径",
            Category = "文件",
            Description = "生成一个临时文件路径（不创建文件；留空 extension 返回系统临时文件名）。",
            Params =
            {
                new ParamSpec { Key = "extension", Label = "扩展名", Hint = "如 txt / png（可带或不带点）" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "ProgressBar",
            DisplayName = "显示进度条",
            Category = "工具",
            Description = "弹出一个可逐步更新的进度窗口（非阻塞，循环内可驱动 value）。",
            Params =
            {
                new ParamSpec { Key = "value", Label = "进度值(0-100)", Required = true, Default = "0", Hint = "支持 $= / $$= / @ 变量" },
                new ParamSpec { Key = "title", Label = "标题", Default = "进度" },
                new ParamSpec { Key = "message", Label = "提示文字" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "CustomForm",
            DisplayName = "自定义窗口/表单",
            Category = "交互",
            Description = "弹出一个多字段输入窗口，把各字段值输出到同名变量（并输出 ok）。",
            Params =
            {
                new ParamSpec { Key = "title", Label = "窗口标题", Default = "输入" },
                new ParamSpec
                {
                    Key = "fields",
                    Label = "字段定义(JSON)",
                    Required = true,
                    Multiline = true,
                    Hint = "支持类型 type：text/number/password/multiline/checkbox/dropdown/list/date/file/folder/slider/color。可加 required:true（必填）、number/slider 可加 min/max/step；slider 可加 precision（小数位数，如 2，默认 4）；color 可加 alpha:true 启用透明度（返回 #RRGGBBAA 并出现不透明度滑块）。示例：[{\"name\":\"user\",\"label\":\"用户名\",\"type\":\"text\",\"required\":true},{\"name\":\"age\",\"label\":\"年龄\",\"type\":\"number\",\"min\":\"0\",\"max\":\"120\"},{\"name\":\"score\",\"label\":\"评分\",\"type\":\"slider\",\"min\":\"0\",\"max\":\"10\",\"step\":\"0.5\",\"precision\":\"2\",\"default\":\"7.5\"},{\"name\":\"theme\",\"label\":\"主题色\",\"type\":\"color\",\"default\":\"#FF8800\",\"required\":true},{\"name\":\"overlay\",\"label\":\"半透明色\",\"type\":\"color\",\"alpha\":true,\"default\":\"#FF880080\"},{\"name\":\"tags\",\"label\":\"标签\",\"type\":\"list\"},{\"name\":\"date\",\"label\":\"日期\",\"type\":\"date\"},{\"name\":\"file\",\"label\":\"文件\",\"type\":\"file\"},{\"name\":\"dir\",\"label\":\"目录\",\"type\":\"folder\"},{\"name\":\"city\",\"label\":\"城市\",\"type\":\"dropdown\",\"options\":[\"北京\",\"上海\"]}]"
                },
                new ParamSpec { Key = "submitText", Label = "确定按钮文字", Default = "确定" },
                new ParamSpec { Key = "cancelText", Label = "取消按钮文字", Default = "取消" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "RunCSharp",
            DisplayName = "运行 C# 脚本",
            Category = "工具",
            Description = "用 Roslyn 动态执行 C# 代码（script）。脚本可直接用 Vars(变量表读写)、Notify(弹提示)、Log(写日志)、Result(脚本结果)、Target(目标窗口句柄)、Cancellation(取消令牌)。返回值/Result 写入变量 result。已默认引用并导入 System.Text.Json、System.Net.Http、System.Xml.Linq（脚本可直接用 JsonSerializer、HttpClient、XDocument，无需 #r/using）；返回值/Result 若为非标量对象（List/Dictionary/自定义类等）会自动序列化为 JSON 字符串，便于下游文本消费。另已默认引用 System.Windows.Forms（与当前 .NET 运行时同版本，脚本里 using System.Windows.Forms; 即可用 Form/Dialog/MessageBox 等，无需在 references 填 DLL 路径）。",
            Params =
            {
                new ParamSpec
                {
                    Key = "script",
                    Label = "C# 代码",
                    Required = true,
                    Multiline = true,
                    Language = "csharp",   // 展开编辑时用带语法高亮的代码编辑器
                    Hint = "直接填写 C# 代码，不需要 $= / $$= 前缀；变量用 Vars[\"名称\"] 读写。\r\n示例：\r\nVars[\"sum\"] = (int)(Vars[\"a\"] ?? 0) + (int)(Vars[\"b\"] ?? 0);\r\nNotify(\"算完了：\" + Vars[\"sum\"]);\r\nResult = Vars[\"sum\"];"
                },
                new ParamSpec
                {
                    Key = "references",
                    Label = "引用 DLL（可选）",
                    Multiline = true,
                    Hint = "需要调用外部库时填写：每行或分号分隔一个 DLL 路径（绝对值，或相对 exe 所在目录的相对路径，如 .\\Data\\libs\\abc.dll），如\r\nC:\\\\libs\\\\MyLib.dll\r\n.\\Data\\\\libs\\\\abc.dll\r\n脚本中再用 #r 不需要；也可用 using 引用其命名空间。不存在的路径会跳过并写日志。\r\n注：注册表（using Microsoft.Win32; Registry / RegistryKey）与 WinForms（using System.Windows.Forms; Form/Dialog/MessageBox 等，自动匹配当前 .NET 运行时版本）均已内置默认引用，无需填写路径。"
                }
            }
        };

        yield return new ModuleMeta
        {
            Type = "RunCSharpExpr",
            DisplayName = "C# 表达式(单步)",
            Category = "工具",
            Description = "轻量执行一段 C# 表达式/单行代码（Roslyn），结果写入变量（默认 result）。与「运行 C# 脚本」共享默认引用（System.Text.Json / System.Net.Http / System.Xml.Linq / System.Windows.Forms 等，脚本免 #r；WinForms 写 using System.Windows.Forms; 即可）与 Vars/Notify/Log/Result 全局对象；适合在组合里做单步计算、取当前时间、拼 JSON、一行 Linq 等。expr 可为单表达式（其求值结果即结果）或赋值语句（走变量表）。返回值同样按 RunCSharp 规则规范化（对象序列化为 JSON 字符串）。",
            Params =
            {
                new ParamSpec
                {
                    Key = "expr",
                    Label = "C# 表达式",
                    Required = true,
                    Multiline = true,
                    Language = "csharp",   // 语法高亮
                    Hint = "直接填写 C# 表达式/单行代码，不需要 $= / $$= 前缀；变量用 Vars[\"名称\"] 读写，求值结果即返回值（示例结果见 output 变量）。\r\n示例：\r\nDateTime.Now.ToString(\"HH:mm\")\r\nVars[\"a\"] + Vars[\"b\"]\r\nMath.Sqrt(2)\r\nJsonSerializer.Serialize(new[]{1,2,3})\r\nConvert.ToInt32(Vars[\"n\"] ?? 0) * 2"
                },
                new ParamSpec
                {
                    Key = "output",
                    Label = "结果写入变量",
                    Default = "result",
                    Hint = "结果存入的变量名，默认 result"
                },
                new ParamSpec
                {
                    Key = "references",
                    Label = "引用 DLL（可选）",
                    Multiline = true,
                    Hint = "需要调用外部库时填写，同「运行 C# 脚本」的 references 参数（每行或分号分隔一个 DLL 路径，支持绝对路径或相对 exe 目录的相对路径，如 .\\Data\\libs\\abc.dll）。"
                }
            }
        };

   // ---------------- 模块库扩展 ----------------

        yield return new ModuleMeta
        {
            Type = "MouseInput",
            DisplayName = "鼠标输入",
            Category = "交互",
            Description = "移动鼠标 / 点击 / 滚轮 / 获取位置。坐标用屏幕像素，原点为主屏左上角。",
            Params =
            {
                new ParamSpec { Key = "operation", Label = "操作", Required = true, Default = "getPosition", Hint = "moveBy 移动距离 / moveTo 移动到坐标 / click 点击 / wheel 滚动 / getPosition 获取位置", Options = new List<string> { "moveBy", "moveTo", "click", "wheel", "getPosition" } },
                new ParamSpec { Key = "dx", Label = "水平移动(像素)", Default = "0", Hint = "moveBy 用：向右为正" },
                new ParamSpec { Key = "dy", Label = "垂直移动(像素)", Default = "0", Hint = "moveBy 用：向下为正" },
                new ParamSpec { Key = "x", Label = "目标 X(像素)", Default = "0", Hint = "moveTo 用：屏幕绝对横坐标" },
                new ParamSpec { Key = "y", Label = "目标 Y(像素)", Default = "0", Hint = "moveTo 用：屏幕绝对纵坐标" },
                new ParamSpec { Key = "button", Label = "按键", Default = "left", Hint = "click 用", Options = new List<string> { "left", "right", "middle" } },
                new ParamSpec { Key = "times", Label = "点击次数", Default = "1", Hint = "click 用：1=单击 2=双击" },
                new ParamSpec { Key = "modifiers", Label = "按住修饰键", Default = "none", Hint = "click 用：点击时同时按住 Ctrl/Shift", Options = new List<string> { "none", "ctrl", "shift", "ctrlshift" } },
                new ParamSpec { Key = "delta", Label = "滚轮量(格)", Default = "1", Hint = "wheel 用：正数向上滚，负数向下滚" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "GetSystemPath",
            DisplayName = "获取系统路径",
            Category = "文件",
            Description = "取系统特殊目录（桌面/文档/图片/AppData/ProgramFiles 等）的真实路径，输出到变量 path。",
            Params =
            {
                new ParamSpec { Key = "folder", Label = "目录", Required = true, Default = "Desktop", Hint = "常见特殊目录；也可填 Environment.SpecialFolder 枚举名", Options = new List<string> { "Desktop", "Documents", "Pictures", "Music", "Videos", "Downloads", "AppData", "LocalAppData", "ProgramFiles", "ProgramFilesX86", "System", "SystemX86", "Windows", "StartMenu", "Startup", "Templates", "Fonts", "CommonDocuments", "PublicDesktop", "UserProfile" } }
            }
        };

        yield return new ModuleMeta
        {
            Type = "GetActiveProcessInfo",
            DisplayName = "获取前台进程信息",
            Category = "工具",
            Description = "读取当前前台窗口所属进程的程序路径/进程名/PID（输出 path/processName/pid/success）。",
            Params = { }
        };

        yield return new ModuleMeta
        {
            Type = "ImageBase64",
            DisplayName = "图片/Base64转换",
            Category = "文件",
            Description = "图片与 Base64 互转。encode：输入 imagePath 或 base64，输出 base64/宽度/高度（可选 savePath 另存）。decode：输入 base64，输出 imagePath/宽度/高度（未指定 imagePath 则存到 Data/Images）。",
            Params =
            {
                new ParamSpec { Key = "mode", Label = "模式", Required = true, Default = "encode", Hint = "encode 图片转Base64 / decode Base64转图片", Options = new List<string> { "encode", "decode" } },
                new ParamSpec { Key = "imagePath", Label = "图片路径", Hint = "encode 时作为来源；decode 时作为输出保存位置（均可选）" },
                new ParamSpec { Key = "base64", Label = "Base64 文本", Hint = "encode 时可直接提供 Base64；decode 时必填" },
                new ParamSpec { Key = "savePath", Label = "另存路径", Hint = "encode 时可选：把图片再保存到该文件" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "TextProcess",
            DisplayName = "文本处理",
            Category = "工具",
            Description = "丰富的文本操作：大小写/反转/截取/替换/增减/URL/HTML/Base64/JSON/哈希/中文数字互转/换行处理/补齐等（输出 result）。",
            Params =
            {
                new ParamSpec { Key = "text", Label = "输入文本", Required = true, Multiline = true, Hint = "支持 $= / $$= / @变量" },
                new ParamSpec
                {
                    Key = "operation", Label = "操作", Required = true, Default = "toupper", Hint = "选择要执行的文本处理操作",
                    Options = new List<string>
                    {
                        "toupper", "tolower", "reverse", "trim", "trimstart", "trimend",
                        "substring", "replace", "remove", "insert", "append", "prepend",
                        "urlencode", "urldecode", "htmlencode", "htmldecode",
                        "base64encode", "base64decode", "escapejson", "unescapeunicode", "convertencoding",
                        "removeblanklines", "mergeblanklines", "sortlinesasc", "sortlinesdesc", "reverselines",
                        "totitlecase", "formatjson", "md5", "sha1", "sha256",
                        "padleft", "padright", "expandenvvars",
                        "numbertochinesecapital", "numbertochinesesimple", "chinesetonumber"
                    }
                },
                new ParamSpec { Key = "start", Label = "起始位置", Hint = "substring/remove 用" },
                new ParamSpec { Key = "length", Label = "长度", Hint = "substring/remove 用（留空到末尾）" },
                new ParamSpec { Key = "old", Label = "被替换文本", Hint = "replace 用" },
                new ParamSpec { Key = "newValue", Label = "替换为", Hint = "replace 用" },
                new ParamSpec { Key = "text2", Label = "附加文本", Hint = "insert/append/prepend 用" },
                new ParamSpec { Key = "index", Label = "插入位置", Hint = "insert 用" },
                new ParamSpec { Key = "mode", Label = "模式", Hint = "trim 用：all/start/end", Options = new List<string> { "all", "start", "end" } },
                new ParamSpec { Key = "width", Label = "目标宽度", Hint = "padLeft/padRight 用" },
                new ParamSpec { Key = "padChar", Label = "补齐字符", Default = " ", Hint = "pad 用：单个字符，留空为空格" },
                new ParamSpec { Key = "from", Label = "源编码", Default = "utf-8", Hint = "convertencoding 用" },
                new ParamSpec { Key = "to", Label = "目标编码", Default = "gb2312", Hint = "convertencoding 用" }
            }
        };

   // ---------------- 剪贴板相关 ----------------

        yield return new ModuleMeta
        {
            Type = "GetClipboardImage",
            DisplayName = "获取剪贴板图片",
            Category = "文件",
            Description = "读取剪贴板中的图片，保存为 PNG 并输出路径/Base64/宽高（无图片时 ok=false）。一般用于获取截图。",
            Params =
            {
                new ParamSpec { Key = "savePath", Label = "保存路径", Hint = "可选；留空则存到 Data/Images/clip_时间戳.png" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "WaitClipboardChange",
            DisplayName = "等待剪贴板内容改变",
            Category = "工具",
            Description = "轮询剪贴板直到内容变化或超时（常用于等待截图软件写入剪贴板）。输出 changed/timedOut/format/text。超时且 stopOnTimeout=true 时中止后续步骤。",
            Params =
            {
                new ParamSpec { Key = "timeout", Label = "最长等待(毫秒)", Default = "5000", Hint = "持续检测的最长时间" },
                new ParamSpec { Key = "format", Label = "格式过滤", Default = "any", Hint = "any 任意 / text 文本 / image 图片 / files 文件", Options = new List<string> { "any", "text", "image", "files" } },
                new ParamSpec { Key = "stopOnTimeout", Label = "超时后中止", Default = "true", Hint = "true 表示超时未变化则停止后续步骤", IsBool = true }
            }
        };

   // ---------------- 按键操作 / 显示进度条 ----------------

        yield return new ModuleMeta
        {
            Type = "KeyOperation",
            DisplayName = "按键操作",
            Category = "交互",
            Description = "获取按键状态 / 按下按键 / 抬起按键。输出 isDown(是否按下) / isLocked(是否锁定，仅 CapsLock/NumLock/ScrollLock 有效) / ok。",
            Params =
            {
                new ParamSpec { Key = "operation", Label = "操作类型", Default = "getState", Required = true, Hint = "getState 获取按键状态 / down 按下按键 / up 抬起按键", Options = new List<string> { "getState", "down", "up" } },
                new ParamSpec { Key = "key", Label = "按键名", Required = true, Hint = "如 A / Enter / F1 / Ctrl / 0x41 / 65 / VK_A，由按键名解析器识别" },
                new ParamSpec { Key = "modifiers", Label = "修饰键", Hint = "可选，如 ctrl+shift；按下/抬起时一并处理" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "ReportProgress",
            DisplayName = "显示进度条",
            Category = "交互",
            Description = "创建 / 更新 / 去除进度条。复用进度窗口单例（非阻塞）；show/update 写入百分比与说明，close 关闭窗口。输出 ok。",
            Params =
            {
                new ParamSpec { Key = "operation", Label = "操作类型", Default = "show", Required = true, Hint = "show 创建进度条 / update 更新进度 / close 去除进度条", Options = new List<string> { "show", "update", "close" } },
                new ParamSpec { Key = "value", Label = "百分比(0-100)", Default = "0", Hint = "show/update 时生效，超出范围自动夹取" },
                new ParamSpec { Key = "title", Label = "标题", Default = "进度", Hint = "进度条标题" },
                new ParamSpec { Key = "text", Label = "说明文字", Hint = "可选；也可用 message 别名" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "AutoClicker",
            DisplayName = "循环鼠标单击",
            Category = "交互",
            Description = "在光标当前位置按设定次数与间隔自动单击（自动点击器）。开始执行前先倒计时提示，过程中按 Esc 或 Q 可取消。输出 clicked(实际次数)/cancelled(是否取消)。",
            Params =
            {
                new ParamSpec { Key = "count", Label = "单击次数", Default = "50", Required = true, Hint = "总共单击多少次（默认 50）" },
                new ParamSpec { Key = "interval", Label = "间隔(秒)", Default = "2", Required = true, Hint = "两次单击之间的间隔秒数（默认 2，最小 0.05）" },
                new ParamSpec { Key = "button", Label = "鼠标键", Default = "left", Hint = "left 左键 / right 右键 / middle 中键", Options = new List<string> { "left", "right", "middle" } },
                new ParamSpec { Key = "confirmSeconds", Label = "开始倒计时(秒)", Default = "3", Hint = "执行前倒计时秒数，给用户移动到目标位置的时间（默认 3，设 0 则立即开始）" }
            }
        };

   // ---------------- 流控（引擎内置处理，无实例；仅元信息） ----------------

        yield return new ModuleMeta
        {
            Type = "Assign",
            DisplayName = "赋值",
            Category = "流控",
            Description = "把一个表达式/值赋给变量。",
            Params =
            {
                new ParamSpec { Key = "target", Label = "目标变量", Required = true, Hint = "变量名，可带 @，如 count" },
                new ParamSpec { Key = "value", Label = "值/表达式", Required = true, Hint = "$=@n+1 或 字面量 或 @other" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Comment",
            DisplayName = "注释",
            Category = "流控",
            Description = "仅作说明，不执行。",
            Params =
            {
                new ParamSpec { Key = "text", Label = "注释文本" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Delay",
            DisplayName = "等待",
            Category = "流控",
            Description = "暂停若干毫秒。",
            Params =
            {
                new ParamSpec { Key = "milliseconds", Label = "毫秒", Required = true, Default = "100", Hint = "1000 = 1 秒；支持 $= 表达式，如 $=@delay * 1000" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Group",
            DisplayName = "步骤组",
            Category = "流控",
            IsContainer = true,
            Description = "把若干步骤归入一组（便于折叠/复用逻辑）。"
        };

        yield return new ModuleMeta
        {
            Type = "If",
            DisplayName = "如果",
            Category = "流控",
            IsContainer = true,
            Description = "条件为真时执行子步骤；后接 Else 作为否则分支。",
            Params =
            {
                new ParamSpec { Key = "condition", Label = "条件(裸表达式)", Required = true, Hint = "如 @n > 0、x == \"a\"（不加 $= 前缀）" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Else",
            DisplayName = "否则",
            Category = "流控",
            IsContainer = true,
            Description = "紧跟在 If 之后，作为“条件为假”的分支。"
        };

        yield return new ModuleMeta
        {
            Type = "Each",
            DisplayName = "遍历列表",
            Category = "流控",
            IsContainer = true,
            Description = "遍历列表，逐个绑定到元素变量。",
            Params =
            {
                new ParamSpec { Key = "list", Label = "列表", Required = true, Hint = "@items 或 \"a,b,c\"" },
                new ParamSpec { Key = "itemVar", Label = "元素变量", Default = "item", Hint = "循环体内用 @item 引用当前元素（可改名）" },
                new ParamSpec { Key = "indexVar", Label = "索引变量", Hint = "可选；循环体内用 @index 引用当前序号（从 0 开始）" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Repeat",
            DisplayName = "重复",
            Category = "流控",
            IsContainer = true,
            Description = "按次数或条件循环。",
            Params =
            {
                new ParamSpec { Key = "count", Label = "次数", Hint = "如 10（与 while 二选一）" },
                new ParamSpec { Key = "while", Label = "循环条件(裸表达式)", Hint = "如 @n > 0（与 count 二选一）" }
            }
        };

        yield return new ModuleMeta
        {
            Type = "Break",
            DisplayName = "跳出循环",
            Category = "流控",
            Description = "立即结束最近的循环。"
        };

        yield return new ModuleMeta
        {
            Type = "Continue",
            DisplayName = "跳过本次",
            Category = "流控",
            Description = "跳过本次循环剩余步骤，进入下一轮。"
        };

        yield return new ModuleMeta
        {
            Type = "Stop",
            DisplayName = "停止",
            Category = "流控",
            Description = "立即停止整个组合动作。"
        };
    }
}
