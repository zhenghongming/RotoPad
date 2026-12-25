using System.Net.NetworkInformation;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 网络状态变化事件源（NetworkInformation.NetworkAddressChanged）。
/// 输出：（无实际参数，仅作为触发信号）。
/// </summary>
public sealed class NetworkChangeSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.NetworkChange;

    private NetworkAddressChangedEventHandler? _handler;

    public override void Start()
    {
        _handler = (_, _) => Raise(ctx => ctx.Output["changed"] = true);
        NetworkChange.NetworkAddressChanged += _handler;
    }

    public override void Dispose()
    {
        if (_handler is not null)
        {
            NetworkChange.NetworkAddressChanged -= _handler;
        }

        base.Dispose();
    }
}
