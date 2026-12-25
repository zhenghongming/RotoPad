using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.Storage.Backup;

/// <summary>一份备份快照（目录名 + 生成时刻）。</summary>
public readonly record struct BackupSnapshotInfo(string Name, DateTime Time);

/// <summary>
/// 备份快照的轮转策略（纯计算，便于离线测试）。
/// <para>
/// 旧策略是「超过份数就删最旧的」：自动备份跟着每次保存走，高频使用时 N 份全挤在最近一小时内，
/// 真正有价值的旧状态最早被挤掉。现在改为每次必须腾位置时，删掉「信息量最小」的那一份——
/// 与相邻快照时间距离最近的；并列时删更旧的，让最近的保留得密、越早越稀。
/// 份数不变，但覆盖的时间跨度会随着持续使用自然拉长。
/// </para>
/// </summary>
public static class BackupRetention
{
   /// <summary>
    /// 挑出应当删除的快照：总数不超过 <paramref name="maxKeep"/> 时返回空列表；
    /// 超出时每次删一份直到达标。最新的一份永不删除。
    /// </summary>
    /// <param name="snapshotsNewestFirst">全部快照，任意顺序皆可。</param>
    public static IReadOnlyList<string> SelectDeletions(
        IReadOnlyList<BackupSnapshotInfo> snapshots,
        int maxKeep)
    {
        var deletions = new List<string>();
        if (snapshots.Count <= 0)
        {
            return deletions;
        }

        int limit = Math.Max(1, maxKeep);
   // 时间相同时按名称排序，保证同样输入得到同样结果
        var keep = snapshots
            .OrderByDescending(s => s.Time)
            .ThenByDescending(s => s.Name, StringComparer.Ordinal)
            .ToList();

        while (keep.Count > limit)
        {
   // 从第二新的一份起找：它与相邻快照（更新的、更旧的各一侧）的最小时间距离
            int victim = -1;
            TimeSpan tightest = TimeSpan.MaxValue;
            for (int i = 1; i < keep.Count; i++)
            {
                TimeSpan gap = keep[i - 1].Time - keep[i].Time;
                if (i + 1 < keep.Count)
                {
                    TimeSpan toOlder = keep[i].Time - keep[i + 1].Time;
                    if (toOlder < gap)
                    {
                        gap = toOlder;
                    }
                }

                if (gap <= tightest)   // 用 <= ：并列时取更旧的那份
                {
                    tightest = gap;
                    victim = i;
                }
            }

            if (victim < 0)
            {
                break;
            }

            deletions.Add(keep[victim].Name);
            keep.RemoveAt(victim);
        }

        return deletions;
    }

   /// <summary>快照目录名里时间戳的长度（yyyyMMdd_HHmmss_fff）。</summary>
    private const int StampLength = 19;

