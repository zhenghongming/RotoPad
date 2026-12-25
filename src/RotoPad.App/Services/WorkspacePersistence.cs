using System;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;
using RotoPad.Storage.Config;
using RotoPad.Storage.Pages;

namespace RotoPad.App.Services;

/// <summary>
/// 工作区保存编排：统一页面保存、配置后台保存、在途登记与排空。
/// App 只提供当前页面/配置的读取委托和保存后回调，不再自己管理每个保存任务的生命周期。
/// </summary>
public sealed class WorkspacePersistence
{
    private readonly PageRepository _pageRepo;
    private readonly ConfigRepository _configRepo;
    private readonly Func<ActionPage?> _getPage;
    private readonly Func<AppConfig?> _getConfig;
    private readonly Action _afterPageSaved;
    private readonly Action<string> _reportFailure;
    private readonly PersistenceCoordinator _pending = new();

    public WorkspacePersistence(
        PageRepository pageRepo,
        ConfigRepository configRepo,
        Func<ActionPage?> getPage,
        Func<AppConfig?> getConfig,
        Action afterPageSaved,
        Action<string> reportFailure)
    {
        _pageRepo = pageRepo ?? throw new ArgumentNullException(nameof(pageRepo));
        _configRepo = configRepo ?? throw new ArgumentNullException(nameof(configRepo));
        _getPage = getPage ?? throw new ArgumentNullException(nameof(getPage));
        _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
        _afterPageSaved = afterPageSaved ?? throw new ArgumentNullException(nameof(afterPageSaved));
        _reportFailure = reportFailure ?? throw new ArgumentNullException(nameof(reportFailure));
    }

    /// <summary>保存当前页面并返回是否成功；任务登记后，退出/恢复可以统一等待。</summary>
    public async Task<bool> SavePageAsync()
    {
        bool ok = true;
        try
        {
            ActionPage? page = _getPage();
            AppConfig? cfg = _getConfig();
            if (page is not null && cfg is not null)
            {
                await _pending.Track(_pageRepo.SaveAsync(page, cfg.EnableAutoBackup, cfg.MaxBackups));
            }
        }
        catch (Exception ex)
        {
            ok = false;
            Logger.Error(ex, "保存动作页失败");
            _reportFailure("动作页");
        }

        _afterPageSaved();
        return ok;
    }

    /// <summary>后台保存配置并观察失败，供“触发后不等待”的保存点使用。</summary>
    public void SaveConfigFireAndForget()
    {
        AppConfig? cfg = _getConfig();
        if (cfg is null) return;
        _ = ObserveSaveAsync(_pending.Track(_configRepo.SaveAsync(cfg)), "配置");
    }

    public bool WaitForPending(TimeSpan timeout) => _pending.WaitForTracked(timeout);

    public Task<bool> WaitForPendingAsync(TimeSpan timeout) => _pending.WaitForTrackedAsync(timeout);

    private async Task ObserveSaveAsync(Task save, string what)
    {
        try
        {
            await save.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"保存{what}失败");
            _reportFailure(what);
        }
    }
}
