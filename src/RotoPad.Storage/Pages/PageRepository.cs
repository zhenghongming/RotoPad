using RotoPad.Core.Models;
using RotoPad.Storage.Backup;
using RotoPad.Storage.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RotoPad.Storage.Pages;

/// <summary>动作页读写（每个动作页一个 JSON 文件）。</summary>
public class PageRepository
{
   /// <summary>最近一次加载遇到的异常情况（某页损坏留底 / 从快照恢复 / 被跳过）；一切正常时为空。</summary>
    public List<string> LoadNotices { get; } = new();

    public async Task<List<ActionPage>> LoadAllAsync()
    {
        LoadNotices.Clear();
        AppDataLocations.EnsureDirectories();

        var pages = new List<ActionPage>();
        if (!Directory.Exists(AppDataLocations.PagesDir))
        {
            return pages;
        }

        foreach (var file in Directory.GetFiles(AppDataLocations.PagesDir, "*.json"))
        {
            // 全程 Configure(false)：恢复配置的流程会在 UI 线程上同步等待本方法，
            // 这里的后续步骤若回到 UI 上下文就会死锁。
            var result = await JsonFileStore.LoadProtectingCorruptAsync<ActionPage>(file).ConfigureAwait(false);
            if (result.Status == JsonLoadStatus.Ok)
            {
                if (result.Value is not null)
                {
                    pages.Add(result.Value);
                }

                continue;
            }

            if (result.Status == JsonLoadStatus.Missing)
            {
                continue;
            }

   // 单个页面损坏不应拖垮全部页面的加载：留底后尝试从快照恢复该页，恢复不了就跳过并告知用户。
            string name = Path.GetFileName(file);
            string kept = result.QuarantinedPath is not null
                ? $"损坏文件已留底为 {Path.GetFileName(result.QuarantinedPath)}"
                : "损坏文件未能改名留底（可能被占用）";

            string? snapshot = JsonFileStore.TryRestoreFromSnapshot<ActionPage>(
                AppDataLocations.BackupsDir, Path.Combine("pages", name), file);
            if (snapshot is not null)
            {
                var restored = await JsonFileStore.LoadAsync<ActionPage>(file).ConfigureAwait(false);
                if (restored is not null)
                {
                    pages.Add(restored);
                    LoadNotices.Add($"动作页「{name}」已损坏，已从备份快照 {snapshot} 恢复；{kept}。");
                    continue;
                }
            }

            LoadNotices.Add($"动作页「{name}」已损坏，且没有可用的备份快照，本次已跳过；{kept}。");
        }

        return pages;
    }

   /// <summary>
   /// 保存单个动作页。可传入 backupEnabled/maxBackups 触发自动备份快照（有限频，见 DataBackupService）。
   /// 默认不备份，由调用方（App）按 EnableAutoBackup 开关决定。
   /// </summary>
    public async Task SaveAsync(ActionPage page, bool backupEnabled = false, int maxBackups = 10)
    {
        var path = Path.Combine(AppDataLocations.PagesDir, page.Id + ".json");
        await JsonFileStore.SaveAsync(path, page).ConfigureAwait(false);
        if (backupEnabled)
        {
            await DataBackupService.BackupAsync(maxBackups).ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(string pageId)
    {
        var path = Path.Combine(AppDataLocations.PagesDir, pageId + ".json");
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        await Task.CompletedTask;
    }
}
