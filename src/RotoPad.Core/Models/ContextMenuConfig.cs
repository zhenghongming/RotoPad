namespace RotoPad.Core.Models;

/// <summary>
/// 上下文右键菜单配置。
/// 在光标处弹出一个竖向动作列表（类似 Windows 右键菜单样式），列表内容按前台进程
/// 上下文（复用 ContextPageRule）筛选当前分组的动作；作为网格面板 / 轮盘之外的第三种弹窗。
/// </summary>
public class ContextMenuConfig
{
   /// <summary>是否启用上下文右键菜单。</summary>
    public bool Enabled { get; set; } = false;

   /// <summary>触发方式：指定热键 / 右键。</summary>
    public ContextMenuTriggerType Trigger { get; set; } = ContextMenuTriggerType.Hotkey;

   /// <summary>热键组合（Trigger=Hotkey 时生效），如 "Ctrl+Alt+M"。</summary>
    public string? Hotkey { get; set; } = "Ctrl+Alt+M";
}
