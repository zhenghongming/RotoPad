using System;
using Microsoft.Win32;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 会话切换 / 锁屏 / 解锁事件源（SystemEvents.SessionSwitch）。
/// 输出：reason（ConsoleConnect/SessionLogon/SessionLock/SessionUnlock/SessionLogoff 等）。
/// </summary>
public sealed class SessionSwitchSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.SessionSwitch;

    private Microsoft.Win32.SessionSwitchEventHandler? _handler;

    public override void Start()
    {
        _handler = (_, e) => Raise(ctx => ctx.Output["reason"] = e.Reason.ToString());
        SystemEvents.SessionSwitch += _handler;
    }

    public override void Dispose()
    {
        if (_handler is not null)
        {
            SystemEvents.SessionSwitch -= _handler;
        }

        base.Dispose();
    }
}
