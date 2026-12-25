using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Modules;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// App 层关键生命周期回归：测试工程现在引用真实 App 程序集，确保这些缺陷不依赖人工探针。
/// 不创建窗口、不读写真实用户 Data：启动、取消和编辑回滚都用替身/临时进程。
/// </summary>
public static class AppRegressionTests
{
    public static async Task Run()
    {
        Console.WriteLine("App 生命周期回归:");
        await TestAutoRunColdStartVsHotReload();
        await TestDelayedAutoRunCancellation();
        await TestEditorSaveRollback();
        await TestSimpleRunScriptCancellation();
        await TestFileModulesAndRoslynCancel();
        await TestQrCodeModule();
        await TestPersistenceCoordinator();
        await TestEngineTraceScopeIsolation();
        TestActionExecutionRuntime();
        await TestEditorSessionProtocol();
    }

    private static async Task TestAutoRunColdStartVsHotReload()
    {
        int runs = 0;
        var task = new AutoRunTask
        {
            Id = "startup-regression",
            Kind = AutoRunKind.Startup,
            ActionRef = "target",
            Enabled = true,
            OnlyOncePerBoot = false
        };
        SimpleAction Resolve(string _) => new() { Id = "target", Name = "target" };
        Task Execute(string _, string? __, IReadOnlyDictionary<string, object?>? ___)
        {
            runs++;
            return Task.CompletedTask;
        };

        var cold = new AutoRunEngine(new[] { task }, Resolve, Execute);
        cold.Start(runStartupTasks: true);
        await Task.Delay(200);
        cold.Dispose();
        EngineSmokeTests.AssertEq("自动运行：冷启动执行一次 Startup 任务", runs, 1);

        var hot = new AutoRunEngine(new[] { task }, Resolve, Execute);
        hot.Start(runStartupTasks: false);
        await Task.Delay(200);
        hot.Dispose();
        EngineSmokeTests.AssertEq("自动运行：配置热重载不重跑 Startup 任务", runs, 1);
    }

    private static async Task TestDelayedAutoRunCancellation()
    {
        int runs = 0;
        var task = new AutoRunTask
        {
            Id = "delayed-regression",
            Kind = AutoRunKind.Startup,
            ActionRef = "target",
            Enabled = true,
            DelaySeconds = 1
        };
        var engine = new AutoRunEngine(
            new[] { task },
            _ => new SimpleAction { Id = "target", Name = "target" },
            (_, __, ___) => { runs++; return Task.CompletedTask; });

        engine.Start(runStartupTasks: true);
        await Task.Delay(150);
        engine.Dispose();
        await Task.Delay(1200);
        EngineSmokeTests.AssertEq("自动运行：Dispose 会取消已排程的延时任务", runs, 0);
    }

    private static async Task TestEditorSaveRollback()
    {
        var simple = new SimpleAction { Id = "s1", Name = "old-simple" };
        var svm = new SimpleActionEditorViewModel(simple) { PersistAsync = () => Task.FromResult(false) };
        svm.Name = "new-simple";
        bool sok = await svm.SaveAsync();
        EngineSmokeTests.Assert("简单编辑器：保存失败回滚原动作", !sok && simple.Name == "old-simple" && !svm.WasSaved);

        var text = new TextAction { Id = "t1", Name = "old-text" };
        var tvm = new TextActionEditorViewModel(text) { PersistAsync = () => Task.FromResult(false) };
        tvm.Name = "new-text";
        tvm.Content = "changed";
        bool tok = await tvm.SaveAsync();
        EngineSmokeTests.Assert("文本编辑器：保存失败回滚原动作",
            !tok && text.Name == "old-text" && text.Text.Content == "");

        var combo = new ComboAction { Id = "c1", Name = "old-combo" };
        combo.Steps.Add(new Step { Module = "Assign", Params = new() { ["target"] = "x", ["value"] = "1" } });
        var page = new ActionPage();
        page.Actions.Add(combo);
        var cvm = new ComboEditorViewModel(page, combo, new ModuleRegistry())
        {
            PersistAsync = () => Task.FromResult(false)
        };
        cvm.Name = "new-combo";
        cvm.SaveCommand.Execute(null);
        await Task.Delay(200);
        EngineSmokeTests.Assert("组合编辑器：保存失败回滚原动作",
            combo.Name == "old-combo" && !cvm.WasSaved);
    }

