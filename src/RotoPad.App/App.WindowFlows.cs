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
    private bool RegisterSecondaryWindow(System.Windows.Window win, bool nested = false)
    {
        if (nested)
        {
            return true;
        }

        if (_activeSecondaryWindow is not null)
        {
            var existing = _activeSecondaryWindow;
            try
            {
   // 钉住的面板保持可见时，先让出置顶位，避免把已有二级窗口再次挡住
                UpdatePanelTopmostForOtherWindows();
                TransientTopmost.BringToFront(existing);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "聚焦已有二级窗口失败");
            }

   // 被挡住的那次点击不再“静默无反应”——明确告诉用户已有窗口开着。
   // 单实例守卫本身是对的（避免弹框叠加），但原来只把旧窗口提到前台，
   // 若旧窗口刚好被别的程序遮住/最小化或用户没注意，就表现为“点了没反应”。
            string openedName = DescribeSecondaryWindow(existing);
            ToastService.Show(
                $"「{openedName}」已打开，请先关闭它再打开新的窗口",
                ToastType.Warning,
                2600);

            Logger.Info($"已有二级窗口「{openedName}」打开，放弃新建并聚焦已存在的窗口");
            return false;
        }

        _activeSecondaryWindow = win;
        _lastSecondaryWindow = win;
   // 钉住面板保持可见时临时让出置顶位，让新打开的二级窗口显示在面板之上
        UpdatePanelTopmostForOtherWindows();
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeSecondaryWindow, win))
            {
                _activeSecondaryWindow = null;
            }

            if (ReferenceEquals(_lastSecondaryWindow, win))
            {
                _lastSecondaryWindow = null;
            }

   // 二级窗口全部关闭后，若钉住面板仍可见则恢复其置顶
            UpdatePanelTopmostForOtherWindows();
        };
        return true;
    }

   /// <summary>
   /// 二级窗口的“人话名称”，用于「XXX 已打开」提示。
   /// 优先用窗口标题（用户能直接对上），标题为空时按类型兜底，最后退到类型名去掉 Window 后缀。
   /// </summary>
    private static string DescribeSecondaryWindow(System.Windows.Window win)
    {
        string? title = null;
        try { title = win.Title; } catch { /* 忽略 */ }
        if (!string.IsNullOrWhiteSpace(title))
        {
            return title!.Trim();
        }

        return win switch
        {
            SettingsWindow => "设置",
            GroupManageWindow => "分组与动作管理",
            RecycleBinWindow => "回收站",
            FloatingButtonManagerWindow => "悬浮按钮管理",
            SimpleActionEditorWindow => "动作编辑器",
            TextActionEditorWindow => "文本动作编辑器",
            ComboEditorWindow => "组合动作编辑器",
            IconManagerWindow => "图标管理",
            _ => win.GetType().Name.Replace("Window", string.Empty)
        };
    }

    private void OpenSettings(string? section = null)
    {
   // 未钉住：保持旧行为隐藏面板；钉住：保留面板并临时让出置顶位（由 RegisterSecondaryWindow 协调）
        HidePanelForExternalWindow();
        UpdatePanelTopmostForOtherWindows();
        _xamlParseErrorCount = 0;

   // 设置窗口已开着（例如从黑名单热键再次唤起）→ 直接切到目标分区并置前。
        if (_activeSecondaryWindow is SettingsWindow opened)
        {
            if (section is not null)
            {
                opened.SelectSection(section);
            }

            TransientTopmost.BringToFront(opened);
            return;
        }

        var w = new SettingsWindow(_config, OnSettingsSaved,
            _globalPage.Groups, _globalPage.Actions.Select(a => a.Name), _globalPage.Actions,
            _allPages, OnEditHotkeyRequested, mainPage: _globalPage, validate: ValidateStaticHotkeys);
        if (!RegisterSecondaryWindow(w))
        {
            return;
        }

        if (section is not null)
        {
            w.SelectSection(section);
        }

   // 重映射热键后，若设置窗口仍打开则重刷一览。
        System.EventHandler? refreshHandler = null;
        refreshHandler = (s, e) =>
        {
            if (w.IsLoaded)
            {
                w.Dispatcher.Invoke(() => w.RefreshHotkeyOverview(_config, _allPages));
            }
        };
        SettingsHotkeyRefreshRequested += refreshHandler;
        w.Closed += (s, e) => { if (refreshHandler is not null) SettingsHotkeyRefreshRequested -= refreshHandler; };

        TransientTopmost.Apply(w);
        w.Show();
    }

   /// <summary>
   /// 面板“悬浮到桌面”请求 → 把该动作钉到桌面。
   /// - 右键菜单来源（SlotRectDip 非空）：浮标放在面板右侧、与所点动作格**同一行**（屏幕右侧放不下改左侧），
   ///   连续悬浮同一面板的动作时自然排成一列、间距近，方便拖动合并分组；
   /// - Alt 拖出来源（SlotRectDip 为空）：按鼠标释放点（若落在面板上则外移到面板旁），
   ///   松手位置邻近已有悬浮按钮时与手动拖拽一样自动吸附合并分组。
   /// 若动作所属分组需切换，这里直接按动作 Id 悬浮（跨页），无需分组上下文。
   /// </summary>
    private void OnFloatRequested(object? sender, (ActionBase Action, System.Windows.Rect? SlotRectDip) args)
    {
        if (_floatingButtons is null) return;

        var (action, slotRect) = args;
        Logger.Info($"面板请求悬浮动作：{action.Name}（{(slotRect.HasValue ? "右键菜单/按动作行对齐" : "Alt 拖出/按释放点吸附")}）");

        System.Windows.Point drop = slotRect.HasValue
            ? ComputeMenuFloatDropPoint(slotRect.Value)
            : ComputeFloatDropPoint(GetCursorWpfPoint());

        _floatingButtons.AddFromAction(action, drop, centerOnCursor: false, snapToNearby: !slotRect.HasValue);
        ToastService.Show($"已悬浮「{action.Name}」到桌面", ToastType.Success);
    }

   /// <summary>
   /// 右键“悬浮到桌面”的落点：与动作格同一水平线、位于面板右侧（间隙 10 DIP）；
   /// 屏幕右侧放不下时改左侧；同一列已被占用时沿列上下寻找空位；两侧都放不下再退回面板下方/上方。
   /// </summary>
    private System.Windows.Point ComputeMenuFloatDropPoint(System.Windows.Rect slotRectDip)
    {
        const double size = 48.0;   // 与 FloatingButtonWindow 默认尺寸一致
        const double gap = 10.0;   // 浮标与面板之间的间距
        const double step = 52.0;  // 沿列避让步长：48 按钮 + 4 间隙

        if (_panel is null || !_panel.IsVisible)
        {
            return new System.Windows.Point(slotRectDip.Left + slotRectDip.Width / 2,
                                            slotRectDip.Top + slotRectDip.Height / 2);
        }

        var pb = _panel.ScreenBounds;   // DIP：Left/Top/Width/Height
        var wa = GetPanelWorkAreaDip();   // 面板所在显示器的 DIP 工作区，而不是永远主屏

   // 与所点动作格同一行（取格子中心 Y，夹到工作区内保证完整显示）
        double cy = slotRectDip.Top + slotRectDip.Height / 2;
        cy = Math.Max(wa.Top + size / 2, Math.Min(cy, wa.Bottom - size / 2));

   // 1) 右侧：原槽位被占时沿列上下找空位
        double rightCenterX = pb.Right + gap + size / 2;
        if (rightCenterX + size / 2 <= wa.Right)
        {
            var free = FindFreeMenuColumnSpot(rightCenterX, cy, wa, size, step);
            if (free.HasValue) return free.Value;
        }

   // 2) 左侧
        double leftCenterX = pb.Left - gap - size / 2;
        if (leftCenterX - size / 2 >= wa.Left)
        {
            var free = FindFreeMenuColumnSpot(leftCenterX, cy, wa, size, step);
            if (free.HasValue) return free.Value;
        }

   // 3) 下方（兜底：左右都放不下）
        double cx = slotRectDip.Left + slotRectDip.Width / 2;
        double belowCenterY = pb.Bottom + gap + size / 2;
        if (belowCenterY + size / 2 <= wa.Bottom)
            return new System.Windows.Point(cx, belowCenterY);

   // 4) 上方
        double aboveCenterY = pb.Top - gap - size / 2;
        if (aboveCenterY - size / 2 >= wa.Top)
            return new System.Windows.Point(cx, aboveCenterY);

   // 兜底层：极端窄屏才触发。
        return new System.Windows.Point(Math.Max(wa.Left + size / 2, Math.Min(rightCenterX, wa.Right - size / 2)), cy);
    }

    /// <summary>沿面板外一列，从原行向下/向上找第一个不与现有悬浮按钮重叠的槽位。</summary>
    private System.Windows.Point? FindFreeMenuColumnSpot(
        double centerX, double preferredCenterY, System.Windows.Rect wa, double size, double step)
        => FindFreeMenuColumnSpotCore(centerX, preferredCenterY, wa, size, step,
            rect => _floatingButtons is null || _floatingButtons.IsRectFree(rect));

    internal static System.Windows.Point? FindFreeMenuColumnSpotCore(
        double centerX, double preferredCenterY, System.Windows.Rect wa, double size, double step,
        Func<System.Windows.Rect, bool> isFree)
    {
        int maxSteps = (int)Math.Ceiling(wa.Height / step) + 1;
        bool TryAt(double centerY, out System.Windows.Point point)
        {
            point = new System.Windows.Point(centerX, centerY);
            if (centerY - size / 2 < wa.Top - 0.01 || centerY + size / 2 > wa.Bottom + 0.01)
                return false;
            return isFree(new System.Windows.Rect(centerX - size / 2, centerY - size / 2, size, size));
        }

        if (TryAt(preferredCenterY, out var preferred)) return preferred;
        for (int n = 1; n <= maxSteps; n++)
        {
            if (TryAt(preferredCenterY + n * step, out var down)) return down;
            if (TryAt(preferredCenterY - n * step, out var up)) return up;
        }

        return null;
    }

    /// <summary>
    /// 取窗口所在显示器的实际工作区（DIP）。SystemParameters.WorkArea 永远是主屏工作区；
    /// 这里用窗口真实 DPI + Screen.FromPoint 取面板所在显示器，避免副屏坐标被夹回主屏。
    /// </summary>
    private System.Windows.Rect GetPanelWorkAreaDip()
    {
        if (_panel is not null)
        {
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(_panel).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    var (sx, sy) = NativeMethods.GetScale(hwnd);
                    if (sx <= 0) sx = 1;
                    if (sy <= 0) sy = 1;
                    double w = _panel.ActualWidth > 0 ? _panel.ActualWidth : _panel.Width;
                    double h = _panel.ActualHeight > 0 ? _panel.ActualHeight : _panel.Height;
                    var pt = new NativeMethods.POINT
                    {
                        x = (int)Math.Round((_panel.Left + w / 2) * sx),
                        y = (int)Math.Round((_panel.Top + h / 2) * sy)
                    };
                    var area = System.Windows.Forms.Screen.FromPoint(
                        new System.Drawing.Point(pt.x, pt.y)).WorkingArea;
                    return new System.Windows.Rect(area.Left / sx, area.Top / sy, area.Width / sx, area.Height / sy);
                }
            }
            catch
            {
                // 窗口尚未创建或显示器信息不可用：退回主屏工作区。
            }
        }

        return System.Windows.SystemParameters.WorkArea;
    }

   /// <summary>
   /// 计算“悬浮到桌面”的落点：若光标/拖出落点压在面板矩形上（含边距），则把浮标移到面板之外，
   /// 优先右侧、其次左侧、再下方、再上方，并夹到屏幕工作区内；落点本就在面板外（如 Alt 拖出）则原样返回。
   /// 用于修正“右键/Alt 拖拽不应关闭面板，而应移到面板外”。
   /// </summary>
    private System.Windows.Point ComputeFloatDropPoint(System.Windows.Point requested)
    {
        const double size = 48.0;   // 与 FloatingButtonWindow 默认尺寸一致
        const double gap = 10.0;   // 浮标与面板之间的间距

   // 面板不可见（如已隐藏）时直接用请求点（通常已是桌面坐标）。
        if (_panel is null || !_panel.IsVisible)
            return requested;

        var pb = _panel.ScreenBounds;   // DIP：Left/Top/Width/Height
        var wa = GetPanelWorkAreaDip();   // 面板所在显示器的 DIP 工作区

   // 请求点已在面板外侧（含边距）→ 原样放置（Alt 拖出即此情形）。
        bool inside = requested.X >= pb.Left - gap && requested.X <= pb.Right + gap
                      && requested.Y >= pb.Top - gap && requested.Y <= pb.Bottom + gap;
        if (!inside)
            return requested;

   // 请求点在面板内（右键“悬浮到桌面”）：竖向对齐到点击行，外移到面板旁。
        double cy = Math.Max(pb.Top + size / 2, Math.Min(requested.Y, pb.Bottom - size / 2));

   // 1) 右侧
        double rightCenterX = pb.Right + gap + size / 2;
        if (rightCenterX + size / 2 <= wa.Right)
            return new System.Windows.Point(rightCenterX, cy);

   // 2) 左侧
        double leftCenterX = pb.Left - gap - size / 2;
        if (leftCenterX - size / 2 >= wa.Left)
            return new System.Windows.Point(leftCenterX, cy);

   // 3) 下方
        double belowCenterY = pb.Bottom + gap + size / 2;
        if (belowCenterY + size / 2 <= wa.Bottom)
            return new System.Windows.Point(requested.X, belowCenterY);

   // 4) 上方
        double aboveCenterY = pb.Top - gap - size / 2;
        if (aboveCenterY - size / 2 >= wa.Top)
            return new System.Windows.Point(requested.X, aboveCenterY);

   // 兜底层：极端窄屏才触发，原样返回。
        return requested;
    }

   /// <summary>
   /// 按当前 <c>_config</c> 重建悬浮按钮管理器（启动与恢复配置后共用）。
   /// 管理器按引用持有 AppConfig（按钮列表 <c>FloatingButtons.Items</c> 只在内存里，不落盘），
   /// 所以凡是换了配置实例（恢复配置）都必须重建，否则新加的按钮会进到旧配置的列表里去。
   /// </summary>
    private void RebuildFloatingButtons()
    {
        DisposeFloatingButtons();

        _floatingButtons = new FloatingButtonManager(_config, new FloatingButtonAppHooks
        {
            ResolveAction = ResolveActionById,
            RunAction = (a, hwnd) => ExecuteActionAsync(a, hwnd, null),
            EditAction = a => OpenActionEditor(a),
            CurrentProcessName = () => _contextSvc?.CurrentProcessName,
            ResolveInputTarget = ResolveInputTargetWindow,
            OpenManager = () => OpenFloatingManager()
        });
        _floatingButtons.Apply();
    }

   /// <summary>销毁全部悬浮按钮窗口（按钮窗口按 Id 缓存着动作与条目，配置实例要换掉时必须先释放）。</summary>
    private void DisposeFloatingButtons()
    {
        try
        {
            _floatingButtons?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn($"释放悬浮按钮管理器失败：{ex.Message}");
        }

        _floatingButtons = null;
    }

   /// <summary>打开悬浮按钮管理窗口（列出 / 删除 / 绑定进程 / 切换标签）。</summary>
    private void OpenFloatingManager()
    {
        if (_floatingButtons is null) return;

        var w = new FloatingButtonManagerWindow(_floatingButtons);
        if (!RegisterSecondaryWindow(w))
        {
            return;
        }

        TransientTopmost.Apply(w);
        w.Show();
    }

   /// <summary>取当前光标位置，转为 WPF 屏幕坐标（DIP，与窗口 Left/Top 同一坐标系）。</summary>
    private static System.Windows.Point GetCursorWpfPoint()
    {
        if (NativeMethods.GetCursorPos(out NativeMethods.POINT p))
        {
   // 按光标所在显示器 DPI 换算。原 Graphics.FromHwnd(IntPtr.Zero) 在 PMv2 下恒返回 96，
   // 高 DPI 下会把物理像素原样当 DIP 用（“悬浮到桌面”落点偏移）。
            var (sx, sy) = NativeMethods.GetScaleForPoint(p);
            return new System.Windows.Point(p.x / sx, p.y / sy);
        }

        return new System.Windows.Point(0, 0);
    }

   /// <summary>
   /// 设置-热键页点击「修改」：捕获新组合键，按用途回写到配置/动作，保存并重刷热键一览与注册。
   /// 重映射入口。
   /// </summary>
    private void OnEditHotkeyRequested(HotkeyRow row)
    {
        if (row is null || !row.CanEdit)
        {
            return;
        }

        var dlg = new HotKeyCaptureWindow(row.Combo ?? string.Empty, allowNoModifier: false);
   // 设置窗口可能已释放 Topmost；子对话框用 Owner + 临时置顶，避免落到父窗后面。
        TransientTopmost.Apply(dlg, _lastSecondaryWindow as Window);
        if (dlg.ShowDialog() != true)
        {
            return; // 取消
        }

        string? newCombo = dlg.ResultCombo; // null=取消, ""=清除, 否则新组合

   // 保存前预校验——先查 RotoPad 内部冲突，再查系统/其它程序占用。
   // 任一命中则中止保存并保留原值，避免写入一个无法注册的热键（之前只会静默失败 + 仅记日志）。
        if (!string.IsNullOrEmpty(newCombo))
        {
   // 未变更：直接走写回，无需校验。
            if (string.Equals(newCombo, row.Combo, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string? internalConflict = FindInternalConflictWith(newCombo, row.Kind, row.OwnerId);
            if (internalConflict is not null)
            {
                ToastService.Show($"该快捷键与「{internalConflict}」重复，请另选", ToastType.Error, 3000);
                Logger.Warn($"热键修改取消：{newCombo} 与「{internalConflict}」内部重复");
                return;
            }

            if (!_hotkey.TryProbe(newCombo))
            {
                ToastService.Show($"快捷键 {newCombo} 已被其它程序占用，请另选", ToastType.Error, 3000);
                Logger.Warn($"热键修改取消：{newCombo} 被系统/其它程序占用");
                return;
            }
        }

        switch (row.Kind)
        {
            case HotkeyEntryKind.Panel:
                _config.Hotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.RadialMenu:
                _config.RadialMenuHotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.ContextMenu:
                _config.ContextMenu ??= new ContextMenuConfig();
                _config.ContextMenu.Hotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.Launcher:
                _config.LauncherHotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.Blacklist:
                _config.BlacklistHotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.EmergencyStop:
                _config.EmergencyStopHotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            case HotkeyEntryKind.ExtensionPage:
                var page = _allPages.FirstOrDefault(p => p.Id == row.OwnerId);
                if (page is not null)
                {
                    page.ExtendedHotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
   // 热键一览里改入口热键也要落盘页面，否则重启丢失。
                    _ = SavePageAsync();
                }
                break;
            case HotkeyEntryKind.Action:
                var action = FindActionById(row.OwnerId);
                if (action is not null) action.Hotkey = string.IsNullOrEmpty(newCombo) ? null : newCombo;
                break;
            default:
                return;
        }

        SaveConfigFireAndForget();
        ApplyTrigger();
        ToastService.Show("已更新热键，已重新注册", ToastType.Success, 1500);

   // 若设置窗口仍打开，重刷一览。
        SettingsHotkeyRefreshRequested?.Invoke(this, System.EventArgs.Empty);
   // 动作快捷键/位置键在面板格子上有显示，同步刷新（含仍打开的分组管理窗口）
        RefreshPanel();
        RefreshOpenGroupManagerBadges();
    }

   /// <summary>App 在重映射热键后触发，设置窗口据此重刷一览。</summary>
    public event System.EventHandler? SettingsHotkeyRefreshRequested;

   /// <summary>打开图标管理面板（设置页入口）。</summary>
    private void OpenIconManager()
    {
        HidePanelForExternalWindow();
        UpdatePanelTopmostForOtherWindows();
        _xamlParseErrorCount = 0;
        var w = new IconManagerWindow();
        TransientTopmost.Apply(w, _lastSecondaryWindow as Window);
        w.ShowDialog();
    }

    private void OpenGroupManage(bool selectRadialTab = false)
    {
   // 未钉住：保持旧行为隐藏面板；钉住：保留面板并临时让出置顶位（由 RegisterSecondaryWindow 协调）
        HidePanelForExternalWindow();
        UpdatePanelTopmostForOtherWindows();
        _xamlParseErrorCount = 0;
        var w = new GroupManageWindow(_globalPage, _config, OnGroupManageSavedAsync, _recycleBin,
            radialCfg: _config.Radial, availableActions: _globalPage.Actions,
            onAppearanceChanged: ApplyPanelAppearance, openIconManager: OpenIconManager);
        if (!RegisterSecondaryWindow(w))
        {
            return;
        }

   // 若要求跳到轮盘区域，在 Show 后滚动（确保可视化树就绪）
        if (selectRadialTab)
        {
            w.Loaded += (_, _) => w.ScrollToRadial();
        }

   // 接线：分组管理窗口中新建/编辑动作的事件（嵌套子编辑器，不受单实例限制）
        w.ActionCreated += (_, tuple) =>
        {
            var (action, group) = tuple;
            if (action is SimpleAction sa)
                OpenSimpleActionEditor(sa, isNew: true, nested: true);
            else if (action is ComboAction ca)
                OpenComboEditor(ca, isNew: true, nested: true);
            else if (action is TextAction ta)
                OpenTextActionEditor(ta, isNew: true, nested: true);
        };

        w.ActionEditRequested += (_, tuple) =>
        {
            var (action, _) = tuple;
            if (action is SimpleAction sa)
                OpenSimpleActionEditor(sa, isNew: false, nested: true);
            else if (action is ComboAction ca)
                OpenComboEditor(ca, isNew: false, nested: true);
            else if (action is TextAction ta)
                OpenTextActionEditor(ta, isNew: false, nested: true);
        };

   // 动作右键「设置快捷键… / 设置位置键…」：复用中键面板同一套捕获与校验逻辑（owner 为分组管理窗口）
        w.SetHotkeyRequested += (_, action) =>
        {
            Logger.Info($"分组管理：设置快捷键：{action.Name}");
            EditActionHotkey(action, w);
        };

        w.SetPositionKeyRequested += (_, action) =>
        {
            Logger.Info($"分组管理：设置位置键：{action.Name}");
            EditActionPositionKey(action, w);
        };

   // 分组管理窗口里改动动作页（拖拽/删除/改名/显隐/新建等）即时同步到仍打开（钉住）的动作面板，
   // 避免管理工作台与面板各显示一份旧数据。
        w.ActionPageChanged += (_, _) => RefreshPanelIfVisible();

   // .rpaction 分享包拖入分组管理窗口的动作页 → 经 ImportActionPackageFile 正确导入
   // （GroupManageWindow._page 与 _globalPage 为同一引用，导入后窗口即时同步显示，关窗时 OnGroupManageSaved 再落盘）。
        w.ActionPackageFilesDropped += (_, t) =>
        {
            if (_globalPage is null) return;
            int ok = 0, fail = 0;
            foreach (var f in t.Files)
            {
                try
                {
                    var imported = ImportActionPackageFile(f, 0);
                    if (imported.Ok)
                    {
                        ok++;
                    }
                    else
                    {
                        fail++;
                    }

                    if (imported.ReusedIcon is not null)
                    {
                        ToastService.Show($"图标「{imported.ReusedIcon}」已在图标库中，直接使用", ToastType.Info, 2400);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"分组管理导入动作失败：{f}");
                    fail++;
                }
            }
            if (ok > 0)
            {
                _ = SavePageAsync();
                SaveConfigFireAndForget();
                RefreshPanel();
            }
            if (fail == 0)
                ToastService.Show($"已导入 {ok} 个动作", ToastType.Success, 2000);
            else
                ToastService.Show($"已导入 {ok} 个，{fail} 个失败", ToastType.Warning, 2500);
        };

        TransientTopmost.Apply(w);
        w.Show();
    }

    /// <summary>把面板侧对快捷键/位置键的修改同步到仍打开的分组管理窗口。</summary>
    private void RefreshOpenGroupManagerBadges()
    {
        if (System.Windows.Application.Current is null) return;
        foreach (System.Windows.Window window in System.Windows.Application.Current.Windows)
        {
            if (window is GroupManageWindow gm)
            {
                gm.RefreshActionBadges();
            }
        }
    }

    private async Task<bool> OnGroupManageSavedAsync(ActionPage page, bool commitConfig)
    {
        _globalPage = page;
        bool saved = await SavePageAsync();

   // 取消只丢弃轮盘/手势草稿，但运行配置可能已因动作删除/外观预览发生合法修改，关闭时仍要落盘
        SaveConfigFireAndForget();
        if (commitConfig)
        {
   // ★ 轮盘槽位/子动作/手势配置保存在 _config 中，保存并关闭时统一落盘一次
   //    （子动作与轮盘编辑窗口内不再每次改动写盘），否则重启后丢失（#209）
   // ★ 分组管理窗口里可改「轮盘菜单全局热键 / 启用状态」，保存后必须重注册热键——
   //   此前这里只落盘配置不调用 ApplyTrigger，导致运行中仍是旧热键生效（清空后旧热键也还能触发），
   //   直到重启或去设置页保存一次才刷新。
            ApplyTrigger();
        }

   // 窗口内删除动作时配置里的悬浮按钮条目已被清掉，这里把残留窗口一并关掉（动作页改动即时生效）
        _floatingButtons?.PruneOrphanWindows();
        RefreshPanel();
        return saved;
    }

   /// <summary>
   /// 分组管理窗口里调整了动作面板的风格/透明度 → 立即应用到面板（不必等窗口关闭落盘）。
   /// 与 <c>RefreshPanel</c> 内的外观应用步骤保持一致。
   /// </summary>
    private void ApplyPanelAppearance()
    {
        if (_panel is null) return;
        _panel.ApplyTheme(PanelStyles.Resolve(_config.PanelStyle));
        _panel.Opacity = _config.PanelOpacity;
    }
}
