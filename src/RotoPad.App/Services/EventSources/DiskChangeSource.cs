using System.IO;
using System.Linq;
using System.Threading;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 磁盘(U盘)插拔事件源：轮询 DriveInfo 列表，与上一拍对比，发现盘符增加/减少即触发。
/// 轮询间隔 5 秒。输出：drive（盘符，如 C:\）、change（Added/Removed）。
/// </summary>
public sealed class DiskChangeSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.DiskChange;

    private System.Threading.Timer? _timer;
    private string[] _seen = System.Array.Empty<string>();

    public override void Start()
    {
        try
        {
            _seen = DriveInfo.GetDrives().Select(d => d.Name).ToArray();
        }
        catch { /* 忽略初始快照失败 */ }

        _timer = new System.Threading.Timer(_ => Poll(), null, 5000, 5000);
    }

    private void Poll()
    {
        string[] current;
        try
        {
            current = DriveInfo.GetDrives().Select(d => d.Name).ToArray();
        }
        catch (System.Exception ex)
        {
            Logger.Error(ex, "磁盘轮询失败");
            return;
        }

        var added = current.Except(_seen).ToArray();
        var removed = _seen.Except(current).ToArray();
        _seen = current;

        foreach (var d in added)
        {
            Raise(ctx =>
            {
                ctx.Output["drive"] = d;
                ctx.Output["change"] = "Added";
            });
        }

        foreach (var d in removed)
        {
            Raise(ctx =>
            {
                ctx.Output["drive"] = d;
                ctx.Output["change"] = "Removed";
            });
        }
    }

    public override void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        base.Dispose();
    }
}
