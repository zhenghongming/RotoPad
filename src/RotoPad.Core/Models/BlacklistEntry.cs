namespace RotoPad.Core.Models;

/// <summary>
/// 黑名单条目：命中后在该窗口/进程中禁用面板呼出。
/// 用于在全屏游戏、虚拟机等不希望 RotoPad 干扰的软件上停用触发。
/// </summary>
public class BlacklistEntry
{
   /// <summary>进程名（不含 .exe），支持尾部 * 通配，如 "chrome" / "vmware*"。</summary>
    public string ProcessName { get; set; } = string.Empty;

   /// <summary>窗口标题包含（模糊匹配，可空）。为空表示只按进程名匹配。</summary>
    public string WindowTitle { get; set; } = string.Empty;

   /// <summary>窗口类名（可选，进阶匹配）。</summary>
    public string WindowClass { get; set; } = string.Empty;
}
