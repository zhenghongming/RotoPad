using System;
using System.Collections.Generic;
using System.Threading;

namespace RotoPad.App.Services;

/// <summary>
/// 一次动作执行的取消/重入所有权：同一动作 Id 同时只允许一个执行，所有在途 CTS 可统一取消。
/// 从 ActionLauncher 抽出后，脚本、文本、粘贴等路径只需遵守同一个 TryBegin/End 生命周期。
/// </summary>
public sealed class ActionExecutionRuntime
{
    private readonly object _sync = new();
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);
    private readonly List<CancellationTokenSource> _active = new();

    public bool TryBegin(string actionId, out CancellationTokenSource cts)
    {
        ArgumentNullException.ThrowIfNull(actionId);
        lock (_sync)
        {
            if (!_running.Add(actionId))
            {
                cts = null!;
                return false;
            }

            cts = new CancellationTokenSource();
            _active.Add(cts);
            return true;
        }
    }

    public void End(string actionId, CancellationTokenSource cts)
    {
        lock (_sync)
        {
            _running.Remove(actionId);
            _active.Remove(cts);
        }

        cts.Dispose();
    }

    public int CancelAll()
    {
        CancellationTokenSource[] targets;
        lock (_sync)
        {
            targets = _active.ToArray();
        }

        foreach (var cts in targets)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException)
            {
                // 快照之后刚好执行完被释放，忽略
            }
        }

        return targets.Length;
    }
}
