using System;
using System.Threading.Tasks;
using RotoPad.App.Views;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 悬浮按钮与宿主（App）之间的回调桥。
/// 由 <see cref="FloatingButtonManager"/> 构建并注入到每个 <see cref="Views.FloatingButtonWindow"/>，
/// 窗口只负责渲染与交互，所有“真正的业务动作”都委托回 App（解析/执行/编辑/持久化）。
/// </summary>
public sealed class FloatingButtonContext
{
   /// <summary>按动作 Id 解析动作实体（跨全部动作页，含扩展页）。</summary>
    public Func<string, ActionBase?> ResolveAction { get; init; } = _ => null;

   /// <summary>执行动作；targetHwnd 为点击瞬间记录的前台窗口（用于键盘类动作投递目标）。</summary>
    public Func<ActionBase, IntPtr, Task> RunAction { get; init; } = (_, _) => Task.CompletedTask;

   /// <summary>编辑动作（Shift+点击 / 右键“编辑”）。</summary>
    public Func<ActionBase, Task> EditAction { get; init; } = _ => Task.CompletedTask;

   /// <summary>请求关闭（删除）该按钮。</summary>
    public Action<FloatingButtonItem> RequestClose { get; init; } = _ => { };

   /// <summary>关闭整个粘连组（从根到全部后代），无论右键点中组内哪个成员。</summary>
    public Action<FloatingButtonItem> CloseGroup { get; init; } = _ => { };

   /// <summary>将该按钮绑定到“当前前台进程”（仅在该进程前台时显示）。</summary>
    public Action<FloatingButtonItem> BindToCurrentProcess { get; init; } = _ => { };

   /// <summary>解除进程绑定（始终显示）。</summary>
    public Action<FloatingButtonItem> UnbindProcess { get; init; } = _ => { };

   /// <summary>切换名称标签显示。</summary>
    public Action<FloatingButtonItem, bool> SetShowLabel { get; init; } = (_, _) => { };

   /// <summary>打开悬浮按钮管理窗口。</summary>
    public Action<FloatingButtonItem> OpenManager { get; init; } = _ => { };

   /// <summary>打开右键菜单（菜单由管理器单例持有，避免多菜单共存；修正#3）。</summary>
    public Action<FloatingButtonItem, FloatingButtonWindow> OpenContextMenu { get; init; } = (_, _) => { };

   /// <summary>当前前台进程名（用于绑定进程时取“当前进程”）。</summary>
    public Func<string?> CurrentProcessName { get; init; } = () => null;

   /// <summary>
   /// 键盘类动作（发送按键 / 文本）的投递目标窗口。
   /// 点击悬浮按钮时窗口会被激活，此时 <c>GetForegroundWindow()</c> 已经是按钮自己，
   /// 直接取它会把文字发给一个没有输入框的窗口（表现为「没输入」或「只输入后面几个字符」）。
   /// 由宿主返回「点击发生前的那个外部前台窗口」。
   /// </summary>
    public Func<IntPtr> ResolveInputTarget { get; init; } = () => IntPtr.Zero;

   // ===== 拖动 / 粘连组（增强） =====

   /// <summary>按下左键开始拖动时调用：记录同一粘连组内所有按钮的起始位置。</summary>
    public Action<FloatingButtonItem> BeginDrag { get; init; } = _ => { };

   /// <summary>
   /// 拖动中调用（增量法）：把被拖按钮所在的整个粘连组按同一位移 (dx,dy) 刚性移动。
   /// dx/dy 为这一帧的光标位移（屏幕坐标增量），直接累加，不比较窗口与屏幕坐标。
   /// </summary>
    public Action<FloatingButtonItem, double, double> DragToDelta { get; init; } = (_, _, _) => { };

   /// <summary>
   /// 把指定按钮的窗口左上角设为已累加好的 DIP 坐标（通过 FloatingButtonWindow.SetPositionDip，纯 WPF）。
   /// 由管理器在 DragToDelta 内对组内每个成员调用，与拖动增量累加使用同一坐标系，根除闪变。
   /// </summary>
    public Action<FloatingButtonItem, double, double> MoveWindowBy { get; init; } = (_, _, _) => { };

   /// <summary>
   /// 松开时调用：若落在某个不相关按钮的右侧/下侧附近，则粘连（锚定）到该按钮；否则保持当前位置。
   /// 会同步所有组内按钮坐标并持久化。
   /// </summary>
    public Action<FloatingButtonItem> EndDrag { get; init; } = _ => { };

   /// <summary>
   /// 取消拖动：只复位管理器的「拖动中」标志，不做吸附与落位。
   /// 短按（未移动）、捕获丢失、窗口关闭时必须调用 —— 否则 <c>IsDragging</c> 残留会让全局鼠标钩子
   /// 永久放行，中键面板与右键轮盘都呼不出来。
   /// </summary>
    public Action CancelDrag { get; init; } = () => { };

   /// <summary>位置变更后由窗口回调，触发防抖持久化。</summary>
    public Action<FloatingButtonItem> NotifyPositionChanged { get; init; } = _ => { };
}
