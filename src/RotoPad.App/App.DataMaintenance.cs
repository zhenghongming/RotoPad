using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using RotoPad.App.Infrastructure;
using RotoPad.App.Modules;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core.Engine;
using RotoPad.Core;
using RotoPad.App.Views;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using RotoPad.Core.Text;
using RotoPad.Storage.Backup;
using RotoPad.Storage.Config;
using RotoPad.Storage.Json;
using RotoPad.Storage.Pages;
using RotoPad.Storage.Seed;

namespace RotoPad.App;

public partial class App
{
   // ---------------- 数据维护：回收站 / 导入导出 / 配置备份恢复 ----------------

   /// <summary>从回收站还原动作：放回页面（原分组还在就回原分组，否则回默认分组；槽位被占就就近安排）、重新登记热键、落盘刷新。</summary>
    private async Task<bool> RestoreFromRecycleBin(RecycledItem item)
    {
        if (_globalPage is null) return false;

        var action = item.Action;
        string? landed = RecycleRestore.PlaceBack(
            _globalPage, action, item.OriginalGroup, item.OriginalPosition,
            Math.Max(1, _config.PanelRows) * Math.Max(1, _config.PanelColumns));

        if (!string.IsNullOrWhiteSpace(action.Hotkey))
        {
            RefreshActionHotkeys();
        }

        RefreshPanel();
        bool saved = await SavePageAsync();
        if (!saved)
        {
            // 页面内存已经放回，且回收站条目尚未移除；保留两边，用户可重试保存，避免永久丢失。
            Logger.Warn($"从回收站还原「{action.Name}」：页面保存失败，回收站条目保留");
            RefreshPanel();
            return false;
        }

        bool elsewhere = !string.Equals(landed, item.OriginalGroup, StringComparison.OrdinalIgnoreCase);
        _tray.ShowBalloon("RotoPad", elsewhere
            ? $"已还原：{action.Name}（原分组已不存在或已满，已放入{(landed is null ? "默认分组" : "「" + landed + "」")}）"
            : $"已还原：{action.Name}");
        Logger.Info($"从回收站还原：{action.Name}（Id={action.Id}，分组={landed ?? "默认"}）");
        return true;
    }

    private void OnRecycleBinClicked()
    {
        var w = new RecycleBinWindow(_recycleBin, RestoreFromRecycleBin);
        if (!RegisterSecondaryWindow(w))
        {
            return;
        }

        TransientTopmost.Apply(w);
        w.Show();
    }

