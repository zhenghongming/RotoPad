using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Storage.Json;
using RotoPad.Storage.Logs;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 极简文件日志（零 NuGet 依赖）：按日滚动写入 exe 目录下的 Logs 文件夹。
/// 记录程序启动、配置读写、退出与未捕获异常，便于排查问题。
/// <para>
/// 写入是异步的：调用方只负责格式化并入队，由单个后台线程落盘。低级鼠标/键盘钩子回调、
/// 动作执行等热路径都会打日志，在调用线程上同步写盘会拖慢回调
/// （低级钩子回调一旦超时会被系统静默卸钩，表现为手势/轮盘突然全部失灵）。
/// 队列有界，写不过来时丢弃并计数，绝不阻塞调用线程、也不无限占用内存；
/// 退出前用 <see cref="Flush"/> / <see cref="FlushAsync"/> 等待在途日志落盘。
/// </para>
/// </summary>
public static class Logger
{
   /// <summary>日志保留天数（含当天）；启动时清理更早的历史日志，避免 Logs 目录无限增长。</summary>
    public const int RetentionDays = LogRetention.DefaultRetentionDays;

   /// <summary>待写队列上限。超出说明磁盘长期跟不上，此时宁可丢日志也不能阻塞调用线程。</summary>
    private const int QueueCapacity = 10000;

   /// <summary>队列中的一条记录：<see cref="Line"/> 为 null 时是 flush 哨兵，执行到它即表示之前的日志都已落盘。</summary>
    private sealed class Entry
    {
        public string? Line;
        public TaskCompletionSource<bool>? Flush;
    }

    private static readonly BlockingCollection<Entry> Queue = new(QueueCapacity);
    private static readonly object WorkerLock = new();
    private static Thread? _worker;
    private static string _logDir = AppDataLocations.LogsDir;
    private static string? _createdFor;
    private static long _dropped;

    public static void SetLogDirectory(string dir)
    {
        _logDir = dir;
        _createdFor = null;
    }

   /// <summary>
   /// 清理超出保留期的历史日志（默认近 5 天）。只删除按日滚动的日志文件，
   /// 删除失败静默跳过——日志清理不应影响主程序启动。
   /// </summary>
   /// <returns>实际删除的文件数。</returns>
    public static int CleanupOldLogs(int retentionDays = RetentionDays)
        => LogRetention.Cleanup(_logDir, retentionDays);

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    public static void Error(Exception ex, string context)
    {
        var msg = $"{context}: {ex.GetType().Name}: {ex.Message}";
        if (ex.StackTrace is not null)
        {
            msg += "\n" + ex.StackTrace;
        }

        var inner = ex.InnerException;
        while (inner is not null)
        {
            msg += $"\n  Inner: {inner.GetType().Name}: {inner.Message}";
            inner = inner.InnerException;
        }

        Write("ERROR", msg);
    }

    /// <summary>等待在途日志落盘（同步，供退出路径使用）。返回是否在超时前完成。</summary>
    public static bool Flush(TimeSpan timeout)
    {
        EnsureWorker();
        if (Queue.IsAddingCompleted)
        {
            return false;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Queue.TryAdd(new Entry { Flush = tcs }))
        {
            return false;
        }

        return tcs.Task.Wait(timeout) && tcs.Task.Result;
    }

   /// <summary>等待在途日志落盘（异步）。</summary>
    public static async Task FlushAsync(TimeSpan? timeout = null)
    {
        await Task.Run(() => Flush(timeout ?? TimeSpan.FromSeconds(3))).ConfigureAwait(false);
    }

    private static string Format(string level, string message) => string.Format(
        CultureInfo.InvariantCulture,
        "[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] {2}",
        DateTime.Now, level, message);

    private static void Write(string level, string message)
    {
        try
        {
            Enqueue(new Entry { Line = Format(level, message) });
        }
        catch
        {
            // 日志格式化失败不影响主程序
        }
    }

    private static void Enqueue(Entry entry)
    {
        EnsureWorker();
        if (Queue.IsAddingCompleted)
        {
            return;
        }

        if (Queue.TryAdd(entry))
        {
            return;
        }

        if (entry.Flush is not null)
        {
            entry.Flush.TrySetResult(false);
            return;
        }

   // 队列满：丢弃这条日志并计数，由后台线程在日志里补一条汇总
        Interlocked.Increment(ref _dropped);
    }

    private static void EnsureWorker()
    {
        if (_worker is not null)
        {
            return;
        }

        lock (WorkerLock)
        {
            if (_worker is not null)
            {
                return;
            }

            var thread = new Thread(Pump)
            {
                IsBackground = true,
                Name = "RotoPad.Logger"
            };
            thread.Start();
            _worker = thread;
        }
    }

    private static void Pump()
    {
        long reportedDropped = 0;
        foreach (var entry in Queue.GetConsumingEnumerable())
        {
            try
            {
                if (entry.Line is not null)
                {
                    WriteCore(entry.Line);
                }
            }
            catch
            {
                // 日志写入异常忽略：日志不应影响主程序
            }

            long dropped = Interlocked.Read(ref _dropped);
            if (dropped != reportedDropped)
            {
                reportedDropped = dropped;
                try
                {
                    WriteCore(Format("WARN", $"日志队列已满（容量 {QueueCapacity}），累计丢弃 {dropped} 条日志"));
                }
                catch
                {
                    // 忽略
                }
            }

            entry.Flush?.TrySetResult(true);
        }
    }

    private static void WriteCore(string line)
    {
        string dir = _logDir;
        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string key = today + "|" + dir;
        if (!string.Equals(_createdFor, key, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(dir);
            _createdFor = key;
        }

        File.AppendAllText(
            System.IO.Path.Combine(dir, "rotopad-" + today + ".log"),
            line + Environment.NewLine);
    }
}