    private static async Task TestSimpleRunScriptCancellation()
    {
        var launcher = new ActionLauncher(new ModuleRegistry());
        var action = new SimpleAction
        {
            Id = "script-regression",
            Name = "script-regression",
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.RunScript,
                Engine = "cmd",
                Script = "ping -n 8 127.0.0.1 > nul",
                CaptureOutput = true
            }
        };

        var sw = Stopwatch.StartNew();
        Task run = launcher.ExecuteAsync(action);
        await Task.Delay(300);
        EngineSmokeTests.Assert("简单脚本：脚本结束前 ExecuteAsync 尚未返回", !run.IsCompleted);
        int cancelled = launcher.CancelAll();
        EngineSmokeTests.AssertEq("简单脚本：CancelAll 能取消当前脚本", cancelled, 1);
        await run;
        EngineSmokeTests.Assert("简单脚本：取消后及时结束", sw.ElapsedMilliseconds < 3000,
            $"elapsed={sw.ElapsedMilliseconds}ms");
    }

    private static async Task TestFileModulesAndRoslynCancel()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-file-reg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string source = Path.Combine(dir, "source.txt");
            string dest = Path.Combine(dir, "dest.txt");
            var writeCtx = new StepContext
            {
                Params = new Dictionary<string, object?> { ["path"] = source, ["content"] = "hello-file" }
            };
            var write = await new WriteTextFileModule().ExecuteAsync(writeCtx, CancellationToken.None);
            EngineSmokeTests.Assert("文件模块：WriteTextFile 返回 ok", write.Outputs.TryGetValue("ok", out var wrote) && wrote is true);

            var readCtx = new StepContext
            {
                Params = new Dictionary<string, object?> { ["path"] = source, ["encoding"] = "utf-8" }
            };
            var read = await new ReadFileModule().ExecuteAsync(readCtx, CancellationToken.None);
            EngineSmokeTests.Assert("文件模块：ReadFile 读回内容",
                read.Outputs.TryGetValue("content", out var content) && (string?)content == "hello-file");

            var copyCtx = new StepContext
            {
                Params = new Dictionary<string, object?>
                {
                    ["operation"] = "copy", ["source"] = source, ["dest"] = dest, ["overwrite"] = "true"
                }
            };
            var copied = await new FileOperationModule().ExecuteAsync(copyCtx, CancellationToken.None);
            EngineSmokeTests.Assert("文件模块：FileOperation(copy) 成功",
                copied.Outputs.TryGetValue("ok", out var copyOk) && copyOk is true && File.Exists(dest));

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            bool canceled = false;
            try
            {
                await RoslynScriptHelper.EvaluateAsync("1 + 1", new Dictionary<string, object?>(),
                    null, null, IntPtr.Zero, null, cts.Token);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            EngineSmokeTests.Assert("C# 脚本：已取消令牌在求值入口被尊重", canceled);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录清理 */ }
        }
    }

    private static async Task TestPersistenceCoordinator()
    {
        var coordinator = new RotoPad.App.Services.PersistenceCoordinator();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = coordinator.Track(gate.Task);
        bool timedOut = !await coordinator.WaitForTrackedAsync(TimeSpan.FromMilliseconds(100));
        gate.SetResult(true);
        bool drained = await coordinator.WaitForTrackedAsync(TimeSpan.FromSeconds(1));
        EngineSmokeTests.Assert("持久化协调器：超时返回 false", timedOut);
        EngineSmokeTests.Assert("持久化协调器：任务完成后排空成功", drained);

        var faulted = Task.FromException(new InvalidOperationException("save failed"));
        _ = coordinator.Track(faulted);
        bool faultedDrained = await coordinator.WaitForTrackedAsync(TimeSpan.FromSeconds(1));
        EngineSmokeTests.Assert("持久化协调器：异常任务已结束即算排空，不重复抛出", faultedDrained);
    }

    private static async Task TestQrCodeModule()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-qr-reg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "qr.png");
            var ctx = new StepContext
            {
                Params = new Dictionary<string, object?>
                {
                    ["text"] = "https://example.test/rotopad",
                    ["pixelsPerModule"] = "4",
                    ["path"] = path,
                    ["clipboard"] = "false"
                }
            };
            var result = await new RotoPad.App.Modules.QrCodeModule().ExecuteAsync(ctx, CancellationToken.None);
            EngineSmokeTests.Assert("QrCode：后台生成并写盘",
                result.Outputs.TryGetValue("ok", out var ok) && ok is true
                && File.Exists(path) && new FileInfo(path).Length > 0);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    private static async Task TestEngineTraceScopeIsolation()
    {
        var baseline = new List<string>();
        var scoped = new List<string>();
        var oldSink = EngineTrace.Sink;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstLogged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            EngineTrace.Sink = baseline.Add;
            Task scopedRun = Task.Run(async () =>
            {
                using var _ = EngineTrace.PushScope(scoped.Add);
                EngineTrace.Log("scoped-1");
                firstLogged.TrySetResult(true);
                await gate.Task;
                EngineTrace.Log("scoped-2");
            });
            await firstLogged.Task;
            EngineTrace.Log("baseline-1");
            gate.SetResult(true);
            await scopedRun;
            EngineTrace.Log("baseline-2");

            EngineSmokeTests.Assert("EngineTrace：调试作用域内日志只进自己的 sink",
                scoped.Count == 2 && scoped[0] == "scoped-1" && scoped[1] == "scoped-2",
                string.Join("|", scoped));
            EngineSmokeTests.Assert("EngineTrace：并发基础 sink 不被调试作用域污染",
                baseline.Contains("baseline-1") && baseline.Contains("baseline-2")
                && baseline.TrueForAll(x => !x.StartsWith("scoped-", StringComparison.Ordinal)));
        }
        finally
        {
            EngineTrace.Sink = oldSink;
        }
    }

    private static void TestActionExecutionRuntime()
    {
        var runtime = new ActionExecutionRuntime();
        bool first = runtime.TryBegin("action-a", out var ctsA);
        bool second = runtime.TryBegin("action-a", out _);
        bool other = runtime.TryBegin("action-b", out var ctsB);
        int cancelled = runtime.CancelAll();
        EngineSmokeTests.Assert("执行运行时：同一动作不可重入、不同动作可并行",
            first && !second && other);
        EngineSmokeTests.Assert("执行运行时：CancelAll 取消全部在途且返回数量",
            cancelled == 2 && ctsA.IsCancellationRequested && ctsB.IsCancellationRequested);
        runtime.End("action-a", ctsA);
        runtime.End("action-b", ctsB);
        bool again = runtime.TryBegin("action-a", out var ctsAgain);
        runtime.End("action-a", ctsAgain);
        EngineSmokeTests.Assert("执行运行时：End 后可再次进入", again);
    }

    private static async Task TestEditorSessionProtocol()
    {
        int rolledBack = 0;
        var failed = await RotoPad.App.Services.EditorSession.SaveAsync(
            () => { },
            () => throw new InvalidOperationException("disk full"),
            () => rolledBack++);
        EngineSmokeTests.Assert("EditorSession：持久化异常返回失败并回滚",
            !failed.Saved && failed.Error is InvalidOperationException && rolledBack == 1);

        int rollbackOnFalse = 0;
        var rejected = await RotoPad.App.Services.EditorSession.SaveAsync(
            () => { },
            () => Task.FromResult(false),
            () => rollbackOnFalse++);
        EngineSmokeTests.Assert("EditorSession：持久化返回 false 同样回滚",
            !rejected.Saved && rejected.Error is null && rollbackOnFalse == 1);
    }
}
