using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.App.ViewModels;

/// <summary>
/// 热键一览中的一行：描述一条全局热键及其冲突状态，提供「修改」入口。
/// 仅用于设置窗口展示与重映射，不持久化。
/// </summary>
public sealed class HotkeyRow : ObservableObject
{
   /// <summary>用途分类。</summary>
    public HotkeyEntryKind Kind { get; }

   /// <summary>组合键（原始字符串，如 "Ctrl+Alt+Q"；可空表示未绑定）。</summary>
    public string? Combo { get; }

   /// <summary>可读用途（如 "动作：打开记事本"）。</summary>
    public string Label { get; }

   /// <summary>归属标识：动作 Id / 动作页 Id；全局热键为 null。</summary>
    public string? OwnerId { get; }

   /// <summary>是否可重映射（Panel/RadialMenu/ContextMenu/Launcher/ExtensionPage/Action 可改；位置键暂不在本页改）。</summary>
    public bool CanEdit { get; }

   /// <summary>是否处于冲突状态（与同进程其它热键重复）。</summary>
    public bool IsConflict => !string.IsNullOrWhiteSpace(ConflictWith);

   /// <summary>与之冲突的用途标签（若有）；空表示无冲突。</summary>
    public string? ConflictWith { get; }

    public HotkeyRow(HotkeyEntryKind kind, string? combo, string label, string? ownerId, bool canEdit, string? conflictWith)
    {
        Kind = kind;
        Combo = combo;
        Label = label;
        OwnerId = ownerId;
        CanEdit = canEdit;
        ConflictWith = conflictWith;
    }

   /// <summary>组合键的可读显示（借 HotkeyParser.FormatForDisplay；空显示"未绑定"）。</summary>
    public string DisplayCombo => string.IsNullOrWhiteSpace(Combo)
        ? "未绑定"
        : HotkeyParser.FormatForDisplay(Combo);
}
