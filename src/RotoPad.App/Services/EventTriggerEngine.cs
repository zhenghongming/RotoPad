using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services.EventSources;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 事件触发引擎（设计文档 §11.4）：加载规则 → 按 EventType 取得对应 IEventSource →
/// 事件触发时：① 条件匹配 ② 过滤表达式 ③ 构造运行（插值参数）④ 延时入队执行。
/// 纯本地、无联网。
/// </summary>
public sealed class EventTriggerEngine : IDisposable
{
    private readonly List<EventTriggerRule> _rules;
    private readonly Func<string, ActionBase?> _resolveAction;
    private readonly Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> _executeActionRef;
    private readonly Action<string>? _notify;
    private readonly Dictionary<string, IEventSource> _sources = new();
    private readonly Dictionary<EventTriggerRule, RuleDispatchState> _dispatchStates = new();
    private readonly object _lock = new();
    private bool _started;
    private CancellationTokenSource? _cts;

   /// <summary>
   /// </summary>
   /// <param name="rules">事件触发规则集合。</param>
   /// <param name="resolveAction">按 actionRef（Id 或名称）解析动作。</param>
   /// <param name="executeActionRef">执行指定动作（第二个参数为插值后的 params）。</param>
   /// <param name="notify">通知回调（托盘气泡等）。</param>
    public EventTriggerEngine(
        IEnumerable<EventTriggerRule> rules,
        Func<string, ActionBase?> resolveAction,
        Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> executeActionRef,
        Action<string>? notify = null)
    {
        _rules = rules.ToList();
        _resolveAction = resolveAction;
        _executeActionRef = executeActionRef;
        _notify = notify;
        foreach (var rule in _rules)
        {
            if (!_dispatchStates.ContainsKey(rule)) _dispatchStates[rule] = new RuleDispatchState();
        }
    }

