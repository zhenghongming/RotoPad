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
   // ---------------- 面板排序：拖拽 + 撤销/重做 ----------------

   /// <summary>当前动作页的动作 Id→槽位序号快照（用于撤销/重做）。</summary>
    private Dictionary<string, int?> CurrentOrder() =>
        _globalPage!.Actions.ToDictionary(a => a.Id, a => a.Position);

   /// <summary>把动作页恢复为给定 Id→槽位序号快照。</summary>
    private void ApplyOrder(IReadOnlyDictionary<string, int?> order)
    {
        if (_globalPage is null) return;
        foreach (var a in _globalPage.Actions)
            if (order.TryGetValue(a.Id, out var p)) a.Position = p;
        RefreshPanel();
        RefreshOpenGroupManagerBadges();
    }

   /// <summary>面板拖拽排序：把 source 动作移动到目标槽位（交换或落点），并记录撤销快照。</summary>
    private void OnReorderRequested(object? sender, (string SourceId, int TargetRow, int TargetCol) args)
    {
        if (_globalPage is null) return;
        var source = _globalPage.Actions.FirstOrDefault(a => a.Id == args.SourceId);
        if (source is null) return;

        var vm = _panel?.DataContext as QuickPanelViewModel;
        int cols = vm?.Columns ?? _config.PanelColumns;
        int targetSlot = args.TargetRow * cols + args.TargetCol;

   // 当前分组内位于目标槽位的动作
        var target = _globalPage.Actions.FirstOrDefault(a =>
            ((string.IsNullOrWhiteSpace(a.Group) && _currentGroup == null) || a.Group == _currentGroup)
            && a.Position == targetSlot);

        PushUndo(CurrentOrder());
        _redoStack.Clear();

        int oldPos = source.Position ?? 0;
        if (target is not null && target != source)
        {
   // 目标槽位已有动作 → 交换两者位置（前↔后、任意方向均生效）
            target.Position = oldPos;
            source.Position = targetSlot;
            Logger.Info($"面板排序：{source.Name} ⇄ {target.Name}（槽位 {oldPos} ↔ {targetSlot}）");
        }
        else
        {
   // 目标槽位为空（含拖到空格）→ 直接落到该槽位，原槽位自然成为空洞
            source.Position = targetSlot;
            Logger.Info($"面板排序：{source.Name} → 槽位 {targetSlot}");
        }

        RefreshPanel();
        RefreshOpenGroupManagerBadges();
        _ = SavePageAsync();
    }

   /// <summary>压入撤销快照；超过上限时丢弃最旧的一份（而不是刚压入的最新快照）。</summary>
    private void PushUndo(Dictionary<string, int?> snapshot)
    {
        _undoStack.Add(snapshot);
        if (_undoStack.Count > UndoLimit)
            _undoStack.RemoveAt(0);
    }

   /// <summary>压入重做快照，上限与撤销栈一致。</summary>
    private void PushRedo(Dictionary<string, int?> snapshot)
    {
        _redoStack.Add(snapshot);
        if (_redoStack.Count > UndoLimit)
            _redoStack.RemoveAt(0);
    }

    private void OnUndoRequested(object? sender, EventArgs e)
    {
        if (_globalPage is null || _undoStack.Count == 0)
        {
            return;
        }

        PushRedo(CurrentOrder());
        var prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        ApplyOrder(prev);
        _ = SavePageAsync();
        Logger.Info("面板排序：撤销");
    }

    private void OnRedoRequested(object? sender, EventArgs e)
    {
        if (_globalPage is null || _redoStack.Count == 0)
        {
            return;
        }

        PushUndo(CurrentOrder());
        var next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        ApplyOrder(next);
        _ = SavePageAsync();
        Logger.Info("面板排序：重做");
    }

   /// <summary>右键"删除动作"：确认后移入回收站（而非永久删除）、注销其热键（如有）、持久化并刷新面板。</summary>
    private async void OnDeleteRequested(object? sender, ActionBase action)
    {
        if (_globalPage is null) return;

        string actionType = action is ComboAction ? "组合动作" : action is TextAction ? "文本动作" : "简单动作";
        MessageBoxResult result;
   // 删除确认框从置顶面板上弹出：临时让出面板置顶位（保持面板可见），确保确认框显示在面板之上
        using (BeginPanelDialogScope(hideWhenUnpinned: false))
        {
   // 显式以面板（或已打开的二级窗口）为 Owner 居中显示；不能依赖“置顶窗口”回退，
   // 否则可能命中悬浮按钮/离屏轮盘窗口而让确认框跑到屏幕最左上角。
            Window? owner = _panel is { IsVisible: true }
                ? _panel
                : (_activeSecondaryWindow ?? System.Windows.Application.Current?.MainWindow);
            result = AppMessageBox.Show(
                owner,
                $"确定要删除「{action.Name}」吗？\n\n将移入回收站，可在托盘菜单『动作回收站』中恢复。",
                "删除" + actionType,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
        }
        if (result != MessageBoxResult.Yes) return;

        await MoveActionToRecycleBinAsync(action);
    }

   /// <summary>把动作移入回收站：清除可能注册的全局热键、从页面移除、写入回收站、刷新面板。</summary>
    private async Task MoveActionToRecycleBinAsync(ActionBase action)
    {
        if (_globalPage is null) return;

        string actionType = action is ComboAction ? "组合动作" : action is TextAction ? "文本动作" : "简单动作";
        string? group = action.Group;
        int? pos = action.Position;
        string? oldHotkey = action.Hotkey;

   // 若被删动作注册了全局热键，先清除（避免悬空引用）。
        if (!string.IsNullOrWhiteSpace(action.Hotkey))
        {
            action.Hotkey = null;
            RefreshActionHotkeys();
        }

   // 第一步：动作先可靠写入回收站；失败则页面、热键、配置全部保持原样。
        try
        {
            _recycleBin.Add(action, group, pos);
        }
        catch (Exception ex)
        {
            action.Hotkey = oldHotkey;
            RefreshActionHotkeys();
            Logger.Error(ex, $"移入回收站失败：{action.Name}");
            AppMessageBox.Show("动作移入回收站失败，动作未被删除。\n" + ex.Message,
                "删除" + actionType, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

   // 第二步：从页面移除并等待页面真正落盘。失败时恢复页面内存与热键，并保留回收站条目（宁可重复也不丢）。
        _globalPage.Actions.Remove(action);
        bool saved = await SavePageAsync();
        if (!saved)
        {
            _globalPage.Actions.Add(action);
            action.Hotkey = oldHotkey;
            RefreshActionHotkeys();
            RefreshPanel();
            try { _recycleBin.Remove(action.Id); } catch (Exception ex) { Logger.Warn($"回滚回收站条目失败：{ex.Message}"); }
            AppMessageBox.Show("动作页保存失败，动作未被删除；请检查磁盘空间或文件占用后重试。",
                "删除" + actionType, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

   // 清掉配置里对该动作的所有引用（轮盘槽位 / 鼠标手势 / 悬浮按钮 / 事件触发 / 最近使用），
   // 否则会留下悬空链接：轮盘那一格空白、手势按了没反应、事件触发指向不存在的动作。
        var cleanup = ActionReferenceCleaner.Purge(_config, action);
        if (cleanup.Changed)
        {
            _floatingButtons?.PruneOrphanWindows();   // 悬浮按钮配置已被清 → 销毁残留窗口
            SaveConfigFireAndForget();
            Logger.Info($"已清理「{action.Name}」的引用：{cleanup.Summary}");
        }

   // 删除后该动作的位置空缺即形成“空洞”，其余动作不前移（位置存于 Action.Position，对 VM 重建免疫）。
        RefreshPanel();
   // 若分组管理窗口同时开着，同步刷新其网格/轮盘并剔除草稿里指向已删动作 Id 的引用
        RefreshOpenGroupManagerBadges();
        _tray.ShowBalloon("RotoPad", $"已移至回收站：{action.Name}（可在托盘『动作回收站』恢复）");
        Logger.Info($"已移入回收站{actionType}：{action.Name}（Id={action.Id}）");
    }

   // ---------------- 面板分组管理 ----------------

   /// <summary>切换当前显示的分组（点击分组标签）。</summary>
    private void OnGroupSelectRequested(object? sender, string? group)
    {
        var target = string.IsNullOrWhiteSpace(group) ? null : group;

   // 隐藏的动作页不接受切换（面板中本就不显示该页）
        if (target is not null && (_globalPage?.IsGroupHidden(target) ?? false))
        {
            Logger.Info($"切换分组：忽略已隐藏的动作页「{target}」");
            return;
        }

        _currentGroup = target;
        if (_panel?.DataContext is QuickPanelViewModel vm)
        {
            vm.SetCurrentGroup(_currentGroup);
        }
        Logger.Info($"切换分组：{(_currentGroup ?? "默认")}（当前格子数={(_panel?.DataContext as QuickPanelViewModel)?.Slots.Count}）");
    }

   // ---------------- 空格新建动作 ----------------

   /// <summary>空格菜单 → 新建简单动作（插入到点击位置）。</summary>
    private void OnSlotNewSimpleRequested(object? sender, (int Row, int Col) pos)
    {
        Logger.Info($"面板：空格菜单→新建简单动作（行{pos.Row}列{pos.Col}）");
        CreateActionAtSlot(pos, isSimple: true);
    }

   /// <summary>空格菜单 → 新建组合动作（插入到点击位置）。</summary>
    private void OnSlotNewComboRequested(object? sender, (int Row, int Col) pos)
    {
        Logger.Info($"面板：空格菜单→新建组合动作（行{pos.Row}列{pos.Col}）");
        CreateActionAtSlot(pos, isSimple: false);
    }

   /// <summary>空格菜单 → 新建文本动作（插入到点击位置）。</summary>
    private void OnSlotNewTextRequested(object? sender, (int Row, int Col) pos)
    {
        Logger.Info($"面板：空格菜单→新建文本动作（行{pos.Row}列{pos.Col}）");
        CreateActionAtSlotText(pos);
    }

   /// <summary>在指定格子位置创建文本动作并打开编辑器。</summary>
    private void CreateActionAtSlotText((int Row, int Col) pos)
    {
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                if (_globalPage is null) return;

                var concrete = new TextAction { Name = "新文本动作", Id = Guid.NewGuid().ToString(), Group = _currentGroup, Icon = "builtin:text" };

                var vm = _panel?.DataContext as QuickPanelViewModel;
                int cols = vm?.Columns ?? _config.PanelColumns;
                int slot = pos.Row * cols + pos.Col;
                var groupActions = _globalPage.Actions
                    .Where(a => (string.IsNullOrWhiteSpace(a.Group) && _currentGroup == null) ||
                                a.Group == _currentGroup)
                    .ToList();
                var used = new HashSet<int>(groupActions.Where(a => a.Position.HasValue).Select(a => a.Position!.Value));
                while (used.Contains(slot)) slot++;

                concrete.Position = slot;
                _globalPage.Actions.Add(concrete);

                OpenTextActionEditor(concrete, isNew: true, nested: _activeSecondaryWindow is not null);
            }

            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   // ---------------- 拖放文件创建动作（钉住模式） ----------------

   /// <summary>
   /// 钉住模式下，用户把文件/程序拖到空格上：直接创建 SimpleAction(LaunchApp)，
   /// 用文件名作动作名、用 IconStore 导入图标，不弹编辑器。
   /// 多个文件依次填入后续空格（或同一格覆盖）。
   /// </summary>
    private void OnFileDroppedOnSlot(object? sender, (SlotModel Slot, string[] Files) args)
    {
        if (_globalPage is null) return;

        var (slot, files) = args;
        var vm = _panel?.DataContext as QuickPanelViewModel;
        Logger.Info($"拖放建动作：目标格子({slot.Row},{slot.Col})，{files.Length}个文件");

        int baseSlot = slot.Row * (vm?.Columns ?? _config.PanelColumns) + slot.Col;
        int idx = 0;
        int failedImports = 0;

        foreach (var filePath in files)
        {
            if (!System.IO.File.Exists(filePath)) continue;

   // 拖入 .rpaction 分享包 → 导入动作而非创建简单动作。
   // 落在**鼠标释放的那一格**，并归入面板当前分组（不再沿用包里的分组）。
            if (string.Equals(System.IO.Path.GetExtension(filePath), ".rpaction", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var imported = ImportActionPackageFile(filePath, baseSlot + idx++, placeAtExactSlot: true);
                    if (!imported.Ok)
                    {
                        failedImports++;
                        continue;
                    }

                    if (imported.ReusedIcon is not null)
                    {
                        ToastService.Show($"图标「{imported.ReusedIcon}」已在图标库中，直接使用", ToastType.Info, 2400);
                    }
                }
                catch (Exception ex)
                {
                    failedImports++;
                    Logger.Error(ex, $"拖入动作包失败：{filePath}");
                }

                continue;
            }

            string fileName = System.IO.Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "新动作";

   // 创建简单动作（LaunchApp 类型）
            var action = new SimpleAction
            {
                Name = fileName,
                Id = Guid.NewGuid().ToString(),
                Group = _currentGroup
            };
            action.Simple.Type = SimpleActionType.LaunchApp;
            action.Simple.Exe = filePath;

   // 尝试从源文件提取图标存入图标库
            string? iconRelPath = IconStore.ImportFromFile(filePath);
            if (iconRelPath is not null)
            {
                action.Icon = iconRelPath;
            }

   // 计算槽位位置（多文件时顺延）
            int targetSlot = baseSlot + idx++;
            var groupActions = _globalPage.Actions
                .Where(a => (string.IsNullOrWhiteSpace(a.Group) && _currentGroup == null) ||
                            a.Group == _currentGroup)
                .ToList();
            var used = new HashSet<int>(groupActions.Where(a => a.Position.HasValue).Select(a => a.Position!.Value));
            while (used.Contains(targetSlot)) targetSlot++;

            action.Position = targetSlot;
            _globalPage.Actions.Add(action);
            Logger.Info($"  → 创建动作「{action.Name}」→ {filePath}（槽位{targetSlot}，图标={iconRelPath ?? "无"}）");
        }

   // 刷新面板显示新建的动作
        if (vm is not null) vm.RebuildSlots();
        RefreshOpenGroupManagerBadges();

   // ★ 之前拖入的文件/.rpaction 只加到内存、未落盘，重启即丢失。
   // 显式持久化动作页，确保新建动作在重启后仍在。
        _ = SavePageAsync();
        ToastService.Show(
            failedImports == 0 ? "已添加动作并保存" : $"已保存，{failedImports} 个动作包导入失败",
            failedImports == 0 ? ToastType.Success : ToastType.Warning, 2200);
    }
}
