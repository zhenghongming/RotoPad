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
   // ==================== 上下文右键菜单（光标处竖向动作列表） ====================

   /// <summary>在光标处弹出上下文右键菜单，按当前应用上下文独立解析目标分组并按 Position 排序展示。</summary>
    private void ShowContextMenuAtCursor(System.Drawing.Point? at = null)
    {
        if (_globalPage is null || !_config.ContextMenu.Enabled)
        {
            return;
        }

   // 独立解析当前应用进程对应的上下文规则（不复用动作面板的 _currentGroup）：
   // 当应用未配置上下文规则（或目标分组不存在/已隐藏）时，始终回到「默认分组」，
   // 避免上次动作面板停留在第二页时上下文菜单跟着显示第二页动作。
        string? processName = ResolveContextMenuProcessName(at);
        string? group = ContextPageMatcher.ResolveContextMenuGroup(processName, _config.ContextPages, _globalPage);
        var actions = ContextPageMatcher.SelectContextMenuActions(_globalPage, group);

        string groupLabel = string.IsNullOrEmpty(group) ? "默认" : group!;
        string header = string.IsNullOrWhiteSpace(processName)
            ? groupLabel
            : $"{groupLabel} · {processName}";

        if (_contextMenu is null)
        {
            _contextMenu = new ContextMenuWindow();
            _contextMenu.ActionInvoked += OnContextMenuActionInvoked;
            _contextMenu.RequestClose += (_, _) => HideContextMenu();
            _contextMenu.Closed += (_, _) => _contextMenu = null;
        }

        _contextMenu.Bind(actions, header);
        _contextMenu.PositionAt();
        new System.Windows.Interop.WindowInteropHelper(_contextMenu).EnsureHandle();
        _contextMenu.Show();
        _contextMenu.Activate(); // 确保获得键盘焦点，使 ESC/方向键可用
        Logger.Info($"弹出上下文右键菜单（分组={groupLabel}，动作数={actions.Count}）");
    }

   /// <summary>
   /// 解析上下文右键菜单呼出瞬间的目标进程名：
   /// 右键触发取光标下窗口进程，热键触发取当前前台窗口进程；
   /// 若命中本程序自身或无权限读取，则回退到 ContextPageService 记录的最近外部进程。
   /// </summary>
    private string? ResolveContextMenuProcessName(System.Drawing.Point? at)
    {
        string proc = at.HasValue
            ? ForegroundWindowHelper.GetWindowAtPoint(at.Value).ProcessName
            : ForegroundWindowHelper.GetForeground().ProcessName;

        if (string.IsNullOrWhiteSpace(proc))
        {
            proc = _contextSvc?.CurrentProcessName ?? string.Empty;
        }

        return string.IsNullOrWhiteSpace(proc) ? null : proc;
    }

   /// <summary>归一化分组名：空白视为默认分组(null)。</summary>
    private static string? NormalizeGroup(string? group) => string.IsNullOrWhiteSpace(group) ? null : group;

    private void HideContextMenu() => _contextMenu?.Hide();

   /// <summary>上下文菜单条目被点击：关闭菜单并执行动作（目标窗口为呼出前的前台窗口）。</summary>
    private async void OnContextMenuActionInvoked(object? sender, ActionBase action)
    {
        HideContextMenu();
        _lastForegroundHwnd = NativeMethods.GetForegroundWindow();
        await ExecuteActionAsync(action);
    }

   // ---------------- 全局动作搜索启动器 ----------------

    private void ShowActionLauncher()
    {
        if (_globalPage is null)
        {
            return;
        }

   // 若已打开则聚焦并直接返回，避免重复实例叠加。
        if (_actionLauncher is { IsVisible: true })
        {
            _actionLauncher.Activate();
            return;
        }

   // 捕获“呼出前”的前台窗口作为动作执行目标（搜索框会抢焦点，故须在 Show 前记录）。
        _lastForegroundHwnd = NativeMethods.GetForegroundWindow();

        _actionLauncher = new ActionLauncherWindow(_globalPage.Actions, _config.RecentActionIds);
        _actionLauncher.ActionInvoked += OnLauncherActionInvoked;
        _actionLauncher.RequestClose += (_, _) => CloseLauncher();
        _actionLauncher.Closed += (_, _) => _actionLauncher = null;
        _actionLauncher.PositionAt();
        new System.Windows.Interop.WindowInteropHelper(_actionLauncher).EnsureHandle();
        _actionLauncher.Show();
        _actionLauncher.Activate(); // 确保 Topmost+None 风格窗口获得键盘焦点（ESC/方向键依赖）
        Logger.Info("弹出全局动作搜索启动器");
    }

   /// <summary>启动器选中动作：关闭启动器并以呼出前的前台窗口为目标执行动作。</summary>
    private async void OnLauncherActionInvoked(object? sender, ActionBase action)
    {
        RecordRecentAction(action.Id);
        CloseLauncher();
        await ExecuteActionAsync(action);
    }

   /// <summary>
   /// 记录最近使用动作（MRU）：去重并置顶，超出 <see cref="ActionSearch.MaxRecentIds"/> 丢弃最旧，
   /// 随后异步落盘（不影响执行反馈的及时性）。
   /// </summary>
    private void RecordRecentAction(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        var recent = _config.RecentActionIds;
        recent.RemoveAll(x => x == id);
        recent.Insert(0, id);
        while (recent.Count > ActionSearch.MaxRecentIds)
        {
            recent.RemoveAt(recent.Count - 1);
        }

        SaveConfigFireAndForget();
    }

    private void CloseLauncher()
    {
        if (_actionLauncher is null)
        {
            return;
        }

   // 防止重复关闭（Deactivated 可在 Close() 过程中再次触发 RequestClose → CloseLauncher）。
   // WPF 在 InternalClose 期间若收到 WmActivate 等，会抛 InvalidOperationException:
   // "在窗口关闭期间，无法将可见性设置为可见"。
        var w = _actionLauncher;
        _actionLauncher = null; // 先置空防止重入
        w.ActionInvoked -= OnLauncherActionInvoked;
        try { w.Close(); }
        catch (InvalidOperationException) { /* 正在关闭中，忽略 */ }
    }

   /// <summary>
   /// 切换轮盘菜单（指针模式）：若已显示则隐藏；否则构建三圈动作并在当前光标处弹出。
   /// 由全局热键或面板「打开轮盘菜单」调用；交互为悬停/点击/数字键选择。
   /// </summary>
}
