using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
// 显式别名消解 WPF 与 WinForms/Drawing 同名类型冲突（项目同时 UseWPF + UseWindowsForms）。
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Rectangle = System.Windows.Shapes.Rectangle;
using RotoPad.App.Infrastructure;
using RotoPad.App.Views;
using RotoPad.Core.Models;
using RotoPad.Storage.Config;

namespace RotoPad.App.Services;

/// <summary>App 提供给悬浮按钮管理器的业务回调集合（解析 / 执行 / 编辑 / 当前进程 / 打开管理窗口）。</summary>
public sealed class FloatingButtonAppHooks
{
   /// <summary>按动作 Id 在全部动作页（含扩展页）中解析动作实体。</summary>
    public Func<string, ActionBase?> ResolveAction { get; init; } = _ => null;

   /// <summary>执行动作；targetHwnd 为点击瞬间记录的前台窗口。</summary>
    public Func<ActionBase, IntPtr, Task> RunAction { get; init; } = (_, _) => Task.CompletedTask;

   /// <summary>编辑动作（打开对应类型编辑器）。</summary>
    public Func<ActionBase, Task> EditAction { get; init; } = _ => Task.CompletedTask;

   /// <summary>当前前台进程名（用于“绑定到当前进程”）。</summary>
    public Func<string?> CurrentProcessName { get; init; } = () => null;

   /// <summary>
   /// 键盘类动作的投递目标窗口：点击悬浮按钮会把按钮自身激活，
   /// 此时 <c>GetForegroundWindow()</c> 已不是用户真正在用的窗口。
   /// </summary>
    public Func<IntPtr> ResolveInputTarget { get; init; } = () => IntPtr.Zero;

   /// <summary>打开悬浮按钮管理窗口。</summary>
    public Action OpenManager { get; init; } = () => { };
}

/// <summary>
/// 悬浮动作按钮管理器。
/// 持有全部 <see cref="FloatingButtonWindow"/>，按钮的位置 / 绑定 / 标签只保存在内存里
/// （<see cref="FloatingButtonConfig.Items"/> 标了 JsonIgnore，是「本次运行期间」的功能，重启后不保留），
/// 所以这里的任何增删改动都**不落盘**——此前每次改动都去保存整份配置，而那份配置里根本没有悬浮按钮数据，
/// 白白触发一次 Data 目录全量备份和 config.json 重写。
/// 所有“真正的业务动作”（解析 / 执行 / 编辑）都通过 <see cref="FloatingButtonAppHooks"/> 回抛 App。
/// </summary>
public sealed class FloatingButtonManager : IDisposable
{
    private readonly AppConfig _config;
    private readonly FloatingButtonAppHooks _hooks;
    private readonly List<FloatingButtonWindow> _windows = new();
    private readonly Dictionary<string, FloatingButtonWindow> _byItemId = new();
    private readonly object _sync = new();

    /// <summary>悬浮按钮吸附合并分组的落点阈值（DIP）与合并后的缝隙（DIP）。</summary>
    private const double SnapThreshold = 40;
    private const double SnapGap = 4;

    /// <summary>本次拖动是否为「Alt + 拖动拖出/重定位」（幽灵图标跟随，原按钮与分组拖动期间不动，松手才更新）。</summary>
    private bool _detachOnDrag;
    /// <summary>本次拖动是否已产生首个非零位移（用于支持按下后再按 Alt 进入拖出模式）。</summary>
    private bool _dragStarted;
    /// <summary>Alt 拖出时半透明跟随图标当前矩形（DIP）；松手后据此判定落点与吸附。</summary>
    private Rect _ghostBounds;

   /// <summary>配置项发生增删 / 绑定变化时触发（供管理窗口实时刷新）。</summary>
    public event Action? Changed;

    private readonly Action<FloatingButtonItem, double, double>? _moveWindowBy;

    public FloatingButtonManager(AppConfig config, FloatingButtonAppHooks hooks)
    {
        _config = config;
        _hooks = hooks;
   // 拖动中由 DragToDelta 调用：把窗口左上角直接设为已累加好的 DIP 坐标（纯 WPF，单一坐标源）。
        _moveWindowBy = (it, dx, dy) =>
        {
            var w = _byItemId.GetValueOrDefault(it.Id);
            if (w is not null) w.SetPositionDip(it.X, it.Y);
        };
    }

    public IReadOnlyList<FloatingButtonItem> Items => _config.FloatingButtons.Items;

    /// <summary>每次按下开始拖拽递增；用于全局钩子的延迟兜底不误取消后续新拖拽。</summary>
    public long DragSession { get; private set; }

    /// <summary>给定屏幕 DIP 矩形是否不与当前任何悬浮按钮窗口相交（含“显示文字”标签的实际尺寸）。</summary>
    public bool IsRectFree(Rect rect)
    {
        foreach (var o in _windows)
        {
            var r = o.ScreenBounds;
            if (r.Width <= 0 || r.Height <= 0) continue;
            if (rect.Left < r.Right - 0.5 && r.Left < rect.Right - 0.5
                && rect.Top < r.Bottom - 0.5 && r.Top < rect.Bottom - 0.5)
            {
                return false;
            }
        }

        return true;
    }

    public ActionBase? GetAction(string actionId) => _hooks.ResolveAction(actionId);