   /// <summary>启动：为每个用到的 EventType 创建事件源并订阅。</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_started) return;
            _started = true;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
        }

        foreach (var rule in _rules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.EventType)))
        {
            EnsureSource(rule.EventType);
        }

        lock (_lock)
        {
            foreach (var src in _sources.Values)
            {
                try { src.Start(); }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"启动事件源 {src.EventType} 失败");
                }
            }
        }

        Logger.Info($"事件触发引擎已启动，订阅 {_sources.Count} 类事件源，规则 {_rules.Count} 条");
    }

    private void EnsureSource(string eventType)
    {
        lock (_lock)
        {
            if (_sources.ContainsKey(eventType)) return;
            var src = EventSourceCatalog.Create(eventType);
            if (src is null)
            {
                Logger.Warn($"未知事件类型，跳过订阅：{eventType}");
                return;
            }

            src.Fired += OnFired;
            _sources[eventType] = src;
        }
    }

    private void OnFired(object? sender, EventContext ctx)
    {
        CancellationToken ct;
        lock (_lock)
        {
            if (!_started || _cts is null) return;
            ct = _cts.Token;
        }

        if (ct.IsCancellationRequested) return;

        var eventType = (sender as IEventSource)?.EventType ?? string.Empty;
        HandleEvent(eventType, ctx.Output, ct);
    }

   /// <summary>
   /// 对一次事件做匹配和派发（从事件源回调中拆出，便于测试）。
   /// 同一规则采用 single-flight：正在执行时只保留最新一条待执行事件，
   /// 因此文件系统事件风暴不会无限堆任务，也不会把过期参数重复执行一遍。
   /// </summary>
    internal void HandleEvent(string eventType, IReadOnlyDictionary<string, object?> output,
        CancellationToken ct = default)
    {
        if (ct == default)
        {
            lock (_lock) ct = _cts?.Token ?? CancellationToken.None;
        }

        if (ct.IsCancellationRequested) return;

        var host = Environment.MachineName;

        foreach (var rule in _rules)
        {
            if (!rule.Enabled || rule.EventType != eventType) continue;

   // 主机限定
            if (!string.IsNullOrWhiteSpace(rule.LimitHost)
                && !string.Equals(rule.LimitHost, host, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

   // ① 条件匹配
            if (!TriggerMatcher.MatchConditions(rule.Conditions, output))
            {
                continue;
            }

   // ② 过滤表达式
            if (!string.IsNullOrWhiteSpace(rule.FilterExpression))
            {
                try
                {
                    var evalVars = output as IDictionary<string, object?>
                                   ?? new Dictionary<string, object?>(output);
                    var result = ExpressionEngine.Eval(rule.FilterExpression, evalVars);
                    if (!TriggerMatcher.IsTruthy(result))
                    {
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"事件规则「{rule.Description}」过滤表达式求值失败：{rule.FilterExpression}");
                    continue;
                }
            }

   // ③ 构造运行参数（插值 {输出参数}）
            string? finalParams = TriggerMatcher.Interpolate(rule.Params, output);

   // ④ 延时后入队执行
            QueueDispatch(rule, finalParams, new Dictionary<string, object?>(output), ct);

            if (rule.StopAfterMatch)
            {
                break;
            }
        }
    }

    private void QueueDispatch(EventTriggerRule rule, string? finalParams,
        IReadOnlyDictionary<string, object?> eventOutput, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        if (!_dispatchStates.TryGetValue(rule, out var state))
        {
            state = new RuleDispatchState();
            _dispatchStates[rule] = state;
        }

        lock (state.Gate)
        {
            if (state.Running)
            {
                // 只保留最新事件：新的参数/输出覆盖旧待执行项，数量恒为 0 或 1。
                state.HasPending = true;
                state.PendingParams = finalParams;
                state.PendingOutput = eventOutput;
                return;
            }

            state.Running = true;
        }

        _ = RunDispatchLoopAsync(state, rule, finalParams, eventOutput, ct);
    }

    private async Task RunDispatchLoopAsync(RuleDispatchState state, EventTriggerRule rule,
        string? firstParams, IReadOnlyDictionary<string, object?> firstOutput, CancellationToken ct)
    {
        string? parameters = firstParams;
        IReadOnlyDictionary<string, object?> output = firstOutput;
        while (true)
        {
            await DispatchAsync(rule, parameters, output, ct).ConfigureAwait(false);

            lock (state.Gate)
            {
                if (ct.IsCancellationRequested || !state.HasPending)
                {
                    state.Running = false;
                    state.HasPending = false;
                    state.PendingParams = null;
                    state.PendingOutput = null;
                    return;
                }

                parameters = state.PendingParams;
                output = state.PendingOutput ?? output;
                state.HasPending = false;
                state.PendingParams = null;
                state.PendingOutput = null;
            }
        }
    }

    private async Task DispatchAsync(EventTriggerRule rule, string? finalParams,
        IReadOnlyDictionary<string, object?> eventOutput, CancellationToken ct)
    {
        try
        {
            if (rule.DelaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(rule.DelaySeconds), ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(rule.ActionRef))
            {
                Logger.Warn($"事件规则「{rule.Description}」未指定目标动作，跳过");
                return;
            }

            await _executeActionRef(rule.ActionRef, finalParams, eventOutput);
            Logger.Info($"事件触发：规则「{rule.Description}」已执行动作 {rule.ActionRef}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 规则被禁用/删除或配置重载：已排程的延时任务随引擎一起取消。
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"事件规则「{rule.Description}」执行动作失败");
        }
    }

    private sealed class RuleDispatchState
    {
        public readonly object Gate = new();
        public bool Running;
        public bool HasPending;
        public string? PendingParams;
        public IReadOnlyDictionary<string, object?>? PendingOutput;
    }

   // ---------------- 条件匹配 / 插值（逻辑见 Core.Engine.TriggerMatcher，本类委托调用） ----------------

    public void Dispose()
    {
        CancellationTokenSource? cts;
        List<IEventSource> sources;
        lock (_lock)
        {
            cts = _cts;
            _cts = null;
            sources = _sources.Values.ToList();
            _sources.Clear();
            _started = false;
        }

        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        foreach (var src in sources)
        {
            try { src.Dispose(); }
            catch (Exception ex) { Logger.Error(ex, $"释放事件源 {src.EventType} 失败"); }
        }
    }
}
