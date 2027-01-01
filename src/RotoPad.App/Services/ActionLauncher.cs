using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using RotoPad.Core.Scripting;
using RotoPad.Core.Text;


namespace RotoPad.App.Services;

/// <summary>
/// 动作执行器（+ ）：
/// - 简单动作：LaunchApp / OpenUrl / RunScript 用 Process 实现；SendKeys / SendText
///   由 KeyboardSimulator 用 SendInput 把真实键盘事件注入系统（详见注释）。
/// - 组合动作（ComboAction）：交给 ComboEngine 执行，引擎负责变量表、流控与模块分发。
/// 调用方在隐藏面板后传入目标窗口句柄（_lastForegroundHwnd）；为 0 时模拟器自行取前台窗口。
/// </summary>
public class ActionLauncher : IActionLauncher
{
    private readonly IModuleRegistry _registry;
    private readonly Action<string>? _notify;
    private readonly IFolderListPresenter? _folderList;
    private readonly ITextListPresenter? _textList;

    private readonly ActionExecutionRuntime _runtime = new();

    public ActionLauncher(IModuleRegistry registry, Action<string>? notify = null,
        IFolderListPresenter? folderListPresenter = null, ITextListPresenter? textListPresenter = null)
    {
        _registry = registry ?? throw new System.ArgumentNullException(nameof(registry));
        _notify = notify;
        _folderList = folderListPresenter;
        _textList = textListPresenter;
    }

    public async Task ExecuteAsync(ActionBase action, IntPtr targetHwnd = default)
    {
        await ExecuteAsync(action, targetHwnd, null);
    }