   /// <summary>从配置重建全部悬浮窗口（启动或配置变更后调用）。</summary>
    public void Apply()
    {
        ClearWindows();

        var cfg = _config.FloatingButtons;
        if (!cfg.Enabled) return;

        foreach (var item in cfg.Items.ToList())
        {
            var action = _hooks.ResolveAction(item.ActionId);
            if (action is null)
            {
   // 动作已被删除：级联清理孤儿条目（连同其粘连后代），避免累积死按钮。
                RemoveTree(item);
                continue;
            }

            CreateWindow(item, action);
        }

   // 启动时按锚链重排，保证粘连组内位置一致（X/Y 已持久化，此处仅兜底）。
        foreach (var root in cfg.Items.Where(i => string.IsNullOrEmpty(i.AnchorId)).ToList())
            RelayoutFrom(root);
    }

    /// <summary>把某个动作悬浮到屏幕指定点（面板"悬浮到桌面" / Alt+拖出 / 管理窗口"添加"时调用）。
    /// <paramref name="centerOnCursor"/> 为 true 时窗口加载会居中到真实光标（默认）；
    /// 为 false 时严格使用 <paramref name="screenPoint"/> 指定的位置（用于已算好“面板之外”落点的场景）。
    /// <paramref name="snapToNearby"/> 为 true 时（Alt 拖出）落点邻近已有悬浮按钮会像手动拖拽一样吸附并合并分组。</summary>
    public void AddFromAction(ActionBase action, Point screenPoint, bool centerOnCursor = true, bool snapToNearby = false)
    {
        var size = 48; // 默认尺寸，与 FloatingButtonWindow 一致
        var item = new FloatingButtonItem
        {
            Id = Guid.NewGuid().ToString(),
            ActionId = action.Id,
   // screenPoint 仅作持久化兜底；centerOnCursor 时窗口加载会居中到真实光标。
            X = screenPoint.X - size / 2.0,
            Y = screenPoint.Y - size / 2.0,
            Size = size,
            ShowLabel = false
        };
        if (snapToNearby)
        {
            TrySnapNewItem(item, size);
        }
        _config.FloatingButtons.Items.Add(item);
        CreateWindow(item, action, centerOnCursor: centerOnCursor);
        Changed?.Invoke();
    }

   /// <summary>新建悬浮按钮时（Alt 拖出）按与手动拖拽相同的几何规则检测邻近按钮：
   /// 命中则直接贴靠（SnapGap 缝隙、对应边对齐）并写入锚定关系合并分组。</summary>
    private void TrySnapNewItem(FloatingButtonItem item, double size)
    {
        var sb = new Rect(item.X, item.Y, size, size);
        var exclude = new HashSet<string> { item.Id };
        if (!TryFindSnapTarget(sb, exclude, out var best, out int side, out _) || best is null)
        {
            return;
        }

        var bw = _byItemId.GetValueOrDefault(best.Id);
        if (bw is null) return;
        var br = bw.ScreenBounds;
        if (br.Width <= 0 || br.Height <= 0) return;

        ComputeSnappedTopLeft(side, br, sb.Width, sb.Height, out double ax, out double ay);
        item.AnchorId = best.Id;
        item.AnchorDx = ax - br.Left;
        item.AnchorDy = ay - br.Top;
        item.X = ax;
        item.Y = ay;
        Log($"[ADD-SNAP] new={item.Id} -> best={best.Id} side={side} left={ax:F1} top={ay:F1}");
    }

   /// <summary>
   /// “关闭按钮”：仅删除该按钮本身，并将其直接子按钮提升为自由按钮（解除锚定、保留各自坐标），
   /// 使粘连组的其余部分不丢失。整组关闭请用 <see cref="CloseGroup"/>（修正#2）。
   /// </summary>
    public void Remove(FloatingButtonItem item)
    {
   // 提升直接子按钮为根：解除它们对本按钮的锚定（它们与各自后代仍保持原有相对布局）。
        foreach (var child in _config.FloatingButtons.Items.Where(i => i.AnchorId == item.Id).ToList())
        {
            child.AnchorId = null;
            child.AnchorDx = 0;
            child.AnchorDy = 0;
        }

        CloseWindowFor(item);
        if (_config.FloatingButtons.Items.Remove(item))
        {
            Changed?.Invoke();
        }
    }

   /// <summary>关闭整个粘连组（从根到全部后代），无论右键点中组内哪个成员（修正#2）。</summary>
    public void CloseGroup(FloatingButtonItem item) => RemoveTree(GetRoot(item));

