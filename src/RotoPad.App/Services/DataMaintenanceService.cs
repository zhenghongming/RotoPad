using RotoPad.Core.Models;
using RotoPad.Storage.Json;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace RotoPad.App.Services;

/// <summary>
/// 数据维护：动作页导出/导入、配置备份/恢复。全部纯本地，无网络依赖。
/// </summary>
public class DataMaintenanceService
{
    private const int MaxRestoreEntries = 20000;
    private const long MaxRestoreEntryBytes = 256L * 1024 * 1024;
    private const long MaxRestoreTotalBytes = 1024L * 1024 * 1024;

    private readonly string _baseDir;

    /// <summary><paramref name="baseDir"/> 仅供测试隔离；正常运行时为 exe 所在目录。</summary>
    public DataMaintenanceService(string? baseDir = null)
    {
        _baseDir = baseDir ?? AppDataLocations.BaseDir;
    }

   /// <summary>把一个动作页导出为 .json 文件。</summary>
    public void ExportPage(ActionPage page, string filePath)
    {
        JsonFileStore.Save(filePath, page);
    }

   /// <summary>从 .json 文件读取一个动作页（格式不符返回 null）。</summary>
    public ActionPage? ImportPage(string filePath)
    {
        return JsonFileStore.Load<ActionPage>(filePath);
    }

   /// <summary>把整个 Data/ 目录打包为 .zip 备份。</summary>
    public void BackupData(string zipPath)
    {
        var dataDir = Path.Combine(_baseDir, "Data");
        if (Directory.Exists(dataDir))
        {
   // 若目标已存在先删，避免追加冲突
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(dataDir, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        }
    }

    /// <summary>
    /// 从 .zip 备份恢复 Data/：先检查归档与解压配额，再完整解到暂存目录并验证核心 JSON，
    /// 最后与原 Data 做目录级替换（失败时恢复旧目录）。任何失败都不把半包写进线上 Data。
    /// </summary>
    public void RestoreData(string zipPath)
    {
        if (!File.Exists(zipPath))
        {
            throw new FileNotFoundException("备份文件不存在。", zipPath);
        }

        ValidateArchive(zipPath);
        var dataDir = Path.Combine(_baseDir, "Data");
        var baseDir = _baseDir;
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(baseDir, ".restore-staging-" + id);
        string rollback = Path.Combine(baseDir, ".restore-rollback-" + id);

        try
        {
            Directory.CreateDirectory(staging);
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: false);
            ValidateStagedData(staging);

            if (Directory.Exists(dataDir))
            {
                Directory.Move(dataDir, rollback);
                try
                {
                    Directory.Move(staging, dataDir);
                }
                catch
                {
                    try
                    {
                        Directory.Move(rollback, dataDir);
                    }
                    catch (Exception rollbackEx)
                    {
                        throw new IOException(
                            $"恢复失败，且原数据回滚失败；旧数据保留在「{rollback}」。", rollbackEx);
                    }

                    throw;
                }

                // 新数据已完整就位；旧目录仅作本次操作的回滚副本，成功后清理。
                TryDeleteDirectory(rollback);
            }
            else
            {
                Directory.Move(staging, dataDir);
            }
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    private static void ValidateArchive(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        int entries = 0;
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (++entries > MaxRestoreEntries)
            {
                throw new InvalidDataException($"备份条目数超过上限（{MaxRestoreEntries}），已拒绝恢复。");
            }

            if (entry.Length > MaxRestoreEntryBytes || entry.Length > MaxRestoreTotalBytes - total)
            {
                throw new InvalidDataException("备份解压后大小超过安全上限，已拒绝恢复。");
            }

            total += entry.Length;
        }
    }

    private static void ValidateStagedData(string staging)
    {
        string config = Path.Combine(staging, "config.json");
        if (!File.Exists(config))
        {
            throw new InvalidDataException("备份中缺少 config.json，无法确认是有效的 RotoPad 备份。");
        }

        ValidateJsonFile(config);

        string pages = Path.Combine(staging, "pages");
        if (Directory.Exists(pages))
        {
            foreach (string file in Directory.GetFiles(pages, "*.json"))
            {
                ValidateJsonFile(file);
            }
        }

        string recycle = Path.Combine(staging, "recyclebin.json");
        if (File.Exists(recycle))
        {
            ValidateJsonFile(recycle);
        }
    }

    private static void ValidateJsonFile(string path)
    {
        try
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"备份中的 {Path.GetFileName(path)} 不是有效 JSON，已拒绝恢复。", ex);
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // 清理回滚/暂存目录失败不覆盖原始异常，也不影响已经完成的数据切换。
        }
    }
}
