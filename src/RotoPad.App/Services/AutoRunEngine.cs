using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.App.Services;

/// <summary>
/// 自动运行引擎（设计文档 §11.6）：
/// - 启动后运行（Startup）：UI 就绪后延时执行；支持 onlyFirstStartupOfDay（每日仅首次启动执行一次）。
/// - 定时运行（Scheduled）：每秒 tick 一次，按 Cron 表达式判定「上次轮询之后」是否错过/到达计划时刻。
/// - 临时禁止：Data/disable_auto.txt 存在时跳过"启动后运行"任务（便于自救）。
/// </summary>
public sealed class AutoRunEngine : IDisposable
{
    private static readonly string DisableMarker =
        Path.Combine(AppDataLocations.BaseDir, "Data", "disable_auto.txt");

    private readonly List<AutoRunTask> _tasks;
    private readonly Func<string, ActionBase?> _resolveAction;
    private readonly Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> _executeActionRef;
    private readonly Action<string>? _notify;

    private System.Threading.Timer? _cronTimer;
    private CancellationTokenSource? _cts;
    private readonly object _lifecycleLock = new();
   /// <summary>每个定时任务最近一次触发的计划时刻（用于同一计划只触发一次）。</summary>
    private readonly Dictionary<string, DateTime> _lastFired = new();
   /// <summary>上一次轮询的时刻；下一次轮询补判 (它, 现在] 之间的计划。</summary>
    private DateTime _lastPoll = DateTime.MinValue;
    private int _polling;
    private bool _started;

   // 每次系统启动仅运行一次：以系统开机时刻为令牌持久化到磁盘，
   // 内存态随进程退出消失，故用文件记录每个任务"上一次运行时的开机令牌"。
    private Dictionary<string, string>? _bootState;
    private readonly string _bootStatePath =
        Path.Combine(AppDataLocations.BaseDir, "Data", "autorun_bootstate.json");

    public AutoRunEngine(
        IEnumerable<AutoRunTask> tasks,
        Func<string, ActionBase?> resolveAction,
        Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> executeActionRef,
        Action<string>? notify = null)
    {
        _tasks = tasks.ToList();
        _resolveAction = resolveAction;
        _executeActionRef = executeActionRef;
        _notify = notify;
    }

   /// <summary>
   /// 启动定时轮询；<paramref name="runStartupTasks"/> 只在进程冷启动时为 true。
   /// 配置热重载会重建引擎，不能把“启动后运行”任务再跑一遍。
   /// </summary>
    public void Start(bool runStartupTasks = true)
    {
        CancellationToken ct;
        lock (_lifecycleLock)
        {
            if (_started) return;
            _started = true;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            ct = _cts.Token;
        }

        bool autoDisabled = File.Exists(DisableMarker);
        if (autoDisabled)
        {
            Logger.Warn($"检测到临时禁止文件 {DisableMarker}，跳过启动后自动运行任务");
        }

        if (runStartupTasks)
        {
            foreach (var task in _tasks.Where(t => t.Enabled && t.Kind == AutoRunKind.Startup))
            {
                RunStartupTask(task, autoDisabled, ct);
            }
        }

        if (_tasks.Any(t => t.Enabled && t.Kind == AutoRunKind.Scheduled && !string.IsNullOrWhiteSpace(t.Cron)))
        {
            _cronTimer = new System.Threading.Timer(_ => PollCron(ct), null, 1000, 1000);
        }

        Logger.Info($"自动运行引擎已启动：启动后任务 {_tasks.Count(t => t.Kind == AutoRunKind.Startup)} 个，定时任务 {_tasks.Count(t => t.Kind == AutoRunKind.Scheduled)} 个");
    }