   /// <summary>删除整棵粘连树（根 + 全部传递后代）。用于“关闭组”与动作被删时的孤儿清理。</summary>
    private void RemoveTree(FloatingButtonItem root)
    {
        var tree = CollectWithDescendants(root);
        foreach (var it in tree) CloseWindowFor(it);

        bool changed = false;
        foreach (var it in tree)
        {
            if (_config.FloatingButtons.Items.Remove(it)) changed = true;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

   /// <summary>
   /// 销毁「配置里已不存在」的悬浮窗口：动作被删除后其条目已从
   /// <see cref="FloatingButtonConfig.Items"/> 清掉，这里把残留的窗口一并关掉，
   /// 避免桌面留一个点不动的死按钮。窗口 Closed 事件会自行从索引里移除，所以只需 Close。
   /// </summary>
    public void PruneOrphanWindows()
    {
        List<FloatingButtonWindow> stale;
        lock (_sync)
        {
            stale = _byItemId
                .Where(kv => !_config.FloatingButtons.Items.Any(i => i.Id == kv.Key))
                .Select(kv => kv.Value)
                .ToList();
        }

        foreach (var w in stale)
        {
            try { w.Close(); } catch { /* 忽略关闭异常 */ }
        }
    }

    private void CloseWindowFor(FloatingButtonItem item)
    {
        if (_byItemId.TryGetValue(item.Id, out var win))
        {
            try { win.Close(); } catch { /* 忽略关闭异常 */ }
        }
    }

    public void BindToCurrentProcess(FloatingButtonItem item)
    {
        var proc = _hooks.CurrentProcessName()?.Trim();
        if (string.IsNullOrWhiteSpace(proc))
        {
            ToastService.Show("无法绑定：当前没有前台进程", ToastType.Warning);
            return;
        }

        item.BoundProcess = proc;
        _byItemId.GetValueOrDefault(item.Id)?.ApplyVisibilityByProcess();
        Changed?.Invoke();
    }

    public void Unbind(FloatingButtonItem item)
    {
        item.BoundProcess = null;
        _byItemId.GetValueOrDefault(item.Id)?.ApplyVisibilityByProcess();
        Changed?.Invoke();
    }

    public void SetShowLabel(FloatingButtonItem item, bool show)
    {
        item.ShowLabel = show;
    }

   /// <summary>前台进程变化时由 App 调用，重算每个按钮的可见性（绑定进程自动隐藏）。</summary>
    public void RefreshVisibilityForProcess(string? procName)
    {
        foreach (var w in _windows) w.ApplyVisibilityByProcess();
    }

   /// <summary>鼠标钩子判断：某物理屏幕坐标是否落在某个可见悬浮按钮内（用于短路面板/手势逻辑）。</summary>
    public bool IsPointInsideAny(int physX, int physY)
    {
        foreach (var w in _windows)
        {
            if (w.Visibility == Visibility.Visible && w.Hwnd != IntPtr.Zero
                && NativeMethods.GetWindowRect(w.Hwnd, out var r))
            {
                if (physX >= r.Left && physX <= r.Right && physY >= r.Top && physY <= r.Bottom)
                    return true;
            }
        }

        return false;
    }

   /// <summary>是否有悬浮按钮正处于拖动中（供全局钩子短路，避免轮盘/手势误触发干扰拖动）。</summary>
    public bool IsDragging => _isDragging;
    private bool _isDragging;

   // ===== 粘连组（落点粘连 + 刚性组移动 + 组整体关闭） =====

   /// <summary>沿锚链向上找到组根（自由按钮自身即根）。</summary>
    private FloatingButtonItem GetRoot(FloatingButtonItem item)
    {
        var cur = item;
        int guard = 0;
        while (!string.IsNullOrEmpty(cur.AnchorId) && guard++ < 256)
        {
            var parent = _config.FloatingButtons.Items.FirstOrDefault(i => i.Id == cur.AnchorId);
            if (parent is null) break;
            cur = parent;
        }

        return cur;
    }

   /// <summary>收集 item 自身及其全部（传递）后代（直接/间接锚定到 item 的按钮）。</summary>
    private List<FloatingButtonItem> CollectWithDescendants(FloatingButtonItem item)
    {
        var result = new List<FloatingButtonItem> { item };
        var queue = new Queue<FloatingButtonItem>();
        queue.Enqueue(item);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var it in _config.FloatingButtons.Items)
            {
                if (it.AnchorId == cur.Id && !result.Contains(it))
                {
                    result.Add(it);
                    queue.Enqueue(it);
                }
            }
        }

        return result;
    }

   /// <summary>从 root 向下重排：所有后代按各自相对锚点的偏移跟随 root 落位（纯 WPF 定位）。</summary>
    private void RelayoutFrom(FloatingButtonItem root)
    {
        foreach (var c in _config.FloatingButtons.Items.Where(i => i.AnchorId == root.Id).ToList())
        {
            c.X = root.X + c.AnchorDx;
            c.Y = root.Y + c.AnchorDy;
            var w = _byItemId.GetValueOrDefault(c.Id);
            if (w is not null) w.SetPositionDip(c.X, c.Y);
            RelayoutFrom(c);
        }
    }

   /// <summary>按下左键开始拖动。
   /// 默认拖动 = 整体移动整个分组；按住 Alt 拖动 = 仅显示半透明跟随图标，原按钮与分组保持不动，
   /// 松手时才摘出该按钮并更新分组（靠近其它按钮则吸附合并，远离则取消分组）。</summary>
    public void BeginDrag(FloatingButtonItem item)
    {
        DragSession++;
        _isDragging = true;
        _dragStarted = false;
        _detachOnDrag = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        Log($"[BEGDRAG] item={item.Id} detach={_detachOnDrag} anchor={item.AnchorId ?? "(root)"}");
    }

   /// <summary>初次产生位移时显示半透明跟随图标（避免 Alt+短按时闪一下幽灵图标）。</summary>
    private void StartDetachGhost(FloatingButtonItem item)
    {
        _ghostBounds = new Rect(item.X, item.Y, item.Size, item.Size);
        var action = _hooks.ResolveAction(item.ActionId);
        if (action is not null)
        {
            DragGhostWindow.ShowGhost(action, _ghostBounds);
        }
    }

