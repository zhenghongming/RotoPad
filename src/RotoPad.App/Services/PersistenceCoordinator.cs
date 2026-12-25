using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RotoPad.App.Services;

/// <summary>
/// 持久化写入任务的登记与排空边界：保存入口只负责把任务交给它，
/// 恢复配置/退出等需要“等全部写完”的地方通过统一等待接口检查是否真的排空。
/// 单个 JSON 文件的原子写由 Storage 层负责；这里负责跨多次保存的生命周期。
/// </summary>
public sealed class PersistenceCoordinator
{
    private readonly object _gate = new();
    private readonly List<Task> _pending = new();

    /// <summary>登记一个在途保存任务；已完成的任务会被顺手清理，避免长期积累。</summary>
    public Task Track(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (_gate)
        {
            _pending.RemoveAll(t => t.IsCompleted);
            _pending.Add(task);
        }

        return task;
    }

    /// <summary>当前全部在途任务合并为一个任务（无任务时返回已完成任务）。</summary>
    public Task PendingTask()
    {
        lock (_gate)
        {
            _pending.RemoveAll(t => t.IsCompleted);
            return _pending.Count == 0 ? Task.CompletedTask : Task.WhenAll(_pending.ToArray());
        }
    }

    /// <summary>
    /// 等待在途保存全部结束（包括等待期间新登记的任务）。返回 false 表示超时仍有任务未完成；
    /// 任务的异常视为“已经结束”，由原保存点的错误提示负责，不从这里重复抛出。
    /// </summary>
    public async Task<bool> WaitForTrackedAsync(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            Task pending = PendingTask();
            if (pending.IsCompleted) return true;

            TimeSpan remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) return pending.IsCompleted;

            await Task.WhenAny(pending, Task.Delay(remaining)).ConfigureAwait(false);
        }
    }

    /// <summary>同步等待版本（退出路径使用）；同样只在超时未排空时返回 false。</summary>
    public bool WaitForTracked(TimeSpan timeout) =>
        WaitForTrackedAsync(timeout).GetAwaiter().GetResult();
}