    private void RunStartupTask(AutoRunTask task, bool autoDisabled, CancellationToken ct)
    {
        if (autoDisabled)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(task.LimitHost)
            && !string.Equals(task.LimitHost, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

   // 每次系统启动(登录)仅运行一次：令牌为系统开机时刻。
   // 同一次开机重启程序 → 令牌不变 → 已记录则跳过；重启电脑 → 令牌变化 → 重新运行。
        if (task.OnlyOncePerBoot)
        {
            EnsureBootState();
            var token = CurrentBootToken();
            if (_bootState!.TryGetValue(task.Id, out var last) && last == token)
            {
                Logger.Info($"自动运行任务「{task.ActionRef}」本次系统启动已运行过（OnlyOncePerBoot），跳过");
                return;
            }

            _bootState![task.Id] = token;
            SaveBootState();
        }

        QueueExecution(task, task.Params, ct);
    }

    private void PollCron(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

   // 定时器回调可能重叠（线程池拥塞时上一次还没跑完）：同一时刻只允许一次轮询，避免同一次计划触发两遍
        if (Interlocked.CompareExchange(ref _polling, 1, 0) != 0)
        {
            return;
        }

        try
        {
            PollCronCore(ct);
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }

    private void PollCronCore(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        var now = DateTime.Now;
   // 判「上次轮询之后 → 这次轮询」之间最晚的命中时刻，而不是只判「此刻」：
   // 1 秒一次的采样会被睡眠、线程池拥塞拉长，也可能两次落在同一秒，只看此刻会整段错过。
   // 区间里错过了多次（睡了一夜）也只补跑一次，按最晚的那次计。
        DateTime from = _lastPoll == DateTime.MinValue ? now : _lastPoll.AddSeconds(1);
        _lastPoll = now;

        foreach (var task in _tasks)
        {
            if (ct.IsCancellationRequested) return;

            if (!task.Enabled || task.Kind != AutoRunKind.Scheduled || string.IsNullOrWhiteSpace(task.Cron))
            {
                continue;
            }

            CronExpression cron;
            try { cron = new CronExpression(task.Cron); }
            catch (Exception ex)
            {
                Logger.Error(ex, $"定时任务「{task.ActionRef}」Cron 表达式非法：{task.Cron}");
                continue;
            }

            DateTime? hit = cron.LatestHit(from, now);
            if (hit is null)
            {
                continue;
            }

   // 同一命中时刻只触发一次
            if (_lastFired.TryGetValue(task.Id, out var last) && last >= hit.Value)
            {
                continue;
            }

            _lastFired[task.Id] = hit.Value;
            if ((now - hit.Value).TotalSeconds >= 5)
            {
                Logger.Info($"定时任务「{task.ActionRef}」原定 {hit:HH:mm:ss} 的计划被延后到 {now:HH:mm:ss}（轮询间隔被拉长），补跑一次");
            }

            QueueExecution(task, task.Params, ct);
        }
    }

    /// <summary>把延时/立即执行统一挂到引擎的取消源下，重载或退出时旧任务不会再醒来执行。</summary>
    private void QueueExecution(AutoRunTask task, string? @params, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        _ = Task.Run(async () =>
        {
            try
            {
                if (task.DelaySeconds > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(task.DelaySeconds), ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                await ExecuteAsync(task, @params).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // 配置热重载/退出时取消的延时任务不是错误。
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"自动运行任务「{task.ActionRef}」执行失败");
            }
        });
    }

    private async Task ExecuteAsync(AutoRunTask task, string? @params)
    {
        if (string.IsNullOrWhiteSpace(task.ActionRef))
        {
            Logger.Warn("自动运行任务未指定目标动作，跳过");
            return;
        }

        try
        {
            var resolved = _resolveAction(task.ActionRef);
            string actionName = resolved?.Name ?? task.ActionRef;
            await _executeActionRef(task.ActionRef, @params, null);
            Logger.Info($"自动运行：任务「{task.ActionRef}」（动作：{actionName}）已执行");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"自动运行任务「{task.ActionRef}」执行失败");
        }
    }

   // ---------------- 每次系统启动仅运行一次 的磁盘状态 ----------------
    private void EnsureBootState()
    {
        if (_bootState is not null) return;
        _bootState = new Dictionary<string, string>();
        try
        {
            if (File.Exists(_bootStatePath))
            {
                var json = File.ReadAllText(_bootStatePath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    if (loaded is not null) _bootState = loaded;
                }
            }
        }
            catch (Exception ex)
            {
                Logger.Warn($"读取自动运行启动状态失败，按空状态处理：{ex.Message}");
            }
    }

    private void SaveBootState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_bootStatePath)!);
            File.WriteAllText(_bootStatePath,
                JsonSerializer.Serialize(_bootState, new JsonSerializerOptions { WriteIndented = true }));
        }
            catch (Exception ex)
            {
                Logger.Warn($"写入自动运行启动状态失败：{ex.Message}");
            }
    }

   /// <summary>当前系统开机时刻令牌：now - 自启动以来的毫秒数（TickCount64）。
   /// 同一开机会话内稳定；重启电脑后 TickCount64 归零，令牌随之变化。</summary>
    private static string CurrentBootToken()
    {
        var bootInstant = DateTime.Now.AddMilliseconds(-Environment.TickCount64);
        return bootInstant.ToString("yyyy-MM-dd HH:mm:ss");
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            cts = _cts;
            _cts = null;
            _started = false;
        }

        _cronTimer?.Dispose();
        _cronTimer = null;

        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }
}
