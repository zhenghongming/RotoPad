using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 自动运行与事件触发引擎的统一生命周期边界。
/// App 只负责传入解析/执行委托和配置；冷启动/热重载语义、停止与重建由这里保证。
/// </summary>
public sealed class AutomationCoordinator : IDisposable
{
    private readonly Func<string, ActionBase?> _resolveAction;
    private readonly Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> _executeActionRef;
    private readonly Action<string>? _notify;
    private AutoRunEngine? _autoRun;
    private EventTriggerEngine? _eventTriggers;

    public AutomationCoordinator(
        Func<string, ActionBase?> resolveAction,
        Func<string, string?, IReadOnlyDictionary<string, object?>?, Task> executeActionRef,
        Action<string>? notify = null)
    {
        _resolveAction = resolveAction ?? throw new ArgumentNullException(nameof(resolveAction));
        _executeActionRef = executeActionRef ?? throw new ArgumentNullException(nameof(executeActionRef));
        _notify = notify;
    }

    /// <summary>按当前配置重建引擎；只有进程冷启动时 runStartupTasks 为 true。</summary>
    public void Start(AppConfig config, bool runStartupTasks)
    {
        ArgumentNullException.ThrowIfNull(config);
        Stop();

        var autoRun = new AutoRunEngine(config.AutoRuns, _resolveAction, _executeActionRef, _notify);
        var eventTriggers = new EventTriggerEngine(config.EventTriggers, _resolveAction, _executeActionRef, _notify);
        try
        {
            autoRun.Start(runStartupTasks);
            eventTriggers.Start();
            _autoRun = autoRun;
            _eventTriggers = eventTriggers;
        }
        catch
        {
            autoRun.Dispose();
            eventTriggers.Dispose();
            throw;
        }
    }

    public void Stop()
    {
        var autoRun = _autoRun;
        var eventTriggers = _eventTriggers;
        _autoRun = null;
        _eventTriggers = null;
        try
        {
            autoRun?.Dispose();
        }
        finally
        {
            eventTriggers?.Dispose();
        }
    }

    public void Dispose() => Stop();
}
