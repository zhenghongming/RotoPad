using System;
using Microsoft.Win32;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 显示设置改变事件源（SystemEvents.DisplaySettingsChanged）。
/// 输出：changed=true（供规则按条件过滤，无实际参数）。
/// </summary>
public sealed class DisplaySettingsSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.DisplaySettings;

    private System.EventHandler? _handler;

    public override void Start()
    {
        _handler = (_, _) => Raise(ctx => ctx.Output["changed"] = true);
        SystemEvents.DisplaySettingsChanged += _handler;
    }

    public override void Dispose()
    {
        if (_handler is not null)
        {
            SystemEvents.DisplaySettingsChanged -= _handler;
        }

        base.Dispose();
    }
}