    private void OnExportClicked()
    {
        if (_globalPage is null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出动作页",
            Filter = "RotoPad 动作页 (*.json)|*.json|所有文件 (*.*)|*.*",
            FileName = $"RotoPad动作_{_globalPage.Name}.json",
            DefaultExt = ".json"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _dataMaint.ExportPage(_globalPage, dlg.FileName);
                _tray.ShowBalloon("RotoPad", $"已导出动作页到：{dlg.FileName}");
                Logger.Info($"导出动作页：{dlg.FileName}");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "导出动作页失败");
                AppMessageBox.Show("导出失败：" + ex.Message, "导出", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnImportClicked()
    {
        if (_globalPage is null) return;

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入动作页",
            Filter = "RotoPad 动作页 (*.json)|*.json|所有文件 (*.*)|*.*",
            DefaultExt = ".json"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var imported = _dataMaint.ImportPage(dlg.FileName);
            if (imported is null)
            {
                AppMessageBox.Show("文件格式不正确，无法识别为动作页。", "导入", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int added = 0;
            foreach (var a in imported.Actions)
            {
   // 避免 Id 冲突：已存在则生成新 Id
                if (_globalPage.Actions.Any(x => x.Id == a.Id))
                {
                    a.Id = System.Guid.NewGuid().ToString();
                }

                if (!string.IsNullOrWhiteSpace(a.Group) && !_globalPage.Groups.Contains(a.Group))
                {
                    _globalPage.Groups.Add(a.Group);
                }

                _globalPage.Actions.Add(a);
                added++;
            }

   // 合并分组列表
            foreach (var g in imported.Groups)
            {
                if (!_globalPage.Groups.Contains(g))
                {
                    _globalPage.Groups.Add(g);
                }
            }

            RefreshActionHotkeys();
            _ = SavePageAsync();
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
            _tray.ShowBalloon("RotoPad", $"已导入 {added} 个动作");
            Logger.Info($"导入动作页：{dlg.FileName}，新增 {added} 个动作");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "导入动作页失败");
            AppMessageBox.Show("导入失败：" + ex.Message, "导入", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnBackupClicked()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "备份配置",
            Filter = "RotoPad 备份 (*.rotopadbak)|*.rotopadbak|Zip 压缩包 (*.zip)|*.zip|所有文件 (*.*)|*.*",
            FileName = $"RotoPad备份_{DateTime.Now:yyyyMMddHHmm}.rotopadbak",
            DefaultExt = ".rotopadbak"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            _dataMaint.BackupData(dlg.FileName);
            _tray.ShowBalloon("RotoPad", $"配置已备份到：{dlg.FileName}");
            Logger.Info($"配置备份：{dlg.FileName}");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "配置备份失败");
            AppMessageBox.Show("备份失败：" + ex.Message, "备份", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnRestoreClicked()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "恢复配置",
            Filter = "RotoPad 备份 (*.rotopadbak;*.zip)|*.rotopadbak;*.zip|所有文件 (*.*)|*.*",
            DefaultExt = ".rotopadbak"
        };
        if (dlg.ShowDialog() != true) return;

        var confirm = AppMessageBox.Show(
            "恢复配置将用备份覆盖当前的动作页与设置（覆盖前不会再次询问）。\n确定继续？",
            "恢复配置",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        Exception? failure = null;
        try
        {
            if (!await PrepareForRestoreAsync())
            {
                return;
            }

            _dataMaint.RestoreData(dlg.FileName);
            Logger.Info($"配置恢复：{dlg.FileName}");
        }
        catch (Exception ex)
        {
            failure = ex;
            Logger.Error(ex, "配置恢复失败");
        }

   // 成败都按磁盘上的现状重载：恢复中途失败时磁盘可能已被部分覆盖，内存里的旧数据不能再留着。
        bool reloaded = ReloadAfterRestore();

        string detail = failure is null ? string.Empty : "恢复失败：" + failure.Message;
        if (!reloaded)
        {
            detail += (detail.Length > 0 ? "\n" : string.Empty)
                      + "恢复后的数据重新加载失败，请重启 RotoPad；详情见日志。";
        }

        if (detail.Length > 0)
        {
            AppMessageBox.Show(detail, "恢复", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else
        {
            _tray.ShowBalloon("RotoPad", "配置已恢复并已生效");
        }
    }

   /// <summary>
   /// 恢复前的清场：先让一切可能把“恢复前的旧数据”写回磁盘的来源停下来——
   /// 自动运行 / 事件触发（执行中可能保存动作页）、还开着的二级窗口（握着旧的配置与动作页实例）、
   /// 在途保存任务；悬浮按钮窗口缓存着旧配置里的条目，配置实例要换掉，一并先释放。
   /// </summary>
    private async Task<bool> PrepareForRestoreAsync()
    {
        StopAutomation();

        try
        {
            if (_activeSecondaryWindow is { IsLoaded: true } opened)
            {
                opened.Close();
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"恢复配置前关闭二级窗口失败：{ex.Message}");
        }

        if (!await WaitPendingSavesAsync())
        {
            Logger.Warn("恢复配置前仍有保存在写入磁盘（等待超过 3 秒），已取消本次恢复");
            AppMessageBox.Show(
                "仍有保存正在写入磁盘，已取消本次恢复，当前数据未被改动。\n请稍后重试。",
                "恢复配置", MessageBoxButton.OK, MessageBoxImage.Warning);
            try { StartAutomation(runStartupTasks: false); }
            catch (Exception ex) { Logger.Error(ex, "恢复取消后重启自动化失败"); }
            return false;
        }

        DisposeFloatingButtons();
        return true;
    }

   /// <summary>
   /// 恢复后（无论恢复本身成功与否）按磁盘上的现状重载配置与动作页，并重建所有从配置派生的服务。
   /// 加载之后全程同步、不让出 UI 线程：从切换 <c>_config</c> 到各项应用完成之间只要插入一次热键触发，
   /// 就可能把恢复前的旧配置保存回磁盘。
   /// </summary>
    private bool ReloadAfterRestore()
    {
        try
        {
            var newConfig = _configRepo.LoadAsync().GetAwaiter().GetResult();
            var pages = _pageRepo.LoadAllAsync().GetAwaiter().GetResult();
            CollectLoadNotice(_configRepo.LastLoadNotice);
            foreach (string notice in _pageRepo.LoadNotices)
            {
                CollectLoadNotice(notice);
            }

            _config = newConfig;
            _allPages = pages;
            _globalPage = pages.FirstOrDefault(p => p.Id == _config.DefaultPageId)
                          ?? pages.FirstOrDefault()
                          ?? _globalPage;

   // 与启动时同一套数据迁移（黑名单规范化 / 旧风格 Id 升级），旧备份同样需要
            if (NormalizeBlacklist(_config) || NormalizeStyleIds(_config))
            {
                SaveConfigFireAndForget();
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "恢复后重新加载配置与动作页失败");
            RebuildFloatingButtons();
            return false;
        }

        try
        {
            _appliedPanelRows = _config.PanelRows;
            _appliedPanelColumns = _config.PanelColumns;
            UiTheme.Initialize(_config.UiTheme);
            StyleCatalogService.Reload();
            _contextSvc?.SetRules(_config.ContextPages);
            _textCmd?.SetCommands(_config.TextCommands, _config.ActivationChar);
            _textCmd?.SetEnabled(_config.TextCommandEnabled);
            RebuildFloatingButtons();
            _recycleBin?.Load();
            CollectLoadNotice(_recycleBin?.LastLoadNotice);

            ApplyTrigger();
            ApplyCtrlActivatePanel();
            ApplyStartupWithWindows(_config.StartWithWindows);
            RefreshPanel();
            StartAutomation(runStartupTasks: false);
            ShowStartupNotices();
            Logger.Info("恢复配置后已重新加载动作页与设置，并重建各派生服务");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "恢复后应用配置失败");
            return false;
        }
    }
}