    public async Task ExecuteAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput)
    {
        await ExecuteAsync(action, targetHwnd, eventOutput, interactive: true);
    }

    public async Task ExecuteAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput, bool interactive)
    {
        await ExecuteAsync(action, targetHwnd, eventOutput, interactive, null);
    }

   /// <summary>
   /// 执行动作。<paramref name="eventOutput"/> 是事件输出（注入组合动作的变量上下文）；
   /// <paramref name="params"/> 是自动运行 / 事件触发里填的「运行参数」（事件触发已做 {输出参数} 插值）：
   /// 组合动作里以变量 <c>params</c> 引用，「启动程序」类型的简单动作把它追加为命令行参数。
   /// </summary>
    public async Task ExecuteAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput, bool interactive, string? @params)
    {
        if (action is null)
        {
            return;
        }

   // 同一动作不重入：上一次还没跑完就又被触发（热键按住时的自动重复、事件风暴、定时与手动叠加）时忽略本次，
   // 否则两个执行会同时往同一个窗口发按键、互相覆盖剪贴板快照。
        if (!_runtime.TryBegin(action.Id, out var cts))
        {
            Logger.Warn($"动作「{action.Name}」正在执行中，忽略本次触发");
            return;
        }

        try
        {
            await ExecuteCoreAsync(action, targetHwnd, eventOutput, interactive, @params, cts.Token);
        }
        finally
        {
            _runtime.End(action.Id, cts);
        }
    }

   /// <summary>
   /// 紧急停止：取消所有正在执行的动作，返回被取消的数量。
   /// 组合动作会在下一个取消检查点停下（每一步入口、每一轮循环、Delay），
   /// 正在等待的脚本子进程会被结束；当前没有动作在执行时返回 0。
   /// </summary>
    public int CancelAll()
    {
        return _runtime.CancelAll();
    }

    private async Task ExecuteCoreAsync(ActionBase action, IntPtr targetHwnd,
        IReadOnlyDictionary<string, object?>? eventOutput, bool interactive, string? @params, CancellationToken ct)
    {
        if (action is SimpleAction sa)
        {
            await ExecuteSimpleAsync(sa, targetHwnd, interactive, @params, ct);
            return;
        }

        if (action is ComboAction combo)
        {
            await ExecuteComboAsync(combo, targetHwnd, eventOutput, @params, ct);
            return;
        }

        if (action is TextAction ta)
        {
            await ExecuteTextAsync(ta, targetHwnd);
            return;
        }

        Logger.Warn($"未知动作类型：{action.GetType().Name}（{action.Name}）");
    }

    private async Task ExecuteComboAsync(ComboAction combo, IntPtr targetHwnd,
        IReadOnlyDictionary<string, object?>? eventOutput, string? @params, CancellationToken ct)
    {
        try
        {
            Logger.Info($"执行组合动作「{combo.Name}」（{combo.Steps.Count} 个顶层步骤）");
            var engine = new ComboEngine(_registry);
            var ctx = new StepContext
            {
                TargetHwnd = targetHwnd,
                Notify = _notify,
                Cancellation = ct
            };
   // 「运行参数」以变量 params 供步骤引用（{params} / @params）；没填时是空串，引用不会悬空
            ctx.Variables["params"] = @params ?? string.Empty;
   // 注入事件输出变量到动作变量上下文，使 {text} {format} {processName} 等引用可解析。
            if (eventOutput is not null)
            {
                foreach (var kv in eventOutput)
                {
                    ctx.Variables[kv.Key] = kv.Value;
                }
            }
            await engine.ExecuteAsync(combo, ctx, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
   // 紧急停止不是执行失败，不弹错误提示
            Logger.Info($"组合动作「{combo.Name}」已取消");
        }
        catch (System.Exception ex)
        {
            Logger.Error(ex, $"执行组合动作「{combo.Name}」失败");
            ToastService.Show($"执行「{combo.Name}」失败：{ex.Message}", ToastType.Error, 4500);
        }
    }

    private async Task ExecuteSimpleAsync(SimpleAction sa, IntPtr targetHwnd, bool interactive, string? @params, CancellationToken ct)
    {
        var d = sa.Simple;
        try
        {
   // 文件夹/文件列表动作先弹选择浮层，选中后再打开
            if (d.Type == SimpleActionType.OpenFolderList)
            {
                await OpenFolderListAsync(sa, interactive);
                return;
            }

            switch (d.Type)
            {
                case SimpleActionType.LaunchApp:
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = d.Exe,
   // 「运行参数」对启动程序就是命令行参数：接在原有参数之后
                        Arguments = ScriptArgs.AppendArgs(d.Args, @params),
                        WorkingDirectory = d.WorkDir,
                        UseShellExecute = true
                    });
                    break;
                case SimpleActionType.OpenUrl:
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = d.Url,
                        UseShellExecute = true
                    });
                    break;
                case SimpleActionType.RunScript:
                    await RunScriptAsync(sa.Name, d, ct);
                    break;
                case SimpleActionType.SendKeys:
                    Logger.Info($"发送按键：{d.Text} -> 目标窗口 {(int)targetHwnd}");
                    if (!KeyboardSimulator.SendKeys(targetHwnd, d.Text))
                    {
                        throw new InvalidOperationException("发送按键失败（目标窗口可能权限更高或前台切换失败）");
                    }
                    break;
                case SimpleActionType.SendText:
   // 多项文本列表先弹浮层选择（只有一项时直接输入，行为与旧版一致）
                    await SendTextListAsync(sa, targetHwnd, interactive);
                    break;
            }
        }
        catch (System.Exception ex)
        {
            Logger.Error(ex, $"执行简单动作「{sa.Name}」失败");
            ToastService.Show($"执行「{sa.Name}」失败：{ex.Message}", ToastType.Error, 4500);
        }
    }

   /// <summary>
   /// 文本列表（原名「输入文本」）：多项文本先弹浮层选择，选中项（或全部）合并后一次输入。
   /// 只有一项时不弹浮层，直接输入 —— 与的单条文本行为完全一致。
   /// </summary>
    private async Task SendTextListAsync(SimpleAction sa, IntPtr targetHwnd, bool interactive)
    {
        var items = TextListResolver.EffectiveItems(sa.Simple);
        if (items.Count == 0)
        {
            ToastService.Show($"「{sa.Name}」没有可输入的文本", ToastType.Warning, 3000);
            Logger.Warn($"文本列表动作「{sa.Name}」的列表为空");
            return;
        }

        IReadOnlyList<TextListItem> targets = items;

        if (items.Count > 1 && interactive)
        {
            if (_textList is null)
            {
                Logger.Warn("文本列表动作被触发，但未注入列表宿主（ITextListPresenter），已回退为输入全部文本");
            }
            else
            {
                var pick = await _textList.PickAsync(new TextListRequest
                {
                    ActionName = sa.Name,
                    Items = items,
                    Interactive = true
                });

                if (!pick.Picked)
                {
                    return;
                }

                targets = pick.All
                    ? items
                    : pick.Indices
                        .Where(i => i >= 0 && i < items.Count)
                        .Distinct()
                        .Select(i => items[i])
                        .ToList();

                if (targets.Count == 0)
                {
                    return;
                }
            }
        }

   // 修订：多条文本合并成一个字符串、**一次**注入调用（条间用换行分隔），
   // 而不是逐条调用 —— 省掉每次调用的前台窗口检查与 IPC 往返，多选输入也天然是「每条一行」。
        string payload = targets.Count == 1
            ? targets[0].Text ?? string.Empty
            : string.Join("\r\n", targets.Select(t => (t.Text ?? string.Empty).TrimEnd('\r', '\n')));

        var inputMode = sa.Simple.TextList?.InputMode ?? TextInputMode.Auto;
        bool paste = TextInputPolicy.ShouldPaste(inputMode, payload);

        Logger.Info($"发送文本（{targets.Count} 条合并，{payload.Length} 字，方式={(paste ? "剪贴板粘贴" : "逐字键入")}）"
                    + $" -> 目标窗口 {(int)targetHwnd}");

   // 列表浮层关闭后前台可能停在浮层 / 悬浮按钮 / 主程序上，
   // 只靠 SendText 内部的 30ms 兜底不够 —— 先显式把目标窗口拉回前台并等焦点落定，
   // 否则会出现「前几个字符丢失」或「完全没输入」。
        if (targetHwnd != IntPtr.Zero)
        {
            bool focused = FocusHelper.TrySetForeground(targetHwnd);
            if (!focused)
            {
                Logger.Warn($"发送文本前未能把目标窗口置前（{(int)targetHwnd}），将依赖直发");
            }

            await System.Threading.Tasks.Task.Delay(60);
        }

   // 长文本走「写剪贴板 → Ctrl+V → 还原」，与长度无关（约 200~400ms）；
   // 短文本仍逐字键入，避免为几个字去动用户剪贴板。
        await InjectTextAsync(targetHwnd, payload, inputMode);

        ToastService.Show(
            targets.Count == 1
                ? $"已插入文本：{sa.Name}" + (paste ? "（粘贴）" : string.Empty)
                : $"已插入 {targets.Count} 条文本：{sa.Name}" + (paste ? "（粘贴）" : string.Empty),
            ToastType.Success,
            1800);
    }

   /// <summary>
   /// 文件夹/文件列表：先由宿主弹列表，选中后再按配置的文件管理器打开。
   /// 非交互入口（interactive=false）不弹浮层，由 Presenter 按 AutoRunIndex 直接返回目标或跳过。
   /// </summary>
    private async Task OpenFolderListAsync(SimpleAction sa, bool interactive)
    {
        if (_folderList is null)
        {
            Logger.Warn("文件夹列表动作被触发，但未注入列表宿主（IFolderListPresenter）");
            ToastService.Show("文件夹列表功能未初始化", ToastType.Error, 3000);
            return;
        }

        var def = sa.Simple.FolderList ?? new FolderListDef();
        var profile = _folderList.GetEffectiveFileManager(def.FileManager);

        var request = new FolderListRequest
        {
            ActionName = sa.Name,
            Definition = def,
            FileManager = def.FileManager,
            Interactive = interactive
        };

        var pick = await _folderList.PickAsync(request);

   // 一键打开所有文件夹 / 文件：浮层只回传意图，启动统一走 FileManagerLauncher
        if (pick.Bulk != BulkOpenKind.None)
        {
            OpenAll(def, profile, pick.Bulk);
            return;
        }

        if (!pick.Picked || string.IsNullOrWhiteSpace(pick.Path))
        {
            return;
        }

        var result = FileManagerLauncher.Open(pick.Path, profile, pick.Reveal);

        if (!result.Success)
        {
            Logger.Warn($"文件夹列表：打开「{pick.Path}」失败：{result.Error}");
            ToastService.Show(result.Error ?? "打开路径失败", ToastType.Error, 4000);
            return;
        }

        if (result.FellBack)
        {
            Logger.Warn($"文件夹列表：{result.Error}（已回退资源管理器）");
            ToastService.Show(result.Error ?? "已回退到资源管理器", ToastType.Warning, 3500);
        }

        Logger.Info($"文件夹列表：{(pick.Reveal ? "定位" : "打开")}「{pick.Path}」 via {result.Executable}");
    }

   /// <summary>
   /// 一键打开列表里所有文件夹（按配置的文件管理器）或所有文件（系统关联程序）。
   /// 失效路径与非同类条目跳过。
   /// 文件夹支持预留的「批量参数模板」——自定义文件管理器可按需配置（`--tabs {paths}` 仅为预留示例），
   /// 开启后把所有路径合并成**一次**进程启动；未配置模板时默认逐个打开。文件始终逐个交给系统关联程序。
   /// </summary>
    private static void OpenAll(FolderListDef def, FileManagerProfile profile, BulkOpenKind kind)
    {
        var targets = FolderListResolver.SelectForBulk(FolderListResolver.Resolve(def), kind);
        string label = kind == BulkOpenKind.Folders ? "文件夹" : "文件";

        if (targets.Count == 0)
        {
            ToastService.Show($"列表里没有可打开的{label}", ToastType.Warning, 3000);
            return;
        }

   // 文件夹：交给文件管理器，可能合并成一次启动
        if (kind == BulkOpenKind.Folders)
        {
            var bulk = FileManagerLauncher.OpenMany(targets.Select(t => t.Path).ToList(), profile);

            if (bulk.FellBack)
            {
                Logger.Warn($"文件夹列表：{bulk.Error}（已回退资源管理器）");
                ToastService.Show(bulk.Error ?? "已回退到资源管理器", ToastType.Warning, 3500);
            }

            if (bulk.Success && bulk.Opened == bulk.Total)
            {
                Logger.Info(bulk.Combined
                    ? $"文件夹列表：一键打开 {bulk.Opened} 个文件夹（合并为一次启动：{bulk.Executable}）"
                    : $"文件夹列表：一键打开 {bulk.Opened} 个文件夹");
                ToastService.Show(
                    bulk.Combined ? $"已一次打开 {bulk.Opened} 个文件夹" : $"已打开 {bulk.Opened} 个文件夹",
                    ToastType.Success,
                    2500);
                return;
            }

            Logger.Warn($"文件夹列表：一键打开文件夹 {bulk.Opened}/{bulk.Total} 成功，首个错误：{bulk.Error}");
            ToastService.Show(
                $"已打开 {bulk.Opened}/{bulk.Total} 个文件夹"
                + (string.IsNullOrEmpty(bulk.Error) ? string.Empty : $"：{bulk.Error}"),
                ToastType.Warning,
                4000);
            return;
        }

   // 文件：系统关联程序一次只能开一个，逐个启动
        int ok = 0;
        string? firstError = null;

        foreach (var item in targets)
        {
            var result = FileManagerLauncher.Open(item.Path, profile, reveal: false);
            if (result.Success)
            {
                ok++;
            }
            else
            {
                firstError ??= result.Error;
            }
        }

        if (ok == targets.Count)
        {
            Logger.Info($"文件夹列表：一键打开 {ok} 个{label}");
            ToastService.Show($"已打开 {ok} 个{label}", ToastType.Success, 2500);
            return;
        }

        Logger.Warn($"文件夹列表：一键打开{label} {ok}/{targets.Count} 成功，首个错误：{firstError}");
        ToastService.Show(
            $"已打开 {ok}/{targets.Count} 个{label}" + (string.IsNullOrEmpty(firstError) ? string.Empty : $"：{firstError}"),
            ToastType.Warning,
            4000);
    }

   /// <summary>执行文本动作：展开变量后，逐字符键入或通过剪贴板粘贴到目标窗口。</summary>
    private async Task ExecuteTextAsync(TextAction ta, IntPtr targetHwnd)
    {
        string expanded = TextTemplateExpander.Expand(ta.Text?.Content);
        bool viaClipboard = ta.Text?.SendViaClipboard ?? false;
        bool ok = true;
        try
        {
   // 粘贴 / 键入统一走 InjectTextAsync（剪贴板快照会连图片、文件列表一起还原）
            await InjectTextAsync(targetHwnd, expanded,
                viaClipboard ? TextInputMode.Paste : TextInputMode.Type);

            if (ta.Text?.AppendEnter ?? false)
            {
                if (!KeyboardSimulator.SendKeys(targetHwnd, "{ENTER}"))
                {
                    throw new InvalidOperationException("发送回车失败（目标窗口可能权限更高或前台切换失败）");
                }
            }
        }
        catch (System.Exception ex)
        {
            ok = false;
            Logger.Error(ex, $"执行文本动作「{ta.Name}」失败");
            ToastService.Show($"执行文本动作「{ta.Name}」失败：{ex.Message}", ToastType.Error, 4500);
        }

        if (ok)
        {
   // 文本注入本身是静默操作，给一条轻量成功提示提升可见性（短驻留、不抢焦点）。
            ToastService.Show($"已插入文本：{ta.Name}", ToastType.Success, 1800);
        }

        await System.Threading.Tasks.Task.CompletedTask;
    }

   /// <summary>
   /// 把一段文本注入目标窗口：按 <see cref="TextInputPolicy"/> 选「逐字键入」或「剪贴板粘贴」。
   ///
   /// 粘贴流程：快照原剪贴板 → 写入文本 → Ctrl+V → 等目标读走 → 还原原剪贴板。
   /// ★ 必须等目标真正读完再还原：SendInput 只是把 Ctrl+V 排进目标队列，
   ///   立刻还原会让目标粘出旧内容（踩过的 bug）。
   /// 写入剪贴板始终失败（被剪贴板管理器长期锁定）时回退逐字键入，保证仍有正确输出。
   /// </summary>
   /// <returns>实际使用的方式：paste / type（仅用于日志）。</returns>
    private static async Task<string> InjectTextAsync(IntPtr targetHwnd, string payload, TextInputMode mode)
    {
        if (TextInputPolicy.ShouldPaste(mode, payload))
        {
            var snapshot = ClipboardSnapshot.Capture();
            if (ClipboardSnapshot.TrySetText(payload))
            {
   // 无论发送按键这一步是否抛异常，都要把用户的剪贴板还原回去：
   // 否则载荷留在剪贴板里、原内容丢失（此前还原不在 finally 里，异常一出来就跳过了）。
                try
                {
                    if (!KeyboardSimulator.SendKeys(targetHwnd, "^v"))
                    {
                        throw new InvalidOperationException("粘贴按键注入失败（Ctrl+V 未送达目标窗口）");
                    }

                    await System.Threading.Tasks.Task.Delay(TextInputPolicy.PasteSettleDelayMs(payload.Length));
                }
                finally
                {
                    RestoreClipboardAfterPaste(snapshot);
                }

                return "paste";
            }

            Logger.Warn("剪贴板写入失败，回退为逐字符键入");
        }

   // SendText 是逐字符 SendInput + 10ms 间隔的同步阻塞调用，放到后台线程避免冻结 UI
   // （面板 / 悬浮按钮 / 钩子都在 UI 线程上，长文本会把它们卡住）。
        await System.Threading.Tasks.Task.Run(() =>
        {
            if (!KeyboardSimulator.SendText(targetHwnd, payload))
            {
                throw new InvalidOperationException("文本注入失败（目标窗口可能权限更高或前台切换失败）");
            }
        });
        return "type";
    }

   /// <summary>粘贴完成后把快照还原回剪贴板；拿不到快照时只能清空，至少不把我们的文本留下。</summary>
    private static void RestoreClipboardAfterPaste(ClipboardSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            Logger.Warn("未能快照原剪贴板，粘贴后已清空剪贴板");
            ClipboardSelfWrite.Mark();
            System.Windows.Clipboard.Clear();
        }
        else
        {
            snapshot.Restore();
        }
    }

    /// <summary>
    /// 执行简单脚本动作并把脚本生命周期留在当前动作的 await/取消作用域内。
    /// 捕获输出分支直接 await 进程；非捕获分支也 await 到进程退出，
    /// 这样紧急停止和同一动作的重入保护不会在脚本仍在运行时提前失效。
    /// </summary>
    private async Task RunScriptAsync(string name, SimpleActionDef d, CancellationToken ct)
    {
        string? cmdTempFile = null;
        ProcessStartInfo psi;
        if (string.Equals(d.Engine, "python", StringComparison.OrdinalIgnoreCase))
        {
            // 解释器选择与 Store 别名可用性验证统一由 ScriptArgs 完成，不可用时直接抛友好中文提示。
            psi = await ScriptArgs.BuildPythonStartInfoAsync(d.Script, ct: ct);
        }
        else
        {
            psi = (d.Engine?.ToLowerInvariant() ?? string.Empty) switch
            {
   // cmd：单行走 BuildCmdArgs（以引号开头的脚本会被 cmd /c 剥掉首尾引号，详见 ScriptArgs 注释）；
   // 多行走临时 .bat（cmd /c 只执行命令串第一行，后续行被静默丢弃，详见 BuildCmdStartInfo 注释）。
                "cmd" => ScriptArgs.BuildCmdStartInfo(d.Script, out cmdTempFile),
   // 改用 -EncodedCommand，避免脚本里的双引号被命令行解析器吃掉
   //（详见 RotoPad.Core.Scripting.ScriptArgs 的注释）。
                _ => new ProcessStartInfo("powershell.exe", ScriptArgs.BuildPowerShellArgs(d.Script))
            };
        }

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;

        try
        {
            if (d.CaptureOutput)
            {
                try
                {
                    if (cmdTempFile is not null)
                    {
                        // 多行 cmd 的 .bat 内已切到 UTF-8；重定向输出也按 UTF-8 解码。
                        ScriptArgs.ConfigureCmdUtf8Output(psi);
                    }
                    var run = await ScriptProcessRunner.RunAsync(
                        psi, ct, () => ScriptArgs.DeleteTempFile(cmdTempFile));
                    string msg = string.IsNullOrWhiteSpace(run.StdOut)
                        ? $"(无输出，退出码 {run.ExitCode})"
                        : run.StdOut;
                    if (!string.IsNullOrWhiteSpace(run.StdErr))
                    {
                        msg += "\n\n错误:\n" + run.StdErr;
                    }

                    Logger.Info($"运行脚本「{name}」完成，退出码 {run.ExitCode}（输出 {run.StdOut.Length} 字符）");
   // 弹窗必须回到 UI 线程（后台线程不能直接 MessageBox.Show）
   // 注：Application 在 WPF/WinForms 下同名，必须全限定（CS0104）。
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => AppMessageBox.Show(msg, name));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    Logger.Info($"运行脚本「{name}」已取消");
                }

                return;
            }

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                throw new InvalidOperationException("无法启动脚本进程：" + psi.FileName);
            }

            using var cancelRegistration = ct.Register(() =>
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 进程已经退出或权限不足：忽略，WaitForExitAsync 会处理实际终止。
                }
            });

            try
            {
                await proc.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Logger.Info($"运行脚本「{name}」已取消");
                // Kill 已提交但进程仍可能在退出；删除 .bat 前短暂等真实退出（或最多 5 秒兜底）。
                try
                {
                    await proc.WaitForExitAsync(CancellationToken.None)
                        .WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch
                {
                    // 超时/已释放：finally 仍会尝试删除临时文件。
                }
            }
        }
        finally
        {
            ScriptArgs.DeleteTempFile(cmdTempFile);
        }
    }
}
