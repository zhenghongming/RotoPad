namespace RotoPad.Core.Models;

/// <summary>
/// 上下文动作页规则：当某个前台进程处于激活时，自动切换面板显示到指定分组。
/// 形如：进程 "code"（VS Code）→ 分组 "开发"，进程 "devenv"（Visual Studio）→ 分组 "开发"。
/// </summary>
public class ContextPageRule
{
   /// <summary>进程名（不含 .exe），支持尾部 * 通配，如 "code" / "devenv" / "chrome*"。</summary>
    public string ProcessName { get; set; } = string.Empty;

   /// <summary>目标分组名；空或 "默认" 表示切回默认分组。</summary>
    public string? Group { get; set; }
}
