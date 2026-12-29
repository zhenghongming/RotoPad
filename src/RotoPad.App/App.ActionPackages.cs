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
   // ---------------- 单动作分享包 .rpaction 导入/导出 ----------------

   /// <summary>面板动作菜单 → 导出为 .rpaction 分享文件（自包含图标）。</summary>
    private void OnExportActionRequested(object? sender, ActionBase action)
    {
        if (_globalPage is null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出动作",
            Filter = "RotoPad 动作 (*.rpaction)|*.rpaction|所有文件 (*.*)|*.*",
            FileName = $"{SanitizeFileName(action.Name)}.rpaction",
            DefaultExt = ".rpaction"
        };
        bool? accepted;
   // 钉住时保持面板可见但让出置顶位；未钉住时也临时让出置顶位，避免保存框被面板压住
        using (BeginPanelDialogScope(hideWhenUnpinned: false))
        {
            accepted = dlg.ShowDialog();
        }
        if (accepted != true) return;

        try
        {
            ActionPackageService.ExportToFile(action, dlg.FileName);
            ToastService.Show($"已导出动作「{action.Name}」", ToastType.Success, 2000);
            Logger.Info($"导出动作 .rpaction：{dlg.FileName}");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "导出动作失败");
            AppMessageBox.Show("导出失败：" + ex.Message, "导出", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

   /// <summary>面板设置菜单 → 导入 .rpaction 动作（可多选）。</summary>
    private void OnImportActionRequested(object? sender, EventArgs e)
    {
        if (_globalPage is null) return;

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入动作",
            Filter = "RotoPad 动作 (*.rpaction)|*.rpaction|所有文件 (*.*)|*.*",
            DefaultExt = ".rpaction",
            Multiselect = true
        };
        bool? accepted;
        using (BeginPanelDialogScope(hideWhenUnpinned: false))
        {
            accepted = dlg.ShowDialog();
        }
        if (accepted != true) return;

        int ok = 0, fail = 0;
        int slot = 0;
        var reusedIcons = new List<string>();
        foreach (var file in dlg.FileNames)
        {
            try
            {
                var imported = ImportActionPackageFile(file, slot++);
                if (!imported.Ok)
                {
                    fail++;
                    continue;
                }

                if (imported.ReusedIcon is not null)
                {
                    reusedIcons.Add(imported.ReusedIcon);
                }

                ok++;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"导入动作失败：{file}");
                fail++;
            }
        }

   // 动作页已加入导入的动作：就地同步面板（保留当前分组与搜索状态）
        RefreshPanel();
        if (ok > 0)
        {
            _ = SavePageAsync();   // 导入的动作也需落盘，否则重启后丢失
            SaveConfigFireAndForget();
            RefreshOpenGroupManagerBadges();
        }

   // 图标库已有同名文件时直接复用，明确告知用户（避免以为图标丢了/被改名）
        if (reusedIcons.Count == 1)
        {
            ToastService.Show($"图标「{reusedIcons[0]}」已在图标库中，直接使用", ToastType.Info, 2400);
        }
        else if (reusedIcons.Count > 1)
        {
            ToastService.Show($"图标「{reusedIcons[0]}」等 {reusedIcons.Count} 个已在图标库中，直接使用",
                ToastType.Info, 2600);
        }

        if (fail == 0)
            ToastService.Show($"已导入 {ok} 个动作", ToastType.Success, 2000);
        else
            ToastService.Show($"已导入 {ok} 个，{fail} 个失败", ToastType.Warning, 2500);
    }

   /// <summary>
   /// 从 .rpaction 文件导入单个动作并加入动作页。返回是否成功与「图标复用」信息。
   /// <para>
   /// <paramref name="placeAtExactSlot"/> = true 用于「拖到面板某一格」：动作强制落到**当前显示的分组**
   /// 的**那一格**（鼠标释放位置），分享包自带的分组不再生效；该格已有动作时把占位动作挪到后面最近空位。
   /// 为 false 时保持旧行为：沿用包里的分组、放进该分组第一个空闲槽位（文件对话框导入 / 分组管理拖入）。
   /// </para>
   /// </summary>
    private (bool Ok, string? ReusedIcon) ImportActionPackageFile(
        string filePath, int preferredSlot, bool placeAtExactSlot = false)
    {
        var result = ActionPackageService.ImportFromFile(filePath, out string? error);
        if (result?.Action is null)
        {
            Logger.Warn($"导入动作失败：{error ?? "文件无效或无法解析"}（{filePath}）");
            return (false, null);
        }

        var action = result.Action;

        if (placeAtExactSlot)
        {
   // 拖到面板上：落在用户松手的那一格，分组取面板当前分组（null = 默认组）
            action.Group = _currentGroup;
        }
        else if (!string.IsNullOrWhiteSpace(action.Group) && !_globalPage!.Groups.Contains(action.Group))
        {
   // 保留分享包自带的分组；若该分组尚未登记到页面，补登记以便面板可切换显示。
            _globalPage.Groups.Add(action.Group!);
        }

        if (placeAtExactSlot)
        {
            PlaceActionAtSlot(action, preferredSlot);
        }
        else
        {
   // 放置到该分组内的空闲槽位（多文件导入时按 preferredSlot 顺延）。
            var used = new HashSet<int>(_globalPage!.Actions
                .Where(a => (string.IsNullOrWhiteSpace(a.Group) && action.Group is null) || a.Group == action.Group)
                .Where(a => a.Position.HasValue)
                .Select(a => a.Position!.Value));
            int target = preferredSlot;
            while (used.Contains(target)) target++;
            action.Position = target;
        }

        _globalPage!.Actions.Add(action);
        Logger.Info($"导入动作「{action.Name}」→ {filePath}（分组={action.Group ?? "默认"}，槽位{action.Position}" +
                    $"{(result.IconReused ? $"，图标复用 {result.IconFileName}" : string.Empty)}）");

        return (true, result.IconReused ? result.IconFileName : null);
    }

   /// <summary>
   /// 把动作放到指定槽位（拖入面板用）。该槽位已被同组动作占用时，
   /// 把占位动作挪到它后面最近的空位，保证新动作正好落在鼠标释放的那一格。
   /// </summary>
    private void PlaceActionAtSlot(ActionBase action, int slot)
    {
        if (slot < 0) slot = 0;

        static string? Norm(string? g) => string.IsNullOrWhiteSpace(g) ? null : g;

        var sameGroup = _globalPage!.Actions
            .Where(a => !ReferenceEquals(a, action) && Norm(a.Group) == Norm(action.Group))
            .ToList();

        var occupant = sameGroup.FirstOrDefault(a => a.Position == slot);
        if (occupant is not null)
        {
            var used = new HashSet<int>(sameGroup.Where(a => a.Position.HasValue).Select(a => a.Position!.Value));
            int free = slot + 1;
            while (used.Contains(free)) free++;
            occupant.Position = free;
            Logger.Info($"槽位 {slot} 已被「{occupant.Name}」占用，后者顺延到 {free}");
        }

        action.Position = slot;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder();
        foreach (var c in name ?? string.Empty)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }

        var s = sb.ToString().Trim();
        return string.IsNullOrEmpty(s) ? "动作" : s;
    }

   /// <summary>在指定格子位置创建动作并打开编辑器。</summary>
}
