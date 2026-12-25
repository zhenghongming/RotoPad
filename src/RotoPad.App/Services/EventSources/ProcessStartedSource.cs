using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 进程启动事件源：轮询当前进程列表，与上一拍快照对比，发现新进程即触发。
/// 轻量、零依赖（不引入 WMI），适合本地工具。轮询间隔 3 秒。
/// 输出：processName、pid。
/// </summary>
public sealed class ProcessStartedSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.ProcessStarted;

    private System.Threading.Timer? _timer;
    private HashSet<int> _seen = new();

    public override void Start()
    {
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                _seen.Add(p.Id);
            }
        }
        catch { /* 忽略初始快照失败 */ }

        _timer = new System.Threading.Timer(_ => Poll(), null, 3000, 3000);
    }

    private void Poll()
    {
        var current = new HashSet<int>();
        var newOnes = new List<Process>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                current.Add(p.Id);
                if (!_seen.Contains(p.Id))
                {
                    newOnes.Add(p);
                }
            }
        }
        catch (System.Exception ex)
        {
            Logger.Error(ex, "进程轮询失败");
            return;
        }

        _seen = current;
        foreach (var p in newOnes)
        {
            try
            {
                Raise(ctx =>
                {
                    ctx.Output["processName"] = p.ProcessName;
                    ctx.Output["pid"] = p.Id;
                    ctx.Source = p;
                });
            }
            catch { /* 单个进程信息读取失败则跳过 */ }
        }
    }

    public override void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        base.Dispose();
    }
}
