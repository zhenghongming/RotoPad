using System;
using Microsoft.Win32;
using System.Windows.Forms;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 电源模式变化事件源（SystemEvents.PowerModeChanged）。
/// 输出：mode（Resume/Suspend/Status）、powerLineStatus（在线/离线/未知）、battery（是否使用电池）。
/// </summary>
public sealed class PowerModeSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.PowerMode;

    private Microsoft.Win32.PowerModeChangedEventHandler? _handler;

    public override void Start()
    {
        _handler = (_, e) => Raise(ctx =>
        {
            ctx.Output["mode"] = e.Mode.ToString();
            try
            {
                var status = SystemInformation.PowerStatus;
                ctx.Output["powerLineStatus"] = status.PowerLineStatus.ToString();
                ctx.Output["battery"] = status.PowerLineStatus == PowerLineStatus.Offline;
            }
            catch { /* 某些环境取不到电池信息 */ }
        });
        SystemEvents.PowerModeChanged += _handler;
    }

    public override void Dispose()
    {
        if (_handler is not null)
        {
            SystemEvents.PowerModeChanged -= _handler;
        }

        base.Dispose();
    }
}
