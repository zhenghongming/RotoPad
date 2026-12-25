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
    private void TrackExternalForeground()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && !IsOwnProcessWindow(fg))
        {
            _lastExternalForegroundHwnd = fg;
        }
    }

   /// <summary>
   /// 每 500ms 采一次前台窗口。
   /// <para>
   /// 为什么不能只靠鼠标钩子：钩子只在**按下鼠标**时记录。用户用键盘 / Alt-Tab 切走、
   /// 或那次点击落在本程序窗口上时，记录就会停在几分钟前的老窗口 ——
   /// 于是「获取选中文本」把 Ctrl+C 发给**早就不是目标的**窗口（日志里 `0x10980` 就是几十秒前
   /// 用过的 EverEdit），既取不到字，还会把编辑器顶下去（因为要切前台才能发键）。
   /// 采样器把误差压到 0.5 秒内，基本等于“你刚才在用的那个程序”。
   /// </para>
   /// </summary>
    private void StartForegroundSampler()
    {
        _foregroundSampler = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _foregroundSampler.Tick += (_, _) => TrackExternalForeground();
        _foregroundSampler.Start();
        Logger.Info("前台窗口采样器已启动（500ms）");
    }

   /// <summary>该窗口是否属于本进程（悬浮按钮 / 面板 / 浮层 / 主程序窗口）。</summary>
    private static bool IsOwnProcessWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return true;
        }

        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch
        {
            return false;
        }
    }

   /// <summary>
   /// 键盘类动作的投递目标：当前前台若是本进程窗口（例如刚被点中的悬浮按钮），
   /// 退回「点击前记录的外部前台窗口」；都没有则退回当前前台。
   /// </summary>
    private IntPtr ResolveInputTargetWindow()
    {
        return ChooseInputTarget(
            NativeMethods.GetForegroundWindow(),
            _lastExternalForegroundHwnd,
            IsOwnProcessWindow,
            h => NativeMethods.IsWindow(h));
    }

   /// <summary>
   /// 「该把按键发给谁」的决策表（纯函数，便于离线冒烟）：
   /// 1. 前台是外部窗口 → 就用它（最常见：用户正在用的程序）；
   /// 2. 前台是本进程窗口（悬浮按钮 / 面板 / 浮层）→ 用点击前记录的外部前台；
   /// 3. 没有记录或记录已失效 → 退回当前前台（总比 0 好）。
   /// </summary>
    public static IntPtr ChooseInputTarget(IntPtr foreground, IntPtr lastExternal,
        Func<IntPtr, bool> isOwnProcess, Func<IntPtr, bool> isWindow)
    {
        if (foreground != IntPtr.Zero && !isOwnProcess(foreground))
        {
            return foreground;
        }

        if (lastExternal != IntPtr.Zero && isWindow(lastExternal))
        {
            return lastExternal;
        }

        return foreground;
    }

    private bool OnMouseEvent(MouseHookEventArgs e)
    {
   // ★ 在任何窗口因这次点击被激活**之前**记下外部前台窗口。
   //   低级鼠标钩子先于消息投递触发，此刻 GetForegroundWindow() 仍是用户真正在用的程序。
   //   悬浮按钮点击后会把按钮自身激活，键盘类动作（发送按键 / 文本列表）若拿按钮窗口当目标，
   //   就会出现「没输入」或「只输入后面几个字符」。
        if (e.IsDown)
        {
            TrackExternalForeground();
            // 同一顶层窗口内点击到另一个输入框不会改变前台 HWND，但旧指令词同样必须作废。
            _textCmd?.NotifyPointerActivity();
        }

   // 注意：这里是低级鼠标钩子回调，不要在此处做任何磁盘 IO / 进程查询等耗时操作
   // （回调超时会被系统静默卸钩）。原先每个 X 键事件都写一行 [XDBG] 日志，已移除。

   // 若点击落在某个可见悬浮按钮内，直接放行给按钮自身处理
   // （拖动 / 关闭 / 菜单），避免被中键手势吞掉或触发面板隐藏。
   // 注意：MouseHookEventArgs.Point 是物理像素，IsPointInsideAny 直接用物理像素比对（无需 DPI 换算）。
   // 若有悬浮按钮正被拖动，也直接放行，避免轮盘/手势误触发干扰拖动。
        if (_floatingButtons is not null)
        {
   // ★ 兜底：左键抬起时若管理器仍标记「拖动中」，不要同步或在 Background 立刻 CancelDrag。
   //   低级鼠标钩子先于目标窗口的 MouseUp；同步/立即复位会清掉 Alt+拖出的
   //   _detachOnDrag/_ghostBounds，让 PreviewMouseUp 走错分支。改为 UI 线程上的短延时
   //   ApplicationIdle 计时器，并用 DragSession 防止旧回调误取消后续新拖拽：
   //   - 正常情况：Window 的 EndDrag 已复位，计时器空转；
   //   - 按钮窗口确实没收到 MouseUp：按钮已物理抬起 150ms 后兜底复位，避免全局放行卡死。
            if (_floatingButtons.IsDragging && e.Button == MouseButton.Left && !e.IsDown)
            {
                var fb = _floatingButtons;
                long session = fb.DragSession;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                    new Action(() => ScheduleFloatingDragFallback(fb, session)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }

            if (_floatingButtons.IsDragging || _floatingButtons.IsPointInsideAny(e.Point.X, e.Point.Y))
            {
                return false;
            }

   // #3：悬浮按钮右键菜单处于打开时，点击落在菜单窗口之外则关闭
   // （菜单由管理器单例持有，避免多菜单共存 / 点击其他地方不消失）。
            if (_floatingButtons.IsMenuOpen && !_floatingButtons.IsMenuPointInside(e.Point.X, e.Point.Y))
            {
                _floatingButtons.CloseContextMenu();
            }
        }

   // 面板（QuickPanel）已打开且未钉住时：面板外的右键按下直接关闭面板并吞掉，
   // 防止右键同时触发轮盘/上下文菜单（HandleRadialMouse 会接管右键，必须在其之前拦截）。
   // 注意：必须放在悬浮按钮放行之后（悬浮按钮上的右键仍归按钮自身处理）。
   // 面板内右键不拦截，照常交给轮盘/面板自身逻辑。
        if (e.Button == MouseButton.Right)
        {
   // 先处理配对抬起：关闭面板的那次右键按下已把面板隐藏，抬起到达时上面的可见性
   // 条件不再成立，所以吞抬起必须在可见性判断之前。
            if (_swallowNextRightUp && !e.IsDown)
            {
                _swallowNextRightUp = false;
                return true; // 吞掉与“关闭面板的那次右键按下”配对的抬起
            }

            if (_panel is not null && _panel.IsVisible
                && !_panel.IsPinned && !_panel.IsDragging && !_panel.IsMenuOpen && !_panel.IsPopupOpen && !_panel.IsExporting
                && !IsPointInsidePanel(e.Point))
            {
                if (e.IsDown)
                {
                    _swallowNextRightUp = true;
                }
                _panel.Hide();
                return true;
            }
        }

   // 轮盘菜单「按住鼠标键并移动」手势：优先处理，命中则返回。
        if (HandleRadialMouse(e))
        {
            return true;
        }

   // 鼠标手势：按住触发键绘制方向轨迹。与轮盘使用不同触发键时互不干扰；
   // 若用户把两者设为同一键，轮盘优先（已在上面先处理），手势不再接管该键。
        if (HandleGestureMouse(e))
        {
            return true;
        }

        if (e.Button == MouseButton.Middle)
        {
            bool middleEnabled = _config.Trigger is TriggerType.MiddleButton or TriggerType.Both;
            if (!middleEnabled)
            {
                return false; // 未启用中键触发，放行
            }

            if (e.IsDown)
            {
   // 防御：若上一次手势的抬起因跨边界（如「非黑名单长按 → 拖入黑名单抬起」）
   // 被 IsBlacklisted 直接放行而跳过了状态复位，_middlePending/_middleHeld 会残留，
   // 导致本次中键第一次手势异常（面板呼不出，需先点一下鼠标“刷新”）。
   // 每次按下先强制复位残留，确保“第一次中键”即可正常呼出面版。
                if (_middlePending || _middleHeld)
                {
                    _middlePending = false;
                    _middleHeld = false;
                    _middleHoldTimer?.Stop();
                }

                if (IsBlacklisted(e.Point))
                {
                    return false; // 黑名单内不拦截，放行给原程序（残留已在上行清理）
                }

   // 按下：tentative 吞掉，启动 200ms 计时器；稍后若仍按住才真正触发。
                _middlePending = true;
                _middleHeld = false;
                _middleDownTick = System.Diagnostics.Stopwatch.GetTimestamp();
                _middleDownPos = e.Point;
                EnsureMiddleHoldTimer().Stop();
                int hold = _config.MiddleButtonHoldMs;
                if (hold < 50) hold = 50;
                else if (hold > 2000) hold = 2000;
                _middleHoldTimer!.Interval = TimeSpan.FromMilliseconds(hold);
                _middleHoldTimer.Start();
                return true; // 先吞掉这次按下（短按会在抬起时重放给前台窗口）
            }
            else
            {
   // 抬起：黑名单内也先清理可能残留的手势状态再放行，避免跨边界残留卡死。
                if (IsBlacklisted(e.Point))
                {
                    _middlePending = false;
                    _middleHeld = false;
                    _middleHoldTimer?.Stop();
                    return false; // 黑名单内不拦截，放行给原程序
                }

   // 抬起：根据是否已超过按住阈值决定“吞掉”还是“重放”。
                if (!_middlePending)
                {
                    return false; // 不在我们的手势序列中，放行
                }

                _middleHoldTimer?.Stop();
                bool held = _middleHeld;
                _middlePending = false;
                _middleHeld = false;

                if (held)
                {
   // 是“长按”：吞掉抬起，面板已在计时器触发时呼出。
   // ★ 铁律：呼出面板的那次长按抬起绝不能参与“面板外关闭”判断——面板弹在
   //   光标右下方 12px 处，该抬起的光标必然在面板矩形外，若在此关闭面板，
   //   就会出现“呼出后立即关闭”（前三轮误判为 DPI 问题，实为事件归属问题）。
                    return true;
                }

   // 是“短按”：若面板已打开（非钉住/非拖拽/非菜单）且点击落在面板矩形之外，
   // 判定为“单击外部关闭面板”：关闭并整体吞掉这次单击（不重放），
   // 避免关闭面板的同时向前台应用误发中键（如浏览器关闭标签页）。
                if (_panel is not null && _panel.IsVisible && !_panel.IsPinned
                    && !_panel.IsDragging && !_panel.IsMenuOpen && !_panel.IsPopupOpen && !_panel.IsExporting
                    && !IsPointInsidePanel(e.Point))
                {
                    _panel.Hide();
                    return true;
                }

   // 其余情况：把刚才被吞掉的中键单击重放给前台窗口，其它应用照常响应。
                ReplayMiddleClick();
                return true; // 真实抬起已被我们吞掉，重放负责把单击交给应用
            }
        }

   // 左/右键：面板外点击则隐藏（无论何种触发方式）。拖拽排序进行中、或右键菜单
   // 打开时不动面板——前者避免拖放目标丢失，后者避免菜单项（通常落在面板矩形外）
   // 被点击时面板被隐藏、菜单被连带关闭而吞掉点击。
   // 钉住状态（IsPinned）下不自动关闭，允许用户拖放文件到空格。
        if (_panel is not null && _panel.IsVisible && !_panel.IsDragging && !_panel.IsExporting && !_panel.IsMenuOpen && !_panel.IsPopupOpen && !_panel.IsPinned)
        {
   // 中键事件已在上方状态机全部处理（不会到达此处）；此处兜底左键/X 键的面板外关闭。
   // 右键在面板打开时已由更早的拦截块处理（关闭+吞掉），到达此处的右键均在面板内。
   // 用物理像素矩形比对（IsPointInsidePanel），修复原 ScreenBounds(DIP) 与物理点混用在
   // 高 DPI 下命中区偏移的问题。
            if (!IsPointInsidePanel(e.Point))
            {
                _panel.Hide();
            }
        }

   // 轮盘菜单——点击落在轮盘窗口之外则关闭（点击动作按钮本身在窗口内，不触发关闭）。
   // 用 GetWindowRect 物理像素矩形比对（原 ScreenBounds 是 DIP，与钩子物理点在高 DPI 下错位）。
   // 窗口常驻离屏待机时 IsVisible 恒为 true，改用逻辑展示标记 _radialOpen 判断。
        if (_radialOpen && _radial is not null && !IsPointInsideWindow(_radial, e.Point))
        {
            HideRadial();
        }

   // 上下文右键菜单——点击落在菜单窗口之外则关闭（同样走物理像素矩形）。
        if (_contextMenu is not null && _contextMenu.IsVisible && !IsPointInsideWindow(_contextMenu, e.Point))
        {
            HideContextMenu();
        }

        return false;
    }

   /// <summary>
   /// 判断物理像素坐标点是否落在指定窗口矩形内。
   /// 用 GetWindowRect 取真实物理像素矩形与物理像素点直接比对——与 DPI 无关，
   /// 规避 ScreenBounds(WPF DIP) 与物理像素混用在高 DPI / 运行时切换缩放后的命中区偏移。
   /// </summary>
    private static bool IsPointInsideWindow(System.Windows.Window w, System.Drawing.Point p)
    {
        if (w is null)
        {
            return false;
        }

        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var r))
        {
            return false;
        }

        return p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom;
    }

    private bool IsPointInsidePanel(System.Drawing.Point p)
    {
        return _panel is not null && IsPointInsideWindow(_panel, p);
    }

    private System.Windows.Threading.DispatcherTimer EnsureMiddleHoldTimer()
    {
        if (_middleHoldTimer is null)
        {
            _middleHoldTimer = new System.Windows.Threading.DispatcherTimer();
            _middleHoldTimer.Tick += OnMiddleHoldTimeout;
        }

        return _middleHoldTimer;
    }

   /// <summary>中键按住达到阈值：标记为本应用手势并呼出面板。</summary>
    private void OnMiddleHoldTimeout(object? sender, EventArgs e)
    {
        _middleHoldTimer?.Stop();
        if (!_middlePending)
        {
            return;
        }

        _middleHeld = true;
        TogglePanel();
        Logger.Info("中键长按达到阈值，呼出面板");
    }

   /// <summary>
   /// 把被吞掉的某键单击重放给前台窗口，使其它应用（如浏览器中键关闭标签/新标签打开、
   /// 桌面右键菜单等）的单击功能不受影响。在后台线程注入，避免在鼠标钩子回调内同步
   /// SendInput 造成重入。采用相对坐标(0,0)，即落在当前光标位置（短按时光标基本未移动）。
   /// 注入事件带 LLMHF_INJECTED 标记，低级钩子会直接放行、不会再次被本程序捕获。
   /// </summary>
    private void ReplayMouseButton(MouseButton btn)
    {
        (uint downFlag, uint upFlag, uint mouseData) = btn switch
        {
            MouseButton.Left => (NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP, 0u),
            MouseButton.Right => (NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP, 0u),
            MouseButton.Middle => (NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP, 0u),
            MouseButton.X1 => (NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON1),
            MouseButton.X2 => (NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON2),
            _ => (0u, 0u, 0u)
        };

        if (downFlag == 0)
        {
            return;
        }

        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var inputs = new[]
                {
                    new NativeMethods.INPUT_MOUSE
                    {
                        type = (int)NativeMethods.INPUT_TYPE_MOUSE,
                        mi = new NativeMethods.MOUSEINPUT
                        {
                            dx = 0,
                            dy = 0,
                            mouseData = mouseData,
                            dwFlags = downFlag,
                            time = 0,
                            dwExtraInfo = NativeMethods.ROTOPAD_REPLAY_MAGIC
                        }
                    },
                    new NativeMethods.INPUT_MOUSE
                    {
                        type = (int)NativeMethods.INPUT_TYPE_MOUSE,
                        mi = new NativeMethods.MOUSEINPUT
                        {
                            dx = 0,
                            dy = 0,
                            mouseData = mouseData,
                            dwFlags = upFlag,
                            time = 0,
                            dwExtraInfo = NativeMethods.ROTOPAD_REPLAY_MAGIC
                        }
                    }
                };

                NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT_MOUSE>());
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"重放 {btn} 单击失败（其它应用可能无法收到该次单击）");
            }
        });
    }

   /// <summary>
   /// 把被吞掉的中键单击重放给前台窗口（见 <see cref="ReplayMouseButton"/>）。
   /// 保持旧方法名以便既有调用点不变。
   /// </summary>
    private void ReplayMiddleClick() => ReplayMouseButton(MouseButton.Middle);

    private static void ScheduleFloatingDragFallback(FloatingButtonManager fb, long session)
    {
        var timer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle)
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!fb.IsDragging || fb.DragSession != session) return;
            fb.CancelDrag();
            Logger.Warn("悬浮按钮拖动标志残留（未收到 MouseUp），已延迟兜底复位");
        };
        timer.Start();
    }
}
