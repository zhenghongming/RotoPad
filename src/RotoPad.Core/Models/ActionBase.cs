using System.Text.Json.Serialization;

namespace RotoPad.Core.Models;

/// <summary>
/// 动作基类（面板上的一个格子 = 图标 + 名称）。
/// 用 $type 判别符做多态反序列化。
/// </summary>
[JsonDerivedType(typeof(SimpleAction), "simple")]
[JsonDerivedType(typeof(ComboAction), "combo")]
[JsonDerivedType(typeof(TextAction), "text")]
public abstract class ActionBase
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString();

    public string Name { get; set; } = "新动作";

   /// <summary>图标：本地文件路径或 base64（支持 SVG 与内置矢量图标）。</summary>
    public string Icon { get; set; } = string.Empty;

   /// <summary>可选全局快捷键（如 "Ctrl+Alt+N"）。</summary>
    public string? Hotkey { get; set; }

   /// <summary>
   /// 扩展模式位置键（如 "1"、"A"、"F1"、"D1"）。用于两段式扩展热键：
   /// 先按动作页的扩展热键进入扩展模式，再按此位置键直接执行本动作。
   /// 可空；为空表示本动作不参与扩展模式。
   /// </summary>
    public string? PositionKey { get; set; }

   /// <summary>
   /// 所属分组名称；null 或空字符串表示归入“默认”分组。
   /// 分组仅在快捷面板内用于切换显示，不影响动作的执行与持久化结构（向后兼容旧 JSON）。
   /// </summary>
    public string? Group { get; set; }

   /// <summary>
   /// 在所属分组内的槽位序号（0-based，行优先 = Row * Columns + Col）。
   /// null 表示尚未分配（加载/重建时按列表顺序补齐到空闲槽位）。
   /// 删除动作后该序号空缺即形成“空洞”，其余动作不前移；
   /// 拖拽/新建通过设置此值来精确落点。该字段随动作持久化，对面板 VM 重建免疫。
   /// </summary>
    public int? Position { get; set; }

    public abstract ActionKind Kind { get; }
}