   /// <summary>解析快照目录名里的时间戳（yyyyMMdd_HHmmss_fff）；解析不了返回 null。</summary>
    public static DateTime? ParseStamp(string? name)
    {
        if (name is null || name.Length < StampLength)
        {
            return null;
        }

        if (DateTime.TryParseExact(
                name.Substring(0, StampLength), "yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime stamp))
        {
            return stamp;
        }

        return null;
    }
}

/// <summary>
/// 自动备份服务。
/// 把 Data 目录（config.json + pages + icons，不含 backups 自身）快照到
/// Data/backups/&lt;时间戳&gt;，并按份数上限轮转。
/// <para>
/// 自动快照有限频：距上一份不足 <see cref="MinInterval"/> 的保存不再整份复制 Data 目录，
/// 只记一笔「待补」，间隔期满后在后台补一份——既不会每保存一次就拷一遍整个 Data 目录
/// （图标多时明显拖慢保存，而且份数很快被挤掉），最后一次修改也保证会进备份。
/// 「立即备份一次」走 <see cref="SnapshotAsync"/>，不受限频影响。
/// </para>
/// 设计为 best-effort：任何异常都被吞掉，绝不因备份失败而阻断正常保存。
/// </summary>
public static class DataBackupService
{
   /// <summary>两份自动快照之间的最小间隔。</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(5);

   private const long NotStarted = long.MinValue;

    /// <summary>上一份快照的开始时刻（TickCount64）；进程启动后还没有过快照时为 NotStarted。</summary>
    private static long _lastSnapshotTick = NotStarted;
    /// <summary>每次保存完成的版本号；补拍是否还需要，取决于它是否已被某份成功快照覆盖。</summary>
    private static long _dirtyVersion;
    private static long _coveredVersion;
    private static int _catchUpRunning;
    private static int _pendingMaxBackups = 10;
    private static readonly object _snapshotGate = new();

   /// <summary>保存触发的自动备份：开关关闭时不备份；开关打开时限频。</summary>
    public static Task BackupAsync(AppConfig cfg, string? baseDir = null)
    {
        if (cfg is null || !cfg.EnableAutoBackup)
        {
            return Task.CompletedTask;
        }

        return BackupAsync(Math.Max(1, cfg.MaxBackups), baseDir);
    }

   /// <summary>
   /// 保存触发的自动备份（限频）。距上一份快照不足 <see cref="MinInterval"/> 时不复制，
   /// 改为安排一次到期的补拍并立即返回。
   /// </summary>
    public static Task BackupAsync(int maxBackups, string? baseDir = null)
    {
        Interlocked.Increment(ref _dirtyVersion);
        Volatile.Write(ref _pendingMaxBackups, Math.Max(1, maxBackups));
        if (SinceLastSnapshot() is { } elapsed && elapsed < MinInterval)
        {
            ScheduleCatchUp(baseDir ?? AppDataLocations.BaseDir);
            return Task.CompletedTask;
        }

        return SnapshotAsync(maxBackups, false, baseDir);
    }

   /// <summary>
   /// 无条件生成一份快照。手动备份传 <paramref name="throwOnFailure"/>=true 以获知真实结果；
   /// 自动备份保持 best-effort（false）。快照先完整复制到暂存目录，成功后才改名进入
   /// backups 并参与轮转，失败不会留下可被误当成有效快照的半份目录。
   /// </summary>
    public static Task SnapshotAsync(int maxBackups = 10, bool throwOnFailure = false, string? baseDir = null)
    {
        string resolvedBase = baseDir ?? AppDataLocations.BaseDir;
        return Task.Run(() =>
        {
            long startVersion = Volatile.Read(ref _dirtyVersion);
            try
            {
                lock (_snapshotGate)
                {
                    if (SnapshotCore(maxBackups, throwOnFailure, resolvedBase))
                    {
                        AdvanceCovered(startVersion);
                    }
                }
            }
            finally
            {
                if (Volatile.Read(ref _dirtyVersion) > Volatile.Read(ref _coveredVersion))
                {
                    ScheduleCatchUp(resolvedBase);
                }
            }
        });
    }

    /// <summary>
    /// 退出前：如果有尚未覆盖的保存（距上次快照不足 MinInterval 的尾巴），立即补一份，
    /// 不再等 5 分钟。返回 false 表示仍未被成功快照覆盖（磁盘/权限问题，调用方只能记录）。
    /// </summary>
    public static async Task<bool> FlushPendingAsync(int maxBackups = 10, string? baseDir = null)
    {
        if (Volatile.Read(ref _dirtyVersion) <= Volatile.Read(ref _coveredVersion)) return true;
        await SnapshotAsync(Math.Max(1, maxBackups), false, baseDir).ConfigureAwait(false);
        return Volatile.Read(ref _dirtyVersion) <= Volatile.Read(ref _coveredVersion);
    }

   /// <summary>距上一份快照过去了多久；进程启动后还没有过快照返回 null。</summary>
    private static TimeSpan? SinceLastSnapshot()
    {
        long last = Interlocked.Read(ref _lastSnapshotTick);
        return last == NotStarted ? null : TimeSpan.FromMilliseconds(Environment.TickCount64 - last);
    }

    private static void AdvanceCovered(long version)
    {
        long current = Interlocked.Read(ref _coveredVersion);
        while (version > current)
        {
            long previous = Interlocked.CompareExchange(ref _coveredVersion, version, current);
            if (previous == current) break;
            current = previous;
        }
    }

   /// <summary>
   /// 安排一次到期补拍。只要还存在未被成功快照覆盖的保存，就等到距上一份快照满
   /// MinInterval 时再拍；手动快照只覆盖它开始前的版本，之后的新保存不会被它“抹掉”。
   /// 同一时刻只挂一个补拍循环。
   /// </summary>
    private static void ScheduleCatchUp(string baseDir)
    {
        if (Interlocked.CompareExchange(ref _catchUpRunning, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    if (Volatile.Read(ref _dirtyVersion) <= Volatile.Read(ref _coveredVersion)) return;

                    long last = Interlocked.Read(ref _lastSnapshotTick);
                    long waitMs = last == NotStarted
                        ? 0
                        : last + (long)MinInterval.TotalMilliseconds - Environment.TickCount64;
                    if (waitMs > 0)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(waitMs)).ConfigureAwait(false);
                    }

                    if (Volatile.Read(ref _dirtyVersion) <= Volatile.Read(ref _coveredVersion)) return;

                    long before = Volatile.Read(ref _dirtyVersion);
                    await SnapshotAsync(Volatile.Read(ref _pendingMaxBackups), false, baseDir).ConfigureAwait(false);
                    if (Volatile.Read(ref _coveredVersion) < before)
                    {
                        // 失败（或没取得任何进展）：隔一个限频周期再试，避免空转。
                        await Task.Delay(MinInterval).ConfigureAwait(false);
                    }
                }
            }
            catch
            {
   // best-effort：补拍失败不影响任何主流程
            }
            finally
            {
                Volatile.Write(ref _catchUpRunning, 0);
                if (Volatile.Read(ref _dirtyVersion) > Volatile.Read(ref _coveredVersion))
                {
                    ScheduleCatchUp(baseDir);
                }
            }
        });
    }

    private static bool SnapshotCore(int maxBackups, bool throwOnFailure, string baseDir)
    {
        string? staging = null;
        try
        {
            var source = Path.Combine(baseDir, "Data");
            if (!Directory.Exists(source))
            {
                if (throwOnFailure)
                {
                    throw new DirectoryNotFoundException("数据目录不存在，无法备份：" + source);
                }

                return false;
            }

            var backupsRoot = Path.Combine(source, "backups");
            Directory.CreateDirectory(backupsRoot);
   // 暂存目录放在 Data 之外：否则 CopyDirectory(Data → staging) 会把正在写入的暂存区
            // 本身再拷进去，形成递归复制。
            var stagingRoot = Path.Combine(baseDir, ".backup-staging");
            Directory.CreateDirectory(stagingRoot);

            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            var dest = Path.Combine(backupsRoot, stamp);
            for (int n = 2; Directory.Exists(dest); n++)
            {
                dest = Path.Combine(backupsRoot, stamp + "_" + n);
            }

            staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

   // 递归复制 Data 目录内容，但跳过 backups 自身（避免把历史快照再拷一份）
            CopyDirectory(source, staging, "backups");
            Directory.Move(staging, dest);
            staging = null;

   // 只有完整快照成功进入正式目录后才推进限频时间，失败不会让自动备份静默 5 分钟。
            Interlocked.Exchange(ref _lastSnapshotTick, Environment.TickCount64);
            Rotate(backupsRoot, maxBackups);
            return true;
        }
        catch
        {
            TryDeleteDirectory(staging);
            if (throwOnFailure)
            {
                throw;
            }
            // best-effort：自动备份失败不影响主流程
            return false;
        }
    }

    private static void TryDeleteDirectory(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return;
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // 清理失败不影响主流程；暂存目录不参与备份轮转，也不会被当成有效快照恢复。
        }
    }

    private static void CopyDirectory(string source, string dest, string excludeDirName)
    {
        foreach (var file in Directory.GetFiles(source))
        {
            var name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(dest, name), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (string.Equals(name, excludeDirName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var subDest = Path.Combine(dest, name);
            Directory.CreateDirectory(subDest);
            CopyDirectory(dir, subDest, excludeDirName);
        }
    }

   /// <summary>
   /// 按份数上限轮转。删除哪几份由 <see cref="BackupRetention"/> 决定（时间上最挤的先删）；
   /// 名字不是时间戳的目录（用户手工放进去的）按最旧处理。
   /// </summary>
    private static void Rotate(string backupsRoot, int maxBackups)
    {
        if (maxBackups <= 0)
        {
            maxBackups = 1;
        }

        var infos = new DirectoryInfo(backupsRoot)
            .GetDirectories()
            .Select(d => new BackupSnapshotInfo(d.Name, BackupRetention.ParseStamp(d.Name) ?? DateTime.MinValue))
            .ToList();

        foreach (string name in BackupRetention.SelectDeletions(infos, maxBackups))
        {
            try
            {
                new DirectoryInfo(Path.Combine(backupsRoot, name)).Delete(recursive: true);
            }
            catch
            {
   // 删除失败（如文件被占用）则跳过这一份，继续处理其余
            }
        }
    }
}
