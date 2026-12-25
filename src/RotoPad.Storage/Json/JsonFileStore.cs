using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RotoPad.Storage.Json;

/// <summary>配置类文件的加载状态。</summary>
public enum JsonLoadStatus
{
   /// <summary>文件不存在（首次运行等正常情况）。</summary>
    Missing,

   /// <summary>读取并解析成功。</summary>
    Ok,

   /// <summary>文件存在但不是合法 JSON（多半是写入中途被中断留下的截断文件）。</summary>
    Corrupt
}

/// <summary>配置类文件的加载结果：<see cref="QuarantinedPath"/> 为损坏文件改名留底后的路径。</summary>
public readonly record struct JsonLoadResult<T>(T? Value, JsonLoadStatus Status, string? QuarantinedPath) where T : class;

/// <summary>
/// 通用 JSON 文件读写工具（System.Text.Json，缩进、UTF-8）。
/// <para>
/// 写入是原子且串行的：先写同目录的 .tmp 文件并刷盘，再替换目标文件——任何时刻目标文件
/// 要么是完整的旧内容、要么是完整的新内容，进程被杀 / 断电 / 退出时不等待在途保存，都不会留下截断的 JSON。
/// 同一目标路径的并发写入按路径串行化，并按调用顺序丢弃“迟到的旧写入”，不会用旧状态覆盖新状态。
/// </para>
/// </summary>
public static class JsonFileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private const int MaxRetry = 4;

   /// <summary>单个目标路径的写入状态。</summary>
    private sealed class PathState
    {
        public SemaphoreSlim Gate = new(1, 1);

        /// <summary>最近一次保存请求的序号（在调用线程上分配，反映调用先后）。</summary>
        public long LatestRequested;

        /// <summary>最近一次真正落盘的序号。</summary>
        public long LastWritten;
    }

    private static readonly ConcurrentDictionary<string, PathState> States = new(PathKeyComparer.Default);

    private static PathState StateFor(string path)
    {
   // 以规范化后的完整路径作键：同一个文件不论以什么写法传入，都排进同一条写入队列
        string key;
        try
        {
            key = Path.GetFullPath(path);
        }
        catch
        {
            key = path;
        }

        return States.GetOrAdd(key, _ => new PathState());
    }

    public static async Task SaveAsync<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var state = StateFor(path);
        long seq = Interlocked.Increment(ref state.LatestRequested);

   // 先在调用线程上序列化（对象图此时是稳定的），尽量缩短持锁时间。
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, Options);

        await state.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (seq < state.LastWritten)
            {
                return;   // 更新的一次保存已经落盘，这次迟到的旧状态不再覆盖
            }

            await WriteAtomicallyAsync(path, bytes).ConfigureAwait(false);
            state.LastWritten = seq;
        }
        finally
        {
            state.Gate.Release();
        }
    }

    /// <summary>同步保存（小文件/配置用，避免异步编排负担）。与 <see cref="SaveAsync{T}"/> 同样原子且串行。</summary>
    public static void Save<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var state = StateFor(path);
        long seq = Interlocked.Increment(ref state.LatestRequested);

        string json = JsonSerializer.Serialize(value, Options);
        byte[] bytes = new UTF8Encoding(false).GetBytes(json);

        state.Gate.Wait();
        try
        {
            if (seq < state.LastWritten)
            {
                return;
            }

            WriteAtomically(path, bytes);
            state.LastWritten = seq;
        }
        finally
        {
            state.Gate.Release();
        }
    }

   /// <summary>
   /// 原子写入：.tmp → 刷盘 → 替换目标。FileShare.Read 允许杀毒/索引等只读扫描并发读取，
   /// 避免实时扫描器以读锁打开文件时创建请求被拒；再加递增退避重试应对瞬时锁。
   /// </summary>
    private static async Task WriteAtomicallyAsync(string path, byte[] bytes)
    {
        string tmp = path + ".tmp";
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await using (var fs = new FileStream(
                    tmp, FileMode.Create, FileAccess.Write, FileShare.Read,
                    4096, FileOptions.WriteThrough))
                {
                    await fs.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < MaxRetry - 1)
            {
                await Task.Delay(60 * (attempt + 1)).ConfigureAwait(false);
            }
            catch
            {
                TryDeleteFile(tmp);
                throw;
            }
        }
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        string tmp = path + ".tmp";
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using (var fs = new FileStream(
                    tmp, FileMode.Create, FileAccess.Write, FileShare.Read,
                    4096, FileOptions.WriteThrough))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < MaxRetry - 1)
            {
                Thread.Sleep(60 * (attempt + 1));
            }
            catch
            {
                TryDeleteFile(tmp);
                throw;
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 清理临时文件失败不影响主流程
        }
    }

    /// <summary>加载（文件不存在返回 null；JSON 损坏抛 <see cref="JsonException"/>）。</summary>
    public static async Task<T?> LoadAsync<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using var fs = await OpenReadWithRetryAsync(path).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<T>(fs, Options).ConfigureAwait(false);
    }

    /// <summary>同步加载（文件不存在返回 null）。</summary>
    public static T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }

   /// <summary>
   /// 配置类文件的“保护式”加载：JSON 损坏时不抛异常，而是把坏文件改名留底
   /// （原文件名 + .corrupt-yyyyMMdd_HHmmss）并返回 <see cref="JsonLoadStatus.Corrupt"/>，
   /// 让调用方回退到默认值或备份快照——而不是带着一个一加载就炸的文件继续启动，
   /// 也不是静默用默认值把用户唯一的配置覆盖掉。
   /// </summary>
    public static async Task<JsonLoadResult<T>> LoadProtectingCorruptAsync<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return new JsonLoadResult<T>(null, JsonLoadStatus.Missing, null);
        }

        try
        {
            var value = await LoadAsync<T>(path).ConfigureAwait(false);
            return new JsonLoadResult<T>(value, JsonLoadStatus.Ok, null);
        }
        catch (JsonException)
        {
            return new JsonLoadResult<T>(null, JsonLoadStatus.Corrupt, Quarantine(path));
        }
    }

   /// <summary>同步版 <see cref="LoadProtectingCorruptAsync{T}"/>。</summary>
    public static JsonLoadResult<T> LoadProtectingCorrupt<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return new JsonLoadResult<T>(null, JsonLoadStatus.Missing, null);
        }

        try
        {
            var value = Load<T>(path);
            return new JsonLoadResult<T>(value, JsonLoadStatus.Ok, null);
        }
        catch (JsonException)
        {
            return new JsonLoadResult<T>(null, JsonLoadStatus.Corrupt, Quarantine(path));
        }
    }

   /// <summary>把损坏的文件改名留底。留底名带毫秒并在重名时追加序号（同一秒内对同一文件再次留底也不会失败）。
   /// 改名失败（被占用等）时保持原样并返回 null。</summary>
    private static string? Quarantine(string path)
    {
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture);
            string target = path + ".corrupt-" + stamp;
            for (int n = 2; File.Exists(target) && n < 1000; n++)
            {
                target = path + ".corrupt-" + stamp + "_" + n;
            }

            if (File.Exists(target))
            {
                return null;
            }

            File.Move(path, target);
            return target;
        }
        catch
        {
            return null;
        }
    }

   /// <summary>
   /// 从自动备份快照恢复单个文件：在 <paramref name="backupsRoot"/> 下按快照从新到旧查找
   /// <paramref name="relativePath"/>（相对 Data 目录，如 config.json、pages\xxx.json），
   /// 校验它能解析为 <paramref name="T"/> 后复制到 <paramref name="destination"/>。
   /// 返回命中的快照目录名；没有任何可用快照时返回 null，<paramref name="destination"/> 保持不变。
   /// </summary>
    public static string? TryRestoreFromSnapshot<T>(string backupsRoot, string relativePath, string destination) where T : class
    {
        try
        {
            if (!Directory.Exists(backupsRoot))
            {
                return null;
            }

   // 快照目录名是时间戳（yyyyMMdd_HHmmss_fff），按名称降序即从新到旧
            var snapshots = new DirectoryInfo(backupsRoot)
                .GetDirectories()
                .OrderByDescending(d => d.Name, StringComparer.Ordinal);

            foreach (var snapshot in snapshots)
            {
                string candidate = Path.Combine(snapshot.FullName, relativePath);
                if (!File.Exists(candidate))
                {
                    continue;
                }

                try
                {
                    using var fs = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    _ = JsonSerializer.Deserialize<T>(fs, Options);
                }
                catch (Exception)
                {
                    continue;   // 这份快照里的同名文件也坏了，继续找更早的
                }

                string? destDir = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                File.Copy(candidate, destination, overwrite: true);
                return snapshot.Name;
            }
        }
        catch
        {
            // best-effort：恢复失败由调用方回退默认值并提示
        }

        return null;
    }

   /// <summary>以只读方式打开文件；被杀毒/索引器短暂占用时做几次递增退避重试。</summary>
    private static async Task<FileStream> OpenReadWithRetryAsync(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (IOException) when (attempt < MaxRetry - 1)
            {
                await Task.Delay(60 * (attempt + 1)).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>路径比较器：Windows 下文件系统不区分大小写。</summary>
internal static class PathKeyComparer
{
    public static readonly StringComparer Default = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
}
