using System;
using System.Linq;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;

namespace RotoPad.App;

public partial class App
{
    /// <summary>
    /// 一键更新前的真实预检：逐个关闭带未保存修改的编辑器（走它们原有的放弃确认框）。
    /// 如果用户在确认框选择“否”，窗口仍然打开，本方法返回 false，调用方必须中止更新且不要启动辅助进程。
    /// </summary>
    public bool TryCloseDirtyEditorsForUpdate(out string? blockingWindowTitle)
    {
        blockingWindowTitle = null;
        var windows = System.Windows.Application.Current?.Windows
            .OfType<System.Windows.Window>()
            .ToList();
        if (windows is null) return true;

        foreach (var win in windows)
        {
            if (!win.IsVisible) continue;
            if (win is not IUnsavedChangesGuard guard || !guard.HasUnsavedChanges) continue;

            string title = string.IsNullOrWhiteSpace(win.Title) ? win.GetType().Name : win.Title;
            win.Close();
            if (win.IsVisible)
            {
                blockingWindowTitle = title;
                Logger.Info($"一键更新预检：窗口「{title}」有未保存修改，用户选择不放弃，已中止更新");
                return false;
            }
        }

        return true;
    }

    /// <summary>在已通过未保存预检后请求主程序退出；本次会话不再把 Shutdown 当作同步、可取消的操作。</summary>
    public void ShutdownForUpdate()
    {
        System.Windows.Application.Current?.Shutdown();
    }

   /// <summary>
   /// 启动后自动检查 GitHub Releases 是否有新版本（受「设置 → 关于 → 启动时自动检查更新」控制）。
   /// 延迟数秒、异步执行，失败只记日志不打扰用户；发现新版本只发托盘气泡提醒，不自动下载安装。
   /// </summary>
    private async Task AutoCheckUpdatesOnStartupAsync()
    {
        if (!_config.AutoCheckUpdates)
        {
            return;
        }

   // 每 24 小时最多自动检查一次（上次检查时间落盘在 config.json，重启程序也不会重复检查）
        var lastCheck = _config.LastAutoUpdateCheckUtc;
        if (!RotoPad.Core.Models.UpdateCheckPolicy.IsAutoCheckDue(lastCheck, DateTimeOffset.UtcNow))
        {
            Logger.Info($"自动检查更新：距上次检查不足 24 小时（上次 {lastCheck!.Value.ToLocalTime():yyyy-MM-dd HH:mm}），跳过");
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (!_config.AutoCheckUpdates)
            {
                return;
            }

            var result = await UpdateService.CheckAsync(BuildStamp.Version);
            if (result.IsUpdateAvailable)
            {
                Logger.Info($"自动检查更新：发现新版本 v{result.Info.DisplayVersion}（当前 v{BuildStamp.Version}），显示更新提醒窗");
   // 自定义更新提醒窗（含新版本号、立即更新按钮、15 秒倒计时自动关闭），替代系统托盘气泡
                var notify = new Views.UpdateNotificationWindow(result.Info, BuildStamp.Version);
                notify.Show();
            }
            else
            {
                Logger.Info($"自动检查更新：已是最新版本 v{BuildStamp.Version}");
            }
        }
        catch (Exception ex)
        {
            Logger.Info("自动检查更新失败：" + ex.Message);
        }
        finally
        {
   // 无论成功/失败都记录本次检查时间，避免离线时每次启动都反复请求 GitHub
            if (_config.AutoCheckUpdates)
            {
                _config.LastAutoUpdateCheckUtc = DateTimeOffset.UtcNow;
                SaveConfigFireAndForget();
            }
        }
    }
}
