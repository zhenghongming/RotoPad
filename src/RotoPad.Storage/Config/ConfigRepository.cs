using RotoPad.Core.Models;
using RotoPad.Storage.Backup;
using RotoPad.Storage.Json;
using System.Collections.Generic;
using System.IO;

namespace RotoPad.Storage.Config;

/// <summary>
/// 全局设置读写。
/// <para>
/// config.json 损坏时不再把异常抛给调用方：坏文件改名留底，自动从最近的自动备份快照恢复；
/// 没有可用快照才回退默认配置。发生了什么记录在 <see cref="LastLoadNotice"/> 里，供界面明确提示用户。
/// </para>
/// </summary>
public class ConfigRepository
{
   /// <summary>最近一次加载遇到的异常情况（损坏留底 / 从快照恢复 / 回退默认）；一切正常时为 null。</summary>
    public string? LastLoadNotice { get; private set; }

    public async System.Threading.Tasks.Task<AppConfig> LoadAsync()
    {
        LastLoadNotice = null;
        string path = AppDataLocations.ConfigFile;

        // 全程 Configure(false)：恢复配置的流程会在 UI 线程上同步等待本方法，
        // 这里的后续步骤若回到 UI 上下文就会死锁。
        var result = await JsonFileStore.LoadProtectingCorruptAsync<AppConfig>(path).ConfigureAwait(false);
        switch (result.Status)
        {
            case JsonLoadStatus.Ok:
                return result.Value ?? new AppConfig();
            case JsonLoadStatus.Missing:
                return new AppConfig();
        }

   // 走到这里说明文件损坏：已改名留底，尝试从最近的快照恢复
        string kept = result.QuarantinedPath is not null
            ? $"损坏文件已留底为 {Path.GetFileName(result.QuarantinedPath)}"
            : "损坏文件未能改名留底（可能被占用）";

        string? snapshot = JsonFileStore.TryRestoreFromSnapshot<AppConfig>(
            AppDataLocations.BackupsDir, "config.json", path);
        if (snapshot is not null)
        {
            var restored = await JsonFileStore.LoadAsync<AppConfig>(path).ConfigureAwait(false);
            if (restored is not null)
            {
                LastLoadNotice = $"配置文件已损坏，已从备份快照 {snapshot} 恢复；{kept}。";
                return restored;
            }
        }

        LastLoadNotice = $"配置文件已损坏，且没有可用的备份快照，已回退为默认配置；{kept}。请检查设置后重新配置。";
        return new AppConfig();
    }

    public async System.Threading.Tasks.Task SaveAsync(AppConfig cfg)
    {
   // 先写入新配置，再请求快照：快照覆盖的是本次保存后的磁盘状态。
   // 保存触发的自动备份限频（best-effort），仓储层不依赖 UI 线程。
        await JsonFileStore.SaveAsync(AppDataLocations.ConfigFile, cfg).ConfigureAwait(false);
        await DataBackupService.BackupAsync(cfg).ConfigureAwait(false);
    }
}
