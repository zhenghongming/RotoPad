namespace RotoPad.Core.Models;

/// <summary>热键用途分类，用于一览展示与冲突归属。</summary>
public enum HotkeyEntryKind
{
   /// <summary>面板呼出热键（配置 Hotkey）。</summary>
    Panel,
   /// <summary>轮盘菜单热键（配置 RadialMenuHotkey）。</summary>
    RadialMenu,
   /// <summary>上下文菜单热键（配置 ContextMenu.Hotkey）。</summary>
    ContextMenu,
   /// <summary>全局动作搜索启动器热键（配置 LauncherHotkey）。</summary>
    Launcher,
   /// <summary>「黑名单设置」热键（配置 BlacklistHotkey），按下打开 设置 → 黑名单 页。</summary>
    Blacklist,
   /// <summary>单个动作的快捷键（ActionBase.Hotkey）。</summary>
    Action,
   /// <summary>动作页的扩展模式入口热键（ActionPage.ExtendedHotkey）。</summary>
    ExtensionPage,
   /// <summary>扩展模式中的位置键（ActionBase.PositionKey）。</summary>
    PositionKey,
   /// <summary>「紧急停止」热键（配置 EmergencyStopHotkey），按下取消所有正在执行的动作。</summary>
    EmergencyStop,
   /// <summary>临时键（如扩展模式的 Esc），只在特定模式下临时注册，不参与静态冲突检测。</summary>
    Transient
}

/// <summary>
/// 一条待注册 / 已注册的全局热键描述，用于统一一览与冲突检测。
/// 纯数据、零依赖，可跨进程边界（配置诊断）使用。
/// </summary>
public sealed class HotkeyEntry
{
   /// <summary>用途分类。</summary>
    public HotkeyEntryKind Kind { get; init; }

   /// <summary>组合键字符串（如 "Ctrl+Alt+Q"、"D1"）。</summary>
    public string Combo { get; init; } = string.Empty;

   /// <summary>可读用途描述，如"动作：打开记事本"、"面板呼出"。</summary>
    public string Label { get; init; } = string.Empty;

   /// <summary>归属标识：动作 Id 或动作页 Id；全局热键为 null。</summary>
    public string? OwnerId { get; init; }

   /// <summary>是否为临时键（参与静态配置冲突检测时应忽略）。</summary>
    public bool IsTransient { get; init; } = false;
}
