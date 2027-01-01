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
   // ==================== 轮盘菜单「按住鼠标键并移动」手势 ====================

   /// <summary>
   /// 处理轮盘触发键的按下/抬起。返回 true 表示已处理（事件被吞掉）；
   /// false 表示不属于轮盘手势（交回主流程，如中键面板逻辑）。
   /// 设计要点（与中键面板一致的「吞下+短按重放」范式，避免操作系统鼠标键状态失同步）：
   /// ① 按下即吞掉并启动轮询；② 一旦移动超过阈值则弹出轮盘并吞掉后续抬起（不向系统投递
   ///    抬起，因此系统从未收到按下/抬起，既不会出现右键菜单、也不会让系统误以为按键仍按住）；
   /// ③ 若始终未移动（纯点击），抬起时把被吞掉的按下+抬起重放给前台窗口，原按键行为照常。
   /// 这样可彻底消除此前「吞掉抬起但不吞按下」导致的系统右键键卡住、进而面板点击失效的串扰。
   /// 注意：落在我们自己窗口（面板/设置/对话框等）上的触发键不接管，交还本程序窗口处理
   /// （如面板的右键菜单），否则会吞掉这些窗口自身的右键交互。
   /// </summary>
    private bool HandleRadialMouse(MouseHookEventArgs e)
    {
   // 轮盘未启用时，仅当“右键触发上下文菜单”开启才继续接管右键（否则放行系统菜单）。
        if (!_config.RadialMenuEnabled
            && !(_config.ContextMenu.Enabled && _config.ContextMenu.Trigger == ContextMenuTriggerType.RightButton))
        {
            return false;
        }

   // ★ 开机宽限期内不处理轮盘手势，放行所有事件避免状态机异常
        if (!_gestureReady)
        {
            return false;
        }

        var trigger = _config.Radial.TriggerButton;
        if (trigger == RadialTriggerButton.None)
        {
            return false;
        }

   // 若轮盘触发键与面板中键触发冲突（同为 Middle），面板优先，轮盘不抢占该键。
        if (trigger == RadialTriggerButton.Middle &&
            _config.Trigger is TriggerType.MiddleButton or TriggerType.Both)
        {
            return false;
        }

   // ★ 触发键判定：精确匹配，X1 只配 X1、X2 只配 X2（side button 需能区分两个侧键）。
        var btn = trigger switch
        {
            RadialTriggerButton.Left => MouseButton.Left,
            RadialTriggerButton.Right => MouseButton.Right,
            RadialTriggerButton.Middle => MouseButton.Middle,
            RadialTriggerButton.X1 => MouseButton.X1,
            RadialTriggerButton.X2 => MouseButton.X2,
            _ => MouseButton.Right
        };
        bool buttonMatch = e.Button == btn;

        if (!buttonMatch)
        {
            return false;
        }

   // 手势进行中（轮盘已弹出 / 已进入 armed）：无论指针此刻落在哪个窗口（含黑名单），
   // 一律由状态机收尾。否则抬起落在黑名单时会被提前放行，armed 残留 → 之后移动鼠标就“凭空弹轮盘”。
        if (_radialShowing)
        {
            if (e.IsDown)
            {
   // 再次按下：取消轮盘
                HideRadial();
                return true;
            }

   // 抬起：按当前方向触发对应动作（含扩展圈空槽位的通用操作）。
   // ★ 统一走 RadialMenuWindow.TriggerCurrentSelection（内部 FireSlot）：
   //   有绑定动作 → ActionInvoked 由宿主执行；扩展圈空槽位 → ExecuteExtensionDefault
   //   （前进/后退等通用操作）。此前直接用 CurrentSelection，扩展圈通用操作被丢弃。
            _radial?.TriggerCurrentSelection();
            HideRadial();

   // 吞掉抬起。由于按下时已被吞掉，系统从未收到该键的任何事件，
   // 状态始终一致：既不会误弹右键菜单，也不会让系统以为右键仍按住。
            return true;
        }

        if (e.IsDown)
        {
            if (IsBlacklisted(e.Point))
            {
                return false; // 黑名单内不拦截，放行给原程序
            }

   // 落在自己窗口上的触发键不接管（如面板右键菜单），交还本程序窗口处理。
            if (IsOverOwnWindow(e.Point))
            {
                return false;
            }

   // 吞掉按下，进入手势预备态；纯点击会在抬起时重放给前台窗口。
            _radialArmed = true;
            _radialArmedTick = System.Diagnostics.Stopwatch.GetTimestamp();
   // ★ 按下点与轮询/定位统一用 GetCursorPos（同一坐标系）。
   //   此前取钩子回调的 msll.pt；在高 DPI/混合 DPI 等场景下若两者出现缩放差异，
   //   轮询第一拍就会把静止的点击算成“移动超过 14px”→ 右键单击直接弹出轮盘。
            _radialDownPos = NativeMethods.GetCursorPos(out var downPt)
                ? new System.Drawing.Point(downPt.x, downPt.y)
                : e.Point;
            _radialDownButton = e.Button;
            StartRadialPoll();
            return true;
        }

   // 抬起：若处于 armed 但未弹出（纯点击，未移动）→ 把被吞掉的单击重放给前台窗口，
   // 原按键行为（如右键菜单）照常；否则系统会因只收到抬起而误以为按键一直按住。
   // 若“右键触发上下文菜单”开启，则纯右键点击改为弹出我们的竖向菜单
   // （吞掉抬起、不重放，用 RotoPad 菜单取代系统右键菜单）；右键拖动仍交给轮盘。
        if (_radialArmed)
        {
            _radialArmed = false;
            StopRadialPoll();
            if (_config.ContextMenu.Enabled && _config.ContextMenu.Trigger == ContextMenuTriggerType.RightButton)
            {
                ShowContextMenuAtCursor(_radialDownPos);
                return true; // 吞掉抬起，不再重放
            }
   // ★ 修复（Visual Studio 等程序右键菜单一闪即灭）：纯右键点击未移动成手势时，
   // 吞掉物理抬起并交由后台线程重放完整 down+up（与中键一致）。原代码重放后仍
   // return false 把物理抬起也放行，造成「孤儿 UP + 重放 down/up」双重投递——
   // 前台程序由孤儿 UP 先弹出菜单、又被重放事件关闭。改为 return true 仅单份投递。
            ReplayMouseButton(_radialDownButton);
            return true;
        }

        return false;
    }

   /// <summary>判断屏幕点是否落在我们自己的某个窗口上（用于放行本程序窗口自身的右键等交互）。</summary>
    private bool IsOverOwnWindow(System.Drawing.Point pt)
    {
        try
        {
            var hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT { x = pt.X, y = pt.Y });
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }
        catch
        {
            return false;
        }
    }

    private void StartRadialPoll()
    {
        if (_radialPollTimer is null)
        {
            _radialPollTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _radialPollTimer.Tick += RadialPollTick;
        }

        _radialPollTimer.Stop();
        _radialPollTimer.Start();
    }

    private void StopRadialPoll()
    {
        _radialPollTimer?.Stop();
    }

    private void RadialPollTick(object? sender, EventArgs e)
    {
        if (!_radialArmed)
        {
            StopRadialPoll();
            return;
        }

   // 边缘夹紧移指针若上一帧未生效，先重试再读取光标位置
        if (_radialShowing) _radial?.ApplyPendingPointerCenter();

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var cur = new System.Drawing.Point(pt.x, pt.y);

        if (_radialShowing)
        {
   // 已弹出：按当前指针方向实时高亮扇区
            if (_radial is not null)
            {
   // ★ 关键修复：把光标换算到轮盘本地坐标空间，与窗口几何(Width/2)同一坐标系比较，
   //   避免物理/逻辑像素混用（DPI 安全）
                var cursorLocal = _radial.PointFromScreen(new System.Windows.Point(cur.X, cur.Y));
                if (_radial.UsePressOriginForGesture)
                {
   // 边缘夹紧且指针未能移到中心（或选项关闭）时，以按下点为手势原点：
   // 平移向量等价于以轮盘中心为基准，保证方向高亮仍与拖动方向一致
                    var originLocal = _radial.PointFromScreen(new System.Windows.Point(_radial.GestureOriginX, _radial.GestureOriginY));
                    _radial.HighlightByDirection(cursorLocal.X - originLocal.X, cursorLocal.Y - originLocal.Y);
                }
                else
                {
                    _radial.HighlightAtLocalPoint(cursorLocal);
                }
            }

            return;
        }

   // 尚未弹出：检测移动是否超过阈值
        double dx = cur.X - _radialDownPos.X;
        double dy = cur.Y - _radialDownPos.Y;
        if (Math.Sqrt(dx * dx + dy * dy) > RadialMoveThreshold)
        {
   // 右键被上下文菜单占用且轮盘未启用时，拖动不弹出轮盘，
   // 仅保持 armed，抬起时由 HandleRadialMouse 弹出上下文菜单。
            if (_config.RadialMenuEnabled)
            {
                OpenRadialGesture(_radialDownPos);
                _radialShowing = true;
                StartRadialTimeout();
            }
        }
    }

    private void StartRadialTimeout()
    {
        if (_radialTimeoutTimer is null)
        {
            _radialTimeoutTimer = new System.Windows.Threading.DispatcherTimer();
            _radialTimeoutTimer.Tick += (_, _) => HideRadial();
        }

        _radialTimeoutTimer.Interval = TimeSpan.FromMilliseconds(
            RadialMenuConfig.ClampTimeoutMs(_config.Radial.TimeoutMs, fallbackMs: 3000));
        _radialTimeoutTimer.Stop();
        _radialTimeoutTimer.Start();
    }

   /// <summary>
   /// 收起轮盘并清理手势状态（超时/取消/触发后调用）。
   /// 不再销毁窗口，而是移回离屏待机并清空画面（不 Hide/Show、不重建，消除每次呼出创建分层窗口的 ~170ms 卡顿）。
   /// </summary>
    private void HideRadial()
    {
        _radialShowing = false;
        _radialOpen = false;
        _radialArmed = false;
        StopRadialPoll();
        _radialTimeoutTimer?.Stop();
        DismissRadialWindow();
    }

   /// <summary>把当前轮盘窗口移回离屏待机并清空画面（窗口对象保留复用）。</summary>
    private void DismissRadialWindow()
    {
        _radialOpen = false;
        UpdateOverlayKeyboardHook();
        try
        {
            _radial?.DismissToStandby();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "轮盘移回离屏待机失败");
        }
    }

   /// <summary>懒创建唯一的常驻轮盘窗口（首次触发即复用，之后不再重建）。</summary>
    private RadialMenuWindow EnsureRadialWindow()
    {
        if (_radial is null)
        {
            var w = new RadialMenuWindow();
            _radial = w;
            w.ActionInvoked += OnRadialActionInvoked;
            w.ExpandRequested += OnRadialExpandRequested;
            w.PanelRequested += (_, _) => ShowPanel();
            w.DismissRequested += OnRadialDismissRequested;
            w.Closed += (_, _) =>
            {
                if (ReferenceEquals(_radial, w))
                {
                    _radial = null;
                    _radialOpen = false;
                    _radialShowing = false;
                    UpdateOverlayKeyboardHook();
                }
            };
        }
        return _radial;
    }

   /// <summary>
   /// 启动空闲时预热常驻轮盘窗口（创建 HWND + 首帧渲染一次付清并停在离屏），
   /// 之后每次呼出只需 SetRings（约 4ms）+ 移到目标位置即可。
   /// </summary>
    private void WarmRadialWindow()
    {
        if (_radial is not null) return;
        var w = EnsureRadialWindow();
        w.WarmUp(GetRadialSlots(), _config.Radial, PanelStyles.Resolve(_config.PanelStyle));
        Logger.Info("轮盘窗口已预热（常驻离屏待机，呼出不再重建分层窗口）");
    }

   /// <summary>轮盘窗口自行收起（Esc / 点 hub / 扩展圈通用操作）后的宿主状态同步。</summary>
    private void OnRadialDismissRequested(object? sender, EventArgs e)
    {
        _radialShowing = false;
        _radialOpen = false;
        _radialArmed = false;
        StopRadialPoll();
        _radialTimeoutTimer?.Stop();
        UpdateOverlayKeyboardHook();
    }

   /// <summary>手势模式呼出轮盘（轮盘中心落在按下点）。</summary>
    private void OpenRadialGesture(System.Drawing.Point downPoint)
    {
        BuildAndShowRadial(downPoint, gestureControlled: true);
    }

   /// <summary>
   /// 按触发点所在显示器的实际工作区（物理像素→DIP）计算可完整容纳轮盘的最大逻辑尺寸（DIP）。
   /// 轮盘外沿取 _extOuterR（含不可见扩展圈命中区）+ 6px 余量；超出屏幕时 SetRings 会按此上限缩小。
   /// </summary>
    private double ComputeMaxRadialRingSizeForPoint(int physicalX, int physicalY)
    {
        try
        {
            var pt = new NativeMethods.POINT { x = physicalX, y = physicalY };
            var (sx, sy) = NativeMethods.GetScaleForPoint(pt);
            if (sx <= 0) sx = 1;
            if (sy <= 0) sy = 1;
            var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(physicalX, physicalY)).WorkingArea;
            return RadialMenuConfig.ComputeMaxRingSizeForScreen(
                wa.Width / sx, wa.Height / sy, _config.Radial.ThirdRingEnabled);
        }
        catch
        {
            // 显示器信息不可用时退回硬上限，不因取屏幕信息失败影响呼出轮盘
            return RadialMenuConfig.MaxRingSize;
        }
    }

   /// <summary>
   /// 构建三圈槽数据并在指定中心弹出轮盘。
   /// gestureControlled=true 表示由全局钩子驱动（松开即触发，不响应悬停/点击）；
   /// false 表示由热键/面板菜单触发（指针悬停/点击/数字键选择）。
   /// 复用常驻离屏窗口——先在离屏状态完成 SetRings 重建，再移动到目标位置（约 15ms，无停顿）。
   /// </summary>
    private void BuildAndShowRadial(System.Drawing.Point centerPoint, bool gestureControlled)
    {
        var radial = EnsureRadialWindow();

   // 记录“呼出轮盘前的”前台窗口（动作执行落点）
        _lastForegroundHwnd = NativeMethods.GetForegroundWindow();
        radial.TargetWindow = _lastForegroundHwnd;   // 扩展圈通用操作（前进/后退）快捷键投递目标

        var slots = GetRadialSlots();
   // 按触发点所在显示器的工作区与 DPI 计算可完整容纳的最大轮盘尺寸（多屏/高缩放/小屏时自动缩小，避免被屏幕边缘截断）
        double maxRingForScreen = ComputeMaxRadialRingSizeForPoint(centerPoint.X, centerPoint.Y);
   // 此时窗口仍在屏幕外的待机位置（或首次冷创建）：重建新内容不会在可见区域闪现旧残影
        radial.SetRings(slots, _config.Radial, showLabels: true, gestureControlled, maxRingForScreen);
        radial.ApplyTheme(PanelStyles.Resolve(_config.PanelStyle));
        radial.PositionNearPoint(centerPoint.X, centerPoint.Y);

        if (!radial.IsVisible)
        {
            new System.Windows.Interop.WindowInteropHelper(radial).EnsureHandle();
            radial.Show();
        }

        radial.UpdateLayout();
        radial.PlayOpenAnimation();
        _radialOpen = true;
        UpdateOverlayKeyboardHook();

   // 不再紧跟 Show 同步移指针（会被 Show 期间积压的鼠标移动覆盖），
   // 改为延后到消息队列空闲（ContextIdle）时执行，并在轮询帧里继续校验/重试
        radial.ScheduleApplyPendingPointerCenter();
        Logger.Info($"弹出轮盘菜单（{(gestureControlled ? "手势" : "指针")}模式），槽位数={slots.Count}");
    }

   // ==================== 鼠标手势：按住触发键并绘制方向轨迹 ====================
   // 复用轮盘「吞下+短按重放」范式（详见 HandleRadialMouse 注释）：
   // ① 按下即吞掉并启动轮询；② 移动超过阈值则显示轨迹覆盖层进入手势模式，全程吞掉抬起；
   // ③ 抬起时识别轨迹并匹配动作执行；④ 若始终未移动（纯点击），抬起时把被吞单击重放给前台窗口。

   /// <summary>
   /// 处理鼠标手势触发键的按下/抬起。返回 true 表示已处理（事件被吞）；false 表示不属于手
   /// 势（交回主流程）。设计要点与轮盘一致（见 HandleRadialMouse 注释），不再赘述。
   /// </summary>
    private bool HandleGestureMouse(MouseHookEventArgs e)
    {
        if (!_config.MouseGestures.Enabled)
        {
            return false;
        }

   // ★ 开机宽限期内不处理手势，放行所有事件避免状态机异常
        if (!_gestureReady)
        {
            return false;
        }

        var trigger = _config.MouseGestures.TriggerButton;
        if (trigger == GestureTriggerButton.None)
        {
            return false;
        }

   // ★ 触发键判定：精确匹配，X1 只配 X1、X2 只配 X2（side button 需能区分两个侧键）。
        var btn = trigger switch
        {
            GestureTriggerButton.Left => MouseButton.Left,
            GestureTriggerButton.Right => MouseButton.Right,
            GestureTriggerButton.Middle => MouseButton.Middle,
            GestureTriggerButton.X1 => MouseButton.X1,
            GestureTriggerButton.X2 => MouseButton.X2,
            _ => MouseButton.Left
        };
        bool buttonMatch = e.Button == btn;

        if (!buttonMatch)
        {
            return false;
        }

   // ★ 以下两段（收尾进行中的手势 / 结束预备态）必须排在黑名单判定之前：
   // 手势途中前台换成黑名单窗口（弹出的对话框、全屏程序）时，抬起若被黑名单直接放行，
   // 状态机会卡住——轨迹层一直显示、触发键的按下继续被吞，或预备态等到一次并不存在的抬起，
   // 鼠标一动就凭空进入绘图。直到下一次点击才被取消。

   // 手势进行中（已显示轨迹）：抬起即识别并触发；再次按下则取消。
        if (_gestureDrawing)
        {
            if (!e.IsDown)
            {
                FinishGesture();
                return true; // 吞掉抬起（按下已被吞，系统从未收到该键任何事件）
            }

            CancelGesture();
            return true;
        }

   // 抬起时处于 armed（按下已吞、未进入绘图，纯点击）→ 把被吞掉的单击重放给前台窗口，
   // 原按键行为（如侧键前进/后退）照常；否则系统会因只收到抬起而误以为按键一直按住。
        if (_gestureArmed && !e.IsDown)
        {
            _gestureArmed = false;
            StopGesturePoll();
            HideGestureTrail();
            ReplayMouseButton(_gestureDownButton);
            return false;
        }

   // 黑名单内不拦截，放行给原程序。
        if (IsBlacklisted(e.Point))
        {
            return false;
        }

        if (e.IsDown)
        {
   // 落在自己窗口上的触发键不接管（如面板/设置），交还本程序窗口处理。
            if (IsOverOwnWindow(e.Point))
            {
                return false;
            }

   // 吞掉按下，进入手势预备态；纯点击会在抬起时重放给前台窗口。
            _gestureArmed = true;
            _gestureDownPos = e.Point;
            _gestureDownButton = e.Button;
            _gestureForegroundHwnd = NativeMethods.GetForegroundWindow();
            _gesturePoints.Clear();
            StartGesturePoll();
            return true;
        }

        return false;
    }

   /// <summary>抬起结束手势：识别轨迹、匹配动作并执行；无命中给出提示。</summary>
    private void FinishGesture()
    {
        _gestureArmed = false;
        _gestureDrawing = false;
        StopGesturePoll();

        string drawn = MouseGestureRecognizer.Recognize(
            _gesturePoints, _config.MouseGestures.EffectiveToleranceDeg, _config.MouseGestures.MinMovement);
        string? actionId = MouseGestureRecognizer.Match(drawn, _config.MouseGestures.Gestures);

        if (!string.IsNullOrEmpty(actionId))
        {
            var action = ResolveAction(actionId);
            if (action is not null)
            {
                _ = ExecuteActionAsync(action, _gestureForegroundHwnd, null);
                Logger.Info($"鼠标手势命中：{drawn} → {action.Name}");
            }
            else
            {
                ToastService.Show($"手势「{drawn}」绑定的动作不存在", ToastType.Warning, 1800);
            }
        }
        else if (!string.IsNullOrEmpty(drawn))
        {
            ToastService.Show($"未匹配到动作：{drawn}", ToastType.Info, 1500);
        }

        HideGestureTrail();
    }

   /// <summary>取消手势（进行中再次按下等异常）：复位状态并隐藏轨迹。</summary>
    private void CancelGesture()
    {
        _gestureArmed = false;
        _gestureDrawing = false;
        StopGesturePoll();
        HideGestureTrail();
    }

   /// <summary>显示/复用轨迹覆盖层并清空。</summary>
    private void ShowGestureTrail()
    {
        if (_gestureTrail is null)
        {
            _gestureTrail = new GestureTrailWindow();
            _gestureTrail.Closed += (_, _) => _gestureTrail = null;
        }

        _gestureTrail.Begin();
        if (!_gestureTrail.IsVisible)
        {
            new System.Windows.Interop.WindowInteropHelper(_gestureTrail).EnsureHandle();
            _gestureTrail.Show();
        }
    }

   /// <summary>隐藏轨迹覆盖层（保留实例以便下次复用）。</summary>
    private void HideGestureTrail()
    {
        _gestureTrail?.Hide();
    }

    private void StartGesturePoll()
    {
        if (_gesturePollTimer is null)
        {
            _gesturePollTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _gesturePollTimer.Tick += GesturePollTick;
        }

        _gesturePollTimer.Stop();
        _gesturePollTimer.Start();
    }

    private void StopGesturePoll()
    {
        _gesturePollTimer?.Stop();
    }

   /// <summary>轮询光标：未进手势模式时检测是否移动超阈值；进入后实时采样并刷新识别提示。</summary>
    private void GesturePollTick(object? sender, EventArgs e)
    {
        if (!_gestureArmed && !_gestureDrawing)
        {
            StopGesturePoll();
            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var cur = new System.Drawing.Point(pt.x, pt.y);

        if (!_gestureDrawing)
        {
            double dx = cur.X - _gestureDownPos.X;
            double dy = cur.Y - _gestureDownPos.Y;
            if (Math.Sqrt(dx * dx + dy * dy) > _config.MouseGestures.MinMovement)
            {
                _gestureDrawing = true;
                Logger.Info($"[GESTURE] 进入绘图 drawing started, button={_gestureDownButton} 起点=({_gestureDownPos.X},{_gestureDownPos.Y}) 当前=({cur.X},{cur.Y})");
                ShowGestureTrail();
                _gesturePoints.Add(new GPoint(_gestureDownPos.X, _gestureDownPos.Y));
                _gestureTrail?.AddPoint(cur.X, cur.Y);
            }

            return;
        }

   // 已在绘图：追加点、实时识别并更新提示（方向序列 + 命中动作名）
        if (_gestureTrail is not null)
        {
            _gesturePoints.Add(new GPoint(cur.X, cur.Y));
            _gestureTrail.AddPoint(cur.X, cur.Y);

            string drawn = MouseGestureRecognizer.Recognize(
                _gesturePoints, _config.MouseGestures.EffectiveToleranceDeg, _config.MouseGestures.MinMovement);
            string? actionId = MouseGestureRecognizer.Match(drawn, _config.MouseGestures.Gestures);
            var action = ResolveAction(actionId);
            _gestureTrail.SetHint(drawn, action?.Name);
        }
    }

   /// <summary>由 RadialMenuConfig 的三圈绑定解析出当前要显示的槽数据（动作 Id → ActionBase）。</summary>
    private System.Collections.Generic.List<RadialSlotData> GetRadialSlots()
    {
        var slots = new System.Collections.Generic.List<RadialSlotData>();
        var cfg = _config.Radial;

        AddRing(slots, RadialRing.Inner, RadialMenuConfig.InnerCount, cfg.Inner);
        AddRing(slots, RadialRing.Outer, cfg.EffectiveOuterCount, cfg.Outer);
        if (cfg.ThirdRingEnabled)
            AddRing(slots, RadialRing.Third, cfg.EffectiveThirdCount, cfg.Third);
        AddRing(slots, RadialRing.Extension, RadialMenuConfig.ExtensionCount, cfg.Extension);
        return slots;
    }

    private void AddRing(System.Collections.Generic.List<RadialSlotData> slots, RadialRing ring, int count, System.Collections.Generic.Dictionary<int, string?> map)
    {
        var cfgSub = _config.Radial;
        for (int i = 0; i < count; i++)
        {
            string? id = map.TryGetValue(i, out var v) ? v : null;
            var action = ResolveAction(id);
            var subActions = new System.Collections.Generic.List<ActionBase>();
            foreach (var subId in cfgSub.GetSubActionIds(ring, i))
            {
                var sub = ResolveAction(subId);
                if (sub is not null) subActions.Add(sub);
            }
            slots.Add(new RadialSlotData { Ring = ring, Index = i, Action = action, SubActions = subActions });
        }
    }

   /// <summary>按动作 Id 在全局动作页中解析动作（存链接不存动作本身）。</summary>
    private ActionBase? ResolveAction(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || _globalPage is null)
        {
            return null;
        }

        return _globalPage.Actions.FirstOrDefault(a => a.Id == id);
    }

   /// <summary>
   /// 跨全部动作页（含扩展页）按 Id 解析动作。
   /// 悬浮按钮可能绑定扩展页动作，故不能只搜全局页。
   /// </summary>
    private ActionBase? ResolveActionById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        foreach (var page in _allPages)
        {
            var found = page.Actions.FirstOrDefault(a => a.Id == id);
            if (found is not null) return found;
        }

        return null;
    }

   /// <summary>按动作类型打开对应的编辑器（悬浮按钮 Shift+点击 / 右键“编辑”复用）。</summary>
    private Task OpenActionEditor(ActionBase action)
    {
        switch (action)
        {
            case ComboAction combo:
                OpenComboEditor(combo, isNew: false);
                break;
            case SimpleAction simple:
                OpenSimpleActionEditor(simple, isNew: false);
                break;
            case TextAction text:
                OpenTextActionEditor(text, isNew: false);
                break;
        }

        return Task.CompletedTask;
    }

   /// <summary>
   /// 中键呼出面板：始终在光标位置显示/重定位面板。
   /// 若面板已可见，先隐藏再在新位置重新弹出，确保用户移动鼠标后中键能立即在新位置呼出。
   /// </summary>
    private void TogglePanel()
    {
   // 始终先隐藏（若已显示），再在新位置弹出
        if (_panel is not null && _panel.IsVisible)
        {
            _panel.Hide();
        }

        ShowPanel();
    }

    private void ShowPanel()
    {
        if (_panel is null)
        {
            _panel = new QuickPanelWindow();
            _panel.ActionInvoked += OnActionInvoked;
            _panel.EditRequested += OnEditRequested;
            _panel.EditSimpleRequested += OnEditSimpleRequested;
            _panel.NewRequested += OnNewRequested;
            _panel.NewSimpleRequested += OnNewSimpleRequested;
            _panel.SetHotkeyRequested += OnSetHotkeyRequested;
            _panel.SetPositionKeyRequested += OnSetPositionKeyRequested;
            _panel.ReorderRequested += OnReorderRequested;
            _panel.UndoRequested += OnUndoRequested;
            _panel.RedoRequested += OnRedoRequested;
            _panel.DeleteRequested += OnDeleteRequested;
            _panel.GroupSelectRequested += OnGroupSelectRequested;
            _panel.SlotNewSimpleRequested += OnSlotNewSimpleRequested;
            _panel.SlotNewComboRequested += OnSlotNewComboRequested;
            _panel.SlotNewTextRequested += OnSlotNewTextRequested;
            _panel.NewTextRequested += OnNewTextRequested;
            _panel.EditTextRequested += OnEditTextRequested;
            _panel.SettingsRequested += (_, _) => OpenSettings();
            _panel.GroupManageRequested += (_, _) => OpenGroupManage();
            _panel.RadialMenuRequested += (_, _) => ToggleRadialMenu();
            _panel.FloatRequested += OnFloatRequested;
            _panel.FileDroppedOnSlot += OnFileDroppedOnSlot;
            _panel.ExportActionRequested += OnExportActionRequested;
            _panel.ImportActionRequested += OnImportActionRequested;
            _panel.IsVisibleChanged += (_, _) => UpdateOverlayKeyboardHook();
            _panel.Closed += (_, _) =>
            {
                _panel = null;
                UpdateOverlayKeyboardHook();
            };
        }

   // 记录“呼出面板前的”前台窗口（即用户正在使用的目标程序），
   // 供执行 SendKeys/SendText 时把输入送回该窗口。
        _lastForegroundHwnd = NativeMethods.GetForegroundWindow();

   // 分组被删/改名/隐藏后不要把面板停在一个空页上
        NormalizeCurrentGroup();

        var vm = new QuickPanelViewModel(_globalPage, _config, _currentGroup);
   // 用当前前台进程 + 上下文规则构建顶栏提示（如「开发 · code」）。
        vm.ContextLabel = BuildContextLabel(
            _contextSvc?.CurrentProcessName,
            ContextPageMatcher.Match(_contextSvc?.CurrentProcessName, _config.ContextPages));
        _panel.DataContext = vm;

   // 外观——应用风格档案（含背景渐变）与透明度（弹出位置恒为跟随光标）
        _panel.ApplyTheme(PanelStyles.Resolve(_config.PanelStyle));
        _panel.Opacity = _config.PanelOpacity;
        _panel.PositionNearCursor();

   // 面板是非激活置顶浮层（ShowActivated=false，刻意不加 WS_EX_NOACTIVATE，
   // 否则右键菜单的 MenuItem.Click 在弹过模态对话框后第二次起不再触发），
   // 弹出时不抢占目标程序焦点，因此这里【不能】再调用 SetForegroundWindow，
   // 否则会把焦点从记事本等程序抢走，导致后续 SendKeys/SendText 落空。
        _panel.Topmost = true;
        new System.Windows.Interop.WindowInteropHelper(_panel).EnsureHandle();
        _panel.Show();
   // 显式强制一次 WS_EX_TOPMOST：WPF 的 Topmost 属性已是 true 时 setter 不会重复下发
   // SetWindowPos，若运行期间置顶位曾被清掉（如旧版取消钉住逻辑），重新 Show 也回不来。
        NativeMethods.SetWindowPos(
            new System.Windows.Interop.WindowInteropHelper(_panel).Handle,
            new IntPtr(NativeMethods.HWND_TOPMOST), 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
   // 钉住面板打开二级窗口/对话框期间必须让出置顶位；重新 ShowPanel 也不能破坏这个约定
        UpdatePanelTopmostForOtherWindows();
        UpdateOverlayKeyboardHook();
        Logger.Info("弹出快捷面板");
    }
}
