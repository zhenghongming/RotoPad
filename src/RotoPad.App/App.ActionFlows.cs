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
    private void OpenEditorDeferred(Action action)
    {
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp is null)
        {
            Logger.Warn("OpenEditorDeferred：Application.Dispatcher 为 null，直接执行打开动作");
            try { action(); }
            catch (Exception ex) { Logger.Error(ex, "OpenEditorDeferred：无 Dispatcher 时直接执行异常"); }
            return;
        }

        int seq = ++_editorOpenSeq;
        Logger.Info($"OpenEditorDeferred[{seq}]：已排程（两阶段延迟，等待 ContextMenu 模态循环退出）");
        disp.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
        {
            Logger.Info($"OpenEditorDeferred[{seq}]：① 第一阶段 ContextIdle 触发（ContextMenu 应已关闭）");
            disp.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Logger.Info($"OpenEditorDeferred[{seq}]：② 第二阶段 ApplicationIdle 触发，开始执行打开动作");
                try
                {
                    action();
                    Logger.Info($"OpenEditorDeferred[{seq}]：打开动作执行完毕");
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"OpenEditorDeferred[{seq}]：延迟执行打开动作时异常");
                }
            }));
        }));
    }

   /// <summary>右键“编辑组合动作”：打开可视化编辑器。</summary>
    private void OnEditRequested(object? sender, ComboAction action)
    {
        Logger.Info($"菜单：点击「编辑组合动作」：{action.Name}");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                OpenComboEditor(action, isNew: false, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>右键“编辑动作”：打开简单动作编辑器。</summary>
    private void OnEditSimpleRequested(object? sender, SimpleAction action)
    {
        Logger.Info($"菜单：点击「编辑动作」：{action.Name}");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                OpenSimpleActionEditor(action, isNew: false, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>右键“编辑文本动作”：打开文本动作编辑器。</summary>
    private void OnEditTextRequested(object? sender, TextAction action)
    {
        Logger.Info($"菜单：点击「编辑文本动作」：{action.Name}");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                OpenTextActionEditor(action, isNew: false, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>右键“新建简单动作”：新增一个空简单动作并打开编辑器。</summary>
    private void OnNewSimpleRequested(object? sender, EventArgs e)
    {
        Logger.Info("菜单：点击「新建简单动作」");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                var newAction = new SimpleAction { Name = "新动作", Id = Guid.NewGuid().ToString() };
                _globalPage.Actions.Add(newAction);
                OpenSimpleActionEditor(newAction, isNew: true, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>打开简单动作编辑器：以克隆方式编辑，仅保存时落盘；isNew 时取消则回滚。
   /// nested=true 表示由分组管理等已有二级窗口内部弹出，不受单实例限制。</summary>
    private void OpenSimpleActionEditor(SimpleAction action, bool isNew, bool nested = false)
    {
        var vm = new SimpleActionEditorViewModel(action);
        vm.PersistAsync = () => SavePageAsync();
        var win = new SimpleActionEditorWindow(vm);
        EditorDialogRunner.Show(win, () => vm.WasSaved, isNew,
            () => _globalPage?.Actions.Remove(action), nested,
            RegisterSecondaryWindow, () => _activeSecondaryWindow, "简单动作", action.Name);
    }

   /// <summary>打开文本动作编辑器：以克隆方式编辑，仅保存时落盘；isNew 时取消则回滚。
   /// nested=true 表示由分组管理等已有二级窗口内部弹出，不受单实例限制。</summary>
    private void OpenTextActionEditor(TextAction action, bool isNew, bool nested = false)
    {
        var vm = new TextActionEditorViewModel(action);
        vm.PersistAsync = () => SavePageAsync();
        var win = new TextActionEditorWindow(vm);
        EditorDialogRunner.Show(win, () => vm.WasSaved, isNew,
            () => _globalPage?.Actions.Remove(action), nested,
            RegisterSecondaryWindow, () => _activeSecondaryWindow, "文本动作", action.Name);
    }

   /// <summary>右键“新建组合动作”：新增一个空组合并打开编辑器。</summary>
    private void OnNewRequested(object? sender, EventArgs e)
    {
        Logger.Info("菜单：点击「新建组合动作」");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                var newCombo = new ComboAction { Name = "新组合动作", Id = Guid.NewGuid().ToString(), Icon = "builtin:folder" };
                _globalPage.Actions.Add(newCombo);
                OpenComboEditor(newCombo, isNew: true, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>右键“新建文本动作”：新增一个空文本动作并打开编辑器。</summary>
    private void OnNewTextRequested(object? sender, EventArgs e)
    {
        Logger.Info("菜单：点击「新建文本动作」");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                var newText = new TextAction { Name = "新文本动作", Id = Guid.NewGuid().ToString(), Icon = "builtin:text" };
                _globalPage.Actions.Add(newText);
                OpenTextActionEditor(newText, isNew: true, nested: _activeSecondaryWindow is not null);
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>面板右键“设置快捷键…”：打开捕获框，按结果设置/清除该动作的全局快捷键。</summary>
    private void OnSetHotkeyRequested(object? sender, ActionBase action)
    {
        Logger.Info($"菜单：点击「设置快捷键」：{action.Name}");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                EditActionHotkey(action, GetPanelActionDialogOwner());
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>
   /// 弹出快捷键捕获框并按结果设置/清除动作全局快捷键。
   /// 中键面板与「分组与动作管理」右键菜单共用，只是 owner 不同。
   /// </summary>
    private void EditActionHotkey(ActionBase action, Window? owner)
    {
        try
        {
            var dlg = new HotKeyCaptureWindow(action.Hotkey);
            TransientTopmost.Apply(dlg, owner);

            Logger.Info("快捷键捕获框：即将 ShowDialog");
            bool? result = dlg.ShowDialog();
            Logger.Info($"快捷键捕获框：ShowDialog 返回 {result}");
            if (result == true)
            {
                SetActionHotkey(action, dlg.ResultCombo); // 可能是 null/空（清除）或新组合
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "打开快捷键捕获框失败");
        }
    }

   /// <summary>面板右键「设置位置键…」：捕获无修饰键单键（如 1/A/F1）作为扩展模式位置键。</summary>
    private void OnSetPositionKeyRequested(object? sender, ActionBase action)
    {
        Logger.Info($"菜单：点击「设置位置键」：{action.Name}");
        OpenEditorDeferred(() =>
        {
            using (BeginPanelDialogScope())
            {
                EditActionPositionKey(action, GetPanelActionDialogOwner());
            }
            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>
   /// 弹出位置键捕获框并写入动作的扩展模式位置键。
   /// 中键面板与「分组与动作管理」右键菜单共用，只是 owner 不同。
   /// </summary>
    private void EditActionPositionKey(ActionBase action, Window? owner)
    {
        try
        {
            var dlg = new HotKeyCaptureWindow(action.PositionKey, allowNoModifier: true);
            TransientTopmost.Apply(dlg, owner);

            if (dlg.ShowDialog() == true)
            {
   // 空字符串 = 清除；其它为具体位置键（无修饰键单键）
                action.PositionKey = string.IsNullOrEmpty(dlg.ResultCombo) ? null : dlg.ResultCombo;
                _ = SavePageAsync();
                RefreshPanel();
                RefreshOpenGroupManagerBadges();
                _tray.ShowBalloon("RotoPad",
                    string.IsNullOrEmpty(action.PositionKey)
                        ? $"已清除「{action.Name}」的位置键"
                        : $"已为「{action.Name}」设置位置键 {HotkeyParser.FormatForDisplay(action.PositionKey)}");
                Logger.Info($"动作「{action.Name}」位置键 -> {action.PositionKey ?? "(无)"}");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "打开位置键捕获框失败");
        }
    }
    private void OpenComboEditor(ComboAction action, bool isNew, bool nested = false)
    {
        var vm = new ComboEditorViewModel(_globalPage, action, _registry);
   // 走统一保存管线（自动备份 / 热键重注册 / 退出等待 / 失败提示），不再让编辑器自己写页面文件
        vm.PersistAsync = () => SavePageAsync();
        vm.RolledBack = RefreshActionHotkeys;
        var win = new ComboEditorWindow(vm);
        EditorDialogRunner.Show(win, () => vm.WasSaved, isNew,
            () => _globalPage?.Actions.Remove(action), nested,
            RegisterSecondaryWindow, () => _activeSecondaryWindow, "组合动作", action.Name);
    }

    private async void OnActionInvoked(object? sender, ActionBase action)
    {
        bool expandable = ActionTraits.IsExpandable(action);

        if (expandable)
        {
   // 展开型动作保留面板，锚点定位到该格子；选完后按你的规则关闭（钉住态除外）。
   // 文本列表同样按锚点弹出，两个宿主都设一次（只有对应类型会真正消费）。
            _panel!.IsPopupOpen = true;
            var anchor = _panel.GetSlotAnchor(action);
            _folderListPresenter.SetNextAnchor(anchor);
            _textListPresenter.SetNextAnchor(anchor);
        }
        else if (!_panel!.IsPinned)
        {
   // 钉住状态下执行动作不关闭面板（用户可连续触发多个动作）
            _panel.Hide();
        }

        try
        {
            await ExecuteActionAsync(action);
        }
        finally
        {
            if (expandable)
            {
                _panel!.IsPopupOpen = false;

   // ★ 只查「本次动作类型」对应的宿主：两个标志各自独立，
   //   若混用会让上一次文件夹列表的结果误关本次的文本面板。
                bool picked = action is SimpleAction sa
                    ? sa.Simple.Type switch
                    {
                        SimpleActionType.OpenFolderList => _folderListPresenter.LastPickWasMade,
                        SimpleActionType.SendText => _textListPresenter.LastPickWasMade,
                        _ => false
                    }
                    : false;

                if (picked && !_panel.IsPinned)
                {
                    _panel.Hide();
                }
            }
        }
    }

   /// <summary>
   /// 执行动作（面板点击或动作热键共用）：
   /// 把键盘焦点送回“目标窗口”（面板是非激活的，目标程序通常仍在前台），
   /// 再调用执行器。组合动作的 Notify 走托盘气泡。
   /// </summary>
    private async Task ExecuteActionAsync(ActionBase action)
    {
        await ExecuteActionAsync(action, _lastForegroundHwnd, null);
    }

   /// <summary>执行动作；targetHwnd 为发送按键的目标窗口，IntPtr.Zero 表示由模拟器取当前前台窗口。</summary>
    private async Task ExecuteActionAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput = null, bool interactive = true, string? @params = null)
    {
        try
        {
   // 面板是非激活窗口，目标程序（如记事本）通常仍保持前台焦点；
   // 但万一焦点发生变化（例如用户中途 Alt+Tab），这里兜底把焦点送回去，
   // 确保 SendKeys/SendText 一定落到正确的程序。
   // 目标**已经**是前台窗口就别动焦点。
   // 以前无条件 TrySetForeground：Chrome/Edge 会把 SetFocus(顶层窗口) 解释成“去地址栏”，
   // 于是网页里选中的文字被地址栏 URL 顶掉，Everything 搜的始终是网址。
            if (targetHwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() != targetHwnd)
            {
   // 目标不在前台（例如用户中途 Alt+Tab）才恢复；即便失败也不影响发送，
   // 因为 KeyboardSimulator 现在直接把按键发到目标窗口的聚焦子控件。
                bool focused = FocusHelper.TrySetForeground(targetHwnd);
                Logger.Info(focused
                    ? $"已恢复目标窗口焦点（{(int)targetHwnd}）"
                    : $"未能恢复目标窗口焦点（{(int)targetHwnd}），将直发窗口");
                await System.Threading.Tasks.Task.Delay(30); // 等焦点落定
            }
            else if (targetHwnd != IntPtr.Zero)
            {
                Logger.Info($"目标窗口 0x{targetHwnd.ToInt64():X} 已是前台，不改动键盘焦点（保留程序内选区）");
            }

            if (action is not null)
            {
                Logger.Info($"执行动作：{action.Name}");
                await _launcher.ExecuteAsync(action, targetHwnd, eventOutput, interactive, @params);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"执行动作「{action?.Name}」失败");
        }
    }

   /// <summary>
   /// 二级管理窗口单实例化守卫。
   /// 顶层二级窗口（设置 / 分组管理 / 新建(简单|组合)动作 / 回收站）同一时刻只允许一个打开；
   /// 若已有另一个处于打开状态，则把已存在的窗口提到前台（必要时还原最小化）并返回 false，
   /// 调用方应放弃新建，从而避免重复弹框叠加、且在无任务栏图标时也能靠“重复点击聚焦”找回已开窗口。
   /// nested=true 表示由已有二级窗口内部弹出的子编辑器（如分组管理里新建动作），不受单实例限制。
   /// 注册成功的顶层窗口会在关闭时自动清空引用，并把 _lastSecondaryWindow 同步指向它（供 Automation/IconManager 设 Owner）。
   /// </summary>
}
