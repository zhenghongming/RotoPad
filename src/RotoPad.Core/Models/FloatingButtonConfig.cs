using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RotoPad.Core.Models;

/// <summary>
/// 悬浮动作按钮配置。
/// 把某个动作钉在桌面任意位置，常驻显示、可拖动 / 关闭 / 编辑 / 绑定进程自动隐藏。
/// 仅持久化“按钮→动作”链接与位置，不复制动作本体。
/// </summary>
public class FloatingButtonConfig
{
   /// <summary>是否启用悬浮按钮功能总开关。关闭后不创建任何悬浮窗口。</summary>
    public bool Enabled { get; set; } = true;

   /// <summary>
   /// 已悬浮的按钮列表（按创建顺序）。
   /// 悬浮按钮是“软件运行期间的临时功能”，重启程序后不应继续维持，
   /// 因此用 <see cref="JsonIgnore"/> 使其不写入 config.json（仅内存态）。
   /// </summary>
    [JsonIgnore]
    public List<FloatingButtonItem> Items { get; set; } = new();
}

/// <summary>
/// 单个悬浮按钮的持久化描述。
/// X / Y 为窗口左上角的 WPF 逻辑坐标（与窗口 Left / Top 一致，多显示器下可为负值）。
/// </summary>
public class FloatingButtonItem
{
   /// <summary>按钮自身 Id（用于配置内唯一标识与删除）。</summary>
    public string Id { get; set; } = System.Guid.NewGuid().ToString();

   /// <summary>绑定的动作 Id（指向任意动作页中的动作，含扩展页）。</summary>
    public string ActionId { get; set; } = string.Empty;

   /// <summary>窗口左上角 X（WPF 逻辑坐标）。</summary>
    public double X { get; set; }

   /// <summary>窗口左上角 Y（WPF 逻辑坐标）。</summary>
    public double Y { get; set; }

   /// <summary>
   /// 绑定进程名（如 "notepad"）。非空时仅当该进程处于前台才显示按钮，否则自动隐藏
   /// （按进程关联显示）。为空表示始终显示。
   /// </summary>
    public string? BoundProcess { get; set; }

   /// <summary>按钮直径（逻辑像素）。默认 48。</summary>
    public double Size { get; set; } = 48;

   /// <summary>是否在按钮下方显示动作名称标签。默认关。</summary>
    public bool ShowLabel { get; set; }

   /// <summary>
   /// 粘连（吸附）到的目标按钮 Id（将按钮放在另一个按钮右侧/下侧自动粘连）。
   /// 为空表示自由按钮；非空表示本按钮随目标按钮一起移动（组移动）。
   /// </summary>
    public string? AnchorId { get; set; }

   /// <summary>相对锚点左上角的偏移 X（锚点移动时本按钮跟随，保持相对位置）。</summary>
    public double AnchorDx { get; set; }

    /// <summary>相对锚点左上角的偏移 Y。</summary>
    public double AnchorDy { get; set; }

    /// <summary>
    /// 本次吸附贴靠边：1=右侧、2=下方、3=左侧、4=上方；0=无贴靠信息（自由/斜向偏移，保持旧行为）。
    /// 仅运行期使用（Items 本身不落盘），用于父项尺寸变化时按真实贴靠边重排。
    /// </summary>
    public int SnapSide { get; set; }

    /// <summary>
    /// 当组根是通过某个成员吸附到 SnapSide 指定边时，记录该成员 Id；
    /// 为空或等于自身 Id 表示锚定关系直接作用在本按钮上。
    /// </summary>
    public string? SnapMemberId { get; set; }
}
