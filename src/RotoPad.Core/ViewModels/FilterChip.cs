using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.Core.ViewModels;

/// <summary>过滤标签类型：全部 / 按分组 / 按动作类型。</summary>
public enum FilterChipKind
{
    All,
    Group,
    Type,
}

/// <summary>
/// 搜索启动器过滤标签。绑定到窗口顶部的标签栏，点击切换激活。
/// 纯数据 + 通知，无 WPF 依赖；置于 Core 规避 WPF 标记编译 CS0246。
/// </summary>
public class FilterChip : ObservableObject
{
    private bool _isActive;

   /// <summary>标签类型：全部 / 分组 / 类型。</summary>
    public FilterChipKind Kind { get; }

   /// <summary>展示文本（如 “全部”、“常用”、“启动程序”、“工作”）。</summary>
    public string Label { get; }

   /// <summary>过滤值：分组名或动作类型名；Kind=All 时为空。</summary>
    public string Value { get; }

   /// <summary>可选计数（用于界面显示该分组下动作数），0 表示不显示。</summary>
    public int Count { get; }

   /// <summary>是否处于激活（选中）状态。</summary>
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public FilterChip(FilterChipKind kind, string label, string value = "", int count = 0)
    {
        Kind = kind;
        Label = label;
        Value = value;
        Count = count;
    }

   /// <summary>该标签是否匹配给定动作（仅 Group/Type 需要判断；All 恒匹配）。</summary>
    public bool Matches(ActionBase action)
    {
        if (Kind == FilterChipKind.All)
        {
            return true;
        }

        if (Kind == FilterChipKind.Group)
        {
            return string.Equals((action.Group ?? string.Empty), Value, StringComparison.OrdinalIgnoreCase);
        }

   // Type：按动作 Kind 名匹配（Simple/Combo/Text）。
        return string.Equals(action.Kind.ToString(), Value, StringComparison.OrdinalIgnoreCase);
    }
}