   /// <summary>
   /// 取消拖动：只复位「拖动中」标志，不做吸附/落位/保存。
   /// ★ 必须与 <see cref="BeginDrag"/> 严格配对：短按（未移动）抬起、鼠标捕获丢失、窗口关闭都要调用。
   /// 否则 <c>IsDragging</c> 会永久为 true，导致 <c>App.OnMouseEvent</c> 顶部无条件放行 ——
   /// 中键呼不面板、右键呼不出轮盘，且关闭悬浮按钮也不会恢复（管理器级字段，与窗口生命周期无关）。
   /// </summary>
    public void CancelDrag()
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        _dragStarted = false;
        _detachOnDrag = false;
        DragGhostWindow.HideGhost();
        Log("[CANCELDRAG] 复位拖动标志（短按/捕获丢失/窗口关闭）");
    }

   /// <summary>
   /// 拖动中（增量法）：
   /// - 默认拖动：把被拖按钮所在的整个粘连组（根 + 全部传递后代）按位移刚性移动；
   /// - 按住 Alt 拖动：仅移动半透明跟随图标，真实按钮与分组保持原位，松手时才由 EndDrag 更新分组与位置。
   /// 通过 FloatingButtonContext.MoveWindowBy 把每个窗口左上角直接设为已累加的 DIP 坐标（纯 WPF），
   /// 单一坐标源，根除高 DPI 下 SetWindowPos 与 WPF 自身定位打架导致的抖动/闪变。
   /// </summary>
    public void DragToDelta(FloatingButtonItem item, double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;

        if (!_dragStarted)
        {
            _dragStarted = true;
   // 兼容按下后才按 Alt（尚未产生位移）的情形
            if (!_detachOnDrag && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                _detachOnDrag = true;
            }
            if (_detachOnDrag)
            {
                StartDetachGhost(item);
            }
        }

        if (_detachOnDrag)
        {
            _ghostBounds = new Rect(_ghostBounds.Left + dx, _ghostBounds.Top + dy,
                                    _ghostBounds.Width, _ghostBounds.Height);
            DragGhostWindow.MoveGhostBy(dx, dy);
            return;
        }

        var members = CollectWithDescendants(GetRoot(item));

   // 先更新所有成员的配置坐标
        foreach (var m in members)
        {
            m.X += dx;
            m.Y += dy;
        }

   // 再把每个窗口左上角设为已累加的 DIP 坐标（纯 WPF，单一坐标源）
        if (_moveWindowBy is not null)
        {
            foreach (var m in members)
            {
                _moveWindowBy(m, dx, dy);
            }
        }
    }

   /// <summary>
   /// Alt 拖动松手时把单个按钮从粘连组中摘出（拖出取消分组）：
   /// - 其子节点改挂到它的原父节点，并换算为相对原父节点的偏移以保持各自绝对位置（不再用旧偏移“补位”，
   ///   避免二维分组里多个子节点落到同一个槽位）；随后级联重算子节点窗口位置；
   ///   若它是组根，则余下成员原地重选第一个子节点为新根；
   /// - 自身清除锚定成为自由按钮，后续拖动只移动它自己。
   /// 松手仍在原分组附近时由 EndDrag 重新吸附回去；远离则保持取消分组。
   /// </summary>
    private void DetachSingleForDrag(FloatingButtonItem item)
    {
        var items = _config.FloatingButtons.Items;
        var parent = !string.IsNullOrEmpty(item.AnchorId)
            ? items.FirstOrDefault(i => i.Id == item.AnchorId)
            : null;
        var children = items.Where(i => i.AnchorId == item.Id).ToList();

   // 先断开自身锚定
        item.AnchorId = null;
        item.AnchorDx = 0;
        item.AnchorDy = 0;

        if (parent is not null)
        {
            // 子节点改挂原父：按它们当前的绝对位置换算新偏移，保持空间位置不变。
            // 旧实现直接沿用相对被拖按钮的偏移：2×2 分组里右下子节点改挂后会落到
            // 左下兄弟的坐标上，两个窗口完全重叠。
            foreach (var c in children)
            {
                c.AnchorId = parent.Id;
                c.AnchorDx = c.X - parent.X;
                c.AnchorDy = c.Y - parent.Y;
                _byItemId.GetValueOrDefault(c.Id)?.SetPositionDip(c.X, c.Y);
                RelayoutFrom(c);
            }
        }
        else if (children.Count > 0)
        {
   // 组根被单独拖出：其余成员原地组成新组（第一个子节点提升为新根，其余兄弟保持绝对位置改挂它）
            var newRoot = children[0];
            newRoot.AnchorId = null;
            newRoot.AnchorDx = 0;
            newRoot.AnchorDy = 0;
            foreach (var c in children.Skip(1))
            {
                c.AnchorId = newRoot.Id;
                c.AnchorDx = c.X - newRoot.X;
                c.AnchorDy = c.Y - newRoot.Y;
            }
        }

        Log($"[DETACH] 拖出 {item.Id}：parent={parent?.Id ?? "(无/组根)"} children={children.Count}");
    }

   /// <summary>
   /// 松开时：
   /// - Alt 拖出：按半透明跟随图标的最终落点，先摘出该按钮（其余成员自动补位）再按需吸附合并；
   /// - 默认整组拖动：若落在某个"不相关"按钮的四侧附近（阈值 SnapThreshold），则以"组根"为锚定对象
   ///   把整棵组挂靠到该按钮（保持组内相对布局）；未命中则解除组根原有锚定。
   /// 吸附判定使用各按钮的实际可见矩形（含"显示文字"标签，修正 #4 错位）。
   /// </summary>
    public void EndDrag(FloatingButtonItem item)
    {
        try
        {
            if (_detachOnDrag)
            {
                EndDetachDrag(item);
                return;
            }

            var self = _byItemId.GetValueOrDefault(item.Id);
            if (self is not null)
            {
   // 被拖按钮（成员）的实际可见矩形（含“显示文字”标签，修正 #4 吸附错位）。
                var sb = self.ScreenBounds;

                Log($"[ENDDRAG] self=({sb.Left:F1},{sb.Top:F1}) size=({sb.Width:F1}x{sb.Height:F1}) others={_windows.Count}");

                var group = CollectWithDescendants(GetRoot(item));
                var groupIds = new HashSet<string>(group.Select(g => g.Id));
                var groupRects = group
                    .Select(g => _byItemId.GetValueOrDefault(g.Id)?.ScreenBounds)
                    .Where(r => r is { Width: > 0, Height: > 0 })
                    .Select(r => r!.Value)
                    .ToList();
                if (groupRects.Count == 0)
                {
                    groupRects.Add(sb);
                }

                TryFindSnapTarget(sb, groupIds, out var best, out int bestSide, out double bestDist, groupRects);

   // 沿锚链回溯求“组根”当前左上角（拖动中整组刚性移动，offset 链不变）。
                var root = GetRoot(item);
                double rx = item.X, ry = item.Y;
                var cur = item;
                int guard = 0;
                while (cur.Id != root.Id && !string.IsNullOrEmpty(cur.AnchorId) && guard++ < 256)
                {
                    var parent = _config.FloatingButtons.Items.FirstOrDefault(i => i.Id == cur.AnchorId);
                    if (parent is null) break;
                    rx -= cur.AnchorDx;
                    ry -= cur.AnchorDy;
                    cur = parent;
                }
                double memOffX = item.X - rx; // 被拖成员相对组根的偏移（拖动前后恒定）
                double memOffY = item.Y - ry;

                if (best is not null)
                {
                    var bw = _byItemId.GetValueOrDefault(best.Id);
                    if (bw is null) return;
                    var br = bw.ScreenBounds;
                    Log($"[ENDDRAG] SNAP best=({br.Left:F1},{br.Top:F1}) side={bestSide} dist={bestDist:F1}");
                    ComputeSnappedTopLeft(bestSide, br, sb.Width, sb.Height, out double ax, out double ay);

   // 以组根为锚定对象，整组一起挂靠到 best，保持相对布局（修正 #2/#4 拖动破坏组）。
                    double rootAX = ax - memOffX;
                    double rootAY = ay - memOffY;
                    root.AnchorId = best.Id;
                    root.AnchorDx = rootAX - br.Left;
                    root.AnchorDy = rootAY - br.Top;
                    _byItemId.GetValueOrDefault(root.Id)?.SetPositionDip(rootAX, rootAY);
                    RelayoutFrom(root);
                }
                else
                {
   // 未命中：解除组根原有锚定，整组落为自由按钮（保持相对布局，不破坏组）。
                    if (!string.IsNullOrEmpty(root.AnchorId))
                    {
                        root.AnchorId = null;
                        root.AnchorDx = 0;
                        root.AnchorDy = 0;
                    }
                }
            }
        }
        finally
        {
            DragGhostWindow.HideGhost();
            _isDragging = false;
            _dragStarted = false;
            _detachOnDrag = false;
        }
    }

   /// <summary>Alt 拖出松手：按幽灵图标最终落点摘出该动作（其余成员保持原绝对位置），再按统一吸附规则合并分组。</summary>
    private void EndDetachDrag(FloatingButtonItem item)
    {
        // 幽灵图标固定 48×48；若按钮开了「显示文字」，真实窗口会更高。吸附校验必须
        // 用真实的可见尺寸，否则按上/下贴靠时仍会让标签压到目标按钮。
        var sb = _ghostBounds;
        var self = _byItemId.GetValueOrDefault(item.Id);
        if (self is not null)
        {
            var current = self.ScreenBounds;
            if (current.Width > 0 && current.Height > 0)
            {
                sb = new Rect(_ghostBounds.Left, _ghostBounds.Top, current.Width, current.Height);
            }
        }
   // 解组后子节点改挂原父、留在原地，不再是会随本按钮移动的成员；
        // 因此只排除按钮自身，其余按钮（包括原父子节点）都是落点碰撞障碍。
        var exclude = new HashSet<string> { item.Id };
        TryFindSnapTarget(sb, exclude, out var best, out int bestSide, out _);

        double ax, ay;
        if (best is not null)
        {
            var bw = _byItemId.GetValueOrDefault(best.Id);
            if (bw is null) return;
            var br = bw.ScreenBounds;
            if (br.Width <= 0 || br.Height <= 0) return;
            ComputeSnappedTopLeft(bestSide, br, sb.Width, sb.Height, out ax, out ay);
        }
        else
        {
            ax = sb.Left;
            ay = sb.Top;
        }

   // 只在松手时真正更新分组状态：其余成员自动补位，本按钮移到落点
        DetachSingleForDrag(item);
        item.X = ax;
        item.Y = ay;
        _byItemId.GetValueOrDefault(item.Id)?.SetPositionDip(ax, ay);

        if (best is not null)
        {
            var br = _byItemId.GetValueOrDefault(best.Id)!.ScreenBounds;
            item.AnchorId = best.Id;
            item.AnchorDx = ax - br.Left;
            item.AnchorDy = ay - br.Top;
            Log($"[ENDDETACH] SNAP best={best.Id} side={bestSide} left={ax:F1} top={ay:F1}");
        }
        else
        {
            Log($"[ENDDETACH] FREE left={ax:F1} top={ay:F1}");
        }
    }

   /// <summary>
   /// 在现有悬浮按钮窗口中寻找可吸附的目标：
   /// 1) 优先直接叠放在某个按钮上（重叠面积最大者）；按中心相对方向选贴靠边，若该侧槽位已被其它按钮占用，
   ///    依次尝试其余三侧，取第一个空闲槽位；
   /// 2) 否则在四边邻接候选中（距离 ≤ SnapThreshold 且轴向重叠）按距离从近到远找第一个槽位空闲的。
   /// 关键：贴靠后的落点矩形必须不与任何其它按钮重叠，避免“拖到已合并的分组上时贴到已占用的槽位、
   /// 把原成员盖住”（如 A 在 B 正上方，拖 C 到两者之间时若按 B 的下侧算会正好压在 A 上）。
   /// </summary>
    private bool TryFindSnapTarget(Rect sb, HashSet<string> excludeIds, out FloatingButtonItem? best, out int bestSide, out double bestDist, IReadOnlyList<Rect>? movedRects = null)
    {
        best = null;
        bestSide = 0;
        bestDist = SnapThreshold;
        movedRects ??= new[] { sb };

        var candidates = new List<(FloatingButtonItem Item, Rect Rect)>();
        foreach (var o in _windows)
        {
            if (excludeIds.Contains(o.Item.Id)) continue;
   // 用各按钮实际可见矩形（含标签），与拖动坐标系一致。
            var r = o.ScreenBounds;
            if (r.Width <= 0 || r.Height <= 0) continue;
            candidates.Add((o.Item, r));
        }

        // 1) 直接叠放：按重叠面积从大到小尝试；同一目标先按中心方向、再尝试其余三侧
        var overlaps = new List<(FloatingButtonItem Item, Rect Rect, double Score, int PreferredSide)>();
        foreach (var (item, r) in candidates)
        {
            double overlapW = Math.Min(sb.Right, r.Right) - Math.Max(sb.Left, r.Left);
            double overlapH = Math.Min(sb.Bottom, r.Bottom) - Math.Max(sb.Top, r.Top);
            if (overlapW <= 0 || overlapH <= 0) continue;

            double cx = (sb.Left + sb.Right) / 2 - (r.Left + r.Right) / 2;
            double cy = (sb.Top + sb.Bottom) / 2 - (r.Top + r.Bottom) / 2;
            int side = Math.Abs(cx) >= Math.Abs(cy)
                ? (cx >= 0 ? 1 : 3)
                : (cy >= 0 ? 2 : 4);
            overlaps.Add((item, r, overlapW * overlapH, side));
        }

        foreach (var cand in overlaps.OrderByDescending(o => o.Score))
        {
            foreach (int side in SideTryOrder(cand.PreferredSide))
            {
                if (IsSnapSlotFree(cand.Rect, side, sb, excludeIds, movedRects))
                {
                    best = cand.Item;
                    bestSide = side;
                    bestDist = 0;
                    return true;
                }
            }
        }

        // 2) 邻边吸附：按距离从近到远取第一个槽位空闲的候选
        var sides = new List<(FloatingButtonItem Item, int Side, double Dist)>();
        foreach (var (item, r) in candidates)
        {
   // 右侧：本左缘 ≈ 对方右缘 + gap，纵向重叠
            double dRight = sb.Left - (r.Right + SnapGap);
            if (Math.Abs(dRight) <= SnapThreshold && OverlapY(sb, r))
                sides.Add((item, 1, Math.Abs(dRight)));

   // 下侧：本上缘 ≈ 对方下缘 + gap，横向重叠
            double dBelow = sb.Top - (r.Bottom + SnapGap);
            if (Math.Abs(dBelow) <= SnapThreshold && OverlapX(sb, r))
                sides.Add((item, 2, Math.Abs(dBelow)));

   // 左侧：本右缘 ≈ 对方左缘 - gap，纵向重叠
            double dLeft = r.Left - (sb.Right + SnapGap);
            if (Math.Abs(dLeft) <= SnapThreshold && OverlapY(sb, r))
                sides.Add((item, 3, Math.Abs(dLeft)));

   // 上侧：本下缘 ≈ 对方上缘 - gap，横向重叠
            double dAbove = r.Top - (sb.Bottom + SnapGap);
            if (Math.Abs(dAbove) <= SnapThreshold && OverlapX(sb, r))
                sides.Add((item, 4, Math.Abs(dAbove)));
        }

        foreach (var c in sides.OrderBy(s => s.Dist))
        {
            var target = candidates.FirstOrDefault(x => x.Item.Id == c.Item.Id).Rect;
            if (target.Width <= 0 || target.Height <= 0) continue;
            if (!IsSnapSlotFree(target, c.Side, sb, excludeIds, movedRects)) continue;

            best = c.Item;
            bestSide = c.Side;
            bestDist = c.Dist;
            return true;
        }

        return false;
    }

   /// <summary>首选贴靠边 + 其余三边的尝试顺序（贴靠方向对应槽位被占时依次换边）。</summary>
    private static int[] SideTryOrder(int preferred) => preferred switch
    {
        1 => new[] { 1, 2, 4, 3 },
        2 => new[] { 2, 1, 3, 4 },
        3 => new[] { 3, 2, 4, 1 },
        _ => new[] { 4, 1, 3, 2 },
    };

   /// <summary>校验：把 sb 贴靠到 target 的 side 后，所得矩形是否不与任何其它悬浮按钮（excludeIds 之外）重叠。</summary>
    private bool IsSnapSlotFree(Rect target, int side, Rect sb, HashSet<string> excludeIds, IReadOnlyList<Rect>? movedRects = null)
    {
        ComputeSnappedTopLeft(side, target, sb.Width, sb.Height, out double ax, out double ay);
        var slot = new Rect(ax, ay, sb.Width, sb.Height);
        movedRects ??= new[] { sb };
        double shiftX = slot.X - sb.X;
        double shiftY = slot.Y - sb.Y;

        var obstacles = new List<Rect>();
        foreach (var o in _windows)
        {
            if (excludeIds.Contains(o.Item.Id)) continue;
            var r = o.ScreenBounds;
            if (r.Width > 0 && r.Height > 0) obstacles.Add(r);
        }

        return !AnyMovedRectOverlaps(movedRects, shiftX, shiftY, obstacles);
    }

    /// <summary>整组移动后的所有成员矩形是否与任一障碍重叠（离线几何回归入口）。</summary>
    internal static bool AnyMovedRectOverlaps(
        IReadOnlyList<Rect> movedRects, double shiftX, double shiftY, IEnumerable<Rect> obstacles)
    {
        foreach (var moved in movedRects)
        {
            // 被移动的可能是整个粘连组：每个成员都会按同一位移落位，都要参与碰撞校验。
            var candidate = new Rect(moved.X + shiftX, moved.Y + shiftY, moved.Width, moved.Height);
            foreach (var r in obstacles)
            {
                if (candidate.Left < r.Right - 0.5 && r.Left < candidate.Right - 0.5
                    && candidate.Top < r.Bottom - 0.5 && r.Top < candidate.Bottom - 0.5)
                {
                    return true;
                }
            }
        }

        return false;
    }

   /// <summary>按吸附方向计算贴靠后的目标左/上坐标：1=右侧顶对齐 2=下侧左对齐 3=左侧顶对齐 4=上侧左对齐。</summary>
    private static void ComputeSnappedTopLeft(int side, Rect target, double selfWidth, double selfHeight, out double left, out double top)
    {
        if (side == 1) { left = target.Right + SnapGap; top = target.Top; }
        else if (side == 2) { left = target.Left; top = target.Bottom + SnapGap; }
        else if (side == 3) { left = target.Left - SnapGap - selfWidth; top = target.Top; }
        else { left = target.Left; top = target.Top - SnapGap - selfHeight; }
    }

    private static bool OverlapY(Rect a, Rect b) => a.Top < b.Bottom && b.Top < a.Bottom;
    private static bool OverlapX(Rect a, Rect b) => a.Left < b.Right && b.Left < a.Right;

   // ===== 右键菜单（管理器单例，避免多菜单共存；订阅全局鼠标钩子外部点击关闭，修正#3） =====

    private Window? _menuWindow;
    private IntPtr _menuHwnd;

   /// <summary>是否有悬浮按钮右键菜单处于打开状态（供全局鼠标钩子判断外部点击关闭）。</summary>
    public bool IsMenuOpen => _menuWindow is not null;

    public void OpenContextMenu(FloatingButtonItem item, FloatingButtonWindow owner)
    {
        CloseContextMenu();

        NativeMethods.GetCursorPos(out var cp);
        var (msx, msy) = owner.Hwnd != IntPtr.Zero ? NativeMethods.GetScale(owner.Hwnd) : (1.0, 1.0);
        double menuLeft = cp.x / msx;
        double menuTop = cp.y / msy;
        Log($"[MENU] phys=({cp.x},{cp.y}) scale=({msx:F3},{msy:F3}) -> Left={menuLeft:F1} Top={menuTop:F1}");

        var action = _hooks.ResolveAction(item.ActionId);

        var menu = new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.25f },
            SnapsToDevicePixels = true,
        };

        var panel = new StackPanel { MinWidth = 150 };

        void AddItem(string header, Action act)
        {
            var tb = new TextBlock
            {
                Text = header,
                FontSize = 12,
                Padding = new Thickness(16, 6, 16, 6),
                Cursor = Cursors.Hand,
            };
            tb.MouseEnter += (_, _) => tb.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xF3, 0xFF));
            tb.MouseLeave += (_, _) => tb.Background = Brushes.Transparent;
            tb.MouseLeftButtonUp += (_, _) => { CloseContextMenu(); act(); };
            panel.Children.Add(tb);
        }

        if (action is not null)
        {
            AddItem("运行", () => _ = _hooks.RunAction(action, NativeMethods.GetForegroundWindow()));
            AddItem("编辑", () => _ = _hooks.EditAction(action));
        }

        AddItem("绑定到当前进程", () => BindToCurrentProcess(item));

        var unbindTb = new TextBlock
        {
            Text = "解除进程绑定",
            FontSize = 12,
            Padding = new Thickness(16, 6, 16, 6),
            Cursor = Cursors.Hand,
            Opacity = string.IsNullOrWhiteSpace(item.BoundProcess) ? 0.4 : 1.0,
        };
        unbindTb.MouseEnter += (_, _) => unbindTb.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xF3, 0xFF));
        unbindTb.MouseLeave += (_, _) => unbindTb.Background = Brushes.Transparent;
        unbindTb.MouseLeftButtonUp += (_, _) => { CloseContextMenu(); Unbind(item); };
        panel.Children.Add(unbindTb);

        panel.Children.Add(new Rectangle
        {
            Height = 1,
            Margin = new Thickness(4, 2, 4, 2),
            Fill = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
        });

   // 显示文字（复选样式）：切换标签并即时刷新按钮视觉。
        var labelTb = new TextBlock
        {
            Text = (item.ShowLabel ? "✓ " : "      ") + "显示文字",
            FontSize = 12,
            Padding = new Thickness(16, 6, 16, 6),
            Cursor = Cursors.Hand,
        };
        labelTb.MouseEnter += (_, _) => labelTb.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xF3, 0xFF));
        labelTb.MouseLeave += (_, _) => labelTb.Background = Brushes.Transparent;
        labelTb.MouseLeftButtonUp += (_2, _3) =>
        {
            bool next = !item.ShowLabel;
            item.ShowLabel = next;
            owner.SetShowLabel(next);
            SetShowLabel(item, next);
            labelTb.Text = (next ? "✓ " : "      ") + "显示文字";
        };
        panel.Children.Add(labelTb);

        AddItem("管理悬浮按钮…", () => _hooks.OpenManager());

        panel.Children.Add(new Rectangle
        {
            Height = 1,
            Margin = new Thickness(4, 2, 4, 2),
            Fill = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
        });

        AddItem("关闭按钮", () => Remove(item));
        AddItem("关闭组", () => CloseGroup(item));

        menu.Child = panel;

        _menuWindow = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = menuLeft,
            Top = menuTop,
            Content = menu,
            SizeToContent = SizeToContent.WidthAndHeight,
        };
        _menuWindow.SourceInitialized += (_, __) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(_menuWindow).Handle;
            int ex = NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(h, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);
        };
   // 外部点击统一由全局鼠标钩子（App.OnMouseEvent）关闭本菜单，杜绝多菜单共存 / 不消失（修正 #3）。
   // 失焦兜底：极少数钩子未运行时仍能关闭。
        _menuWindow.Deactivated += (_, _) => CloseContextMenu();
        _menuWindow.Show();
   // 一次性 SetWindowPos 把菜单精确钉到物理光标处（绕过 DIP 落地误差），杜绝 0,0 闪烁与偏移。
        var mHwnd = new System.Windows.Interop.WindowInteropHelper(_menuWindow).Handle;
        _menuHwnd = mHwnd;
        NativeMethods.SetWindowPos(mHwnd, IntPtr.Zero, cp.x, cp.y, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    public void CloseContextMenu()
    {
        if (_menuWindow is not null)
        {
            try { _menuWindow.Close(); } catch { /* 忽略 */ }
            _menuWindow = null;
            _menuHwnd = IntPtr.Zero;
        }
    }

   /// <summary>判断物理屏幕坐标是否落在当前右键菜单窗口内（供全局钩子关闭用，无需 DPI 换算）。</summary>
    public bool IsMenuPointInside(int physX, int physY)
    {
        if (_menuWindow is null || _menuHwnd == IntPtr.Zero) return false;
        if (NativeMethods.GetWindowRect(_menuHwnd, out var r))
        {
            return physX >= r.Left && physX <= r.Right && physY >= r.Top && physY <= r.Bottom;
        }
        return false;
    }

    private static void Log(string msg)
    {
        try { Logger.Info("[悬浮] " + msg); }
        catch { /* 忽略日志异常 */ }
    }

    public void Dispose()
    {
        CloseContextMenu();
        ClearWindows();
    }

    private void ClearWindows()
    {
        foreach (var w in _windows.ToList())
        {
            try { w.Close(); } catch { /* 忽略关闭异常 */ }
        }

        _windows.Clear();
        _byItemId.Clear();
    }

    private FloatingButtonWindow CreateWindow(FloatingButtonItem item, ActionBase action, bool centerOnCursor = false)
    {
        FloatingButtonWindow? win = null;
   // 用惰性获取器捕获 win，使 EditAction 在编辑完成后能刷新对应窗口显示。
        var ctx = BuildContext(() => win);
        win = new FloatingButtonWindow(item, action, ctx, centerOnCursor);
        win.Closed += (_, _) =>
        {
            lock (_sync)
            {
                _windows.Remove(win);
                _byItemId.Remove(item.Id);
            }
        };

        lock (_sync)
        {
            _windows.Add(win);
            _byItemId[item.Id] = win;
        }

        win.Show();
        return win;
    }

    private FloatingButtonContext BuildContext(Func<FloatingButtonWindow?> getWin)
    {
        return new FloatingButtonContext
        {
            ResolveAction = id => _hooks.ResolveAction(id),
            RunAction = (a, hwnd) => _hooks.RunAction(a, hwnd),
            EditAction = async a =>
            {
                await _hooks.EditAction(a);
                var fresh = _hooks.ResolveAction(a.Id);
                if (fresh is not null) getWin()?.RefreshAction(fresh);
            },
            RequestClose = item => Remove(item),
            CloseGroup = item => CloseGroup(item),
            BindToCurrentProcess = item => BindToCurrentProcess(item),
            UnbindProcess = item => Unbind(item),
            SetShowLabel = (item, v) => SetShowLabel(item, v),
            OpenManager = _ => _hooks.OpenManager(),
            OpenContextMenu = (it, win) => OpenContextMenu(it, win),
            BeginDrag = it => BeginDrag(it),
            DragToDelta = (it, dx, dy) => DragToDelta(it, dx, dy),
            MoveWindowBy = (it, dx, dy) =>
            {
                var w = _byItemId.GetValueOrDefault(it.Id);
                if (w is not null) w.SetPositionDip(it.X, it.Y);
            },
            EndDrag = it => EndDrag(it),
            CancelDrag = () => CancelDrag(),
            CurrentProcessName = () => _hooks.CurrentProcessName(),
            ResolveInputTarget = () => _hooks.ResolveInputTarget(),
   // 按钮位置只在内存里，不落盘（见类注释）
            NotifyPositionChanged = _ => { }
        };
    }
}
