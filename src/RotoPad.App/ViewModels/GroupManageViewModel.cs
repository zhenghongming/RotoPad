using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.App.ViewModels;

/// <summary>
/// 分组与动作管理的视图模型。
/// 管理所有分组的网格数据，每个分组是一个 GroupPageModel（含 Slots 集合）。
/// </summary>
public class GroupManageViewModel : ObservableObject
{
    private readonly ActionPage _page;
    private readonly int _rows;
    private readonly int _columns;

   /// <summary>所有分组页面（横向标签页）。</summary>
    public ObservableCollection<GroupPageModel> GroupPages { get; }

   /// <summary>当前选中的分组索引。</summary>
    private int _selectedIndex;
    public int SelectedIndex
    {
        get => _selectedIndex;
        set { SetProperty(ref _selectedIndex, value); }
    }

   /// <summary>单个分组的容量上限（行×列）。</summary>
    public int Capacity => _rows * _columns;

   /// <summary>统计某分组（null=默认分组）当前动作数量。</summary>
    public int GetGroupActionCount(string? groupInternalName)
    {
        if (string.IsNullOrWhiteSpace(groupInternalName))
            return _page.Actions.Count(a => string.IsNullOrWhiteSpace(a.Group));
        return _page.Actions.Count(a =>
            string.Equals(a.Group, groupInternalName, StringComparison.OrdinalIgnoreCase));
    }

   /// <summary>某分组（null=默认分组）是否已填满（动作数 ≥ 容量）。</summary>
    public bool IsGroupFull(string? groupInternalName) => GetGroupActionCount(groupInternalName) >= Capacity;

   /// <summary>查找第一个仍有空位的分组（按 GroupPages 顺序）。全部满则返回 null。</summary>
    public GroupPageModel? FindGroupWithFreeSlot()
        => GroupPages.FirstOrDefault(g => !IsGroupFull(g.GroupNameInternal));

   /// <summary>某动作在原分组放不下、被分流到了别的分组（界面据此提示用户动作去了哪里）。</summary>
    public sealed record OverflowMove(ActionBase Action, string? FromGroup, string? ToGroup);

   /// <summary>重建时发现有动作在所在分组里放不下，已按面板溢出规则分流到其它分组 / 新建分组。</summary>
    public event Action<IReadOnlyList<OverflowMove>>? OverflowRelocated;

    /// <summary>
    /// 动作页数据（动作/分组/显影状态）发生任何变更后触发。
    /// 供仍打开的钉住动作面板实时同步，避免管理窗口改了动作页而面板还显示旧内容。
    /// </summary>
    public event EventHandler? PageChanged;

    public GroupManageViewModel(ActionPage page, AppConfig config)
    {
        _page = page;
        _rows = config.PanelRows;
        _columns = config.PanelColumns;
        GroupPages = new ObservableCollection<GroupPageModel>();
        Rebuild();
    }

   /// <summary>重建全部分组页面；放不进所在分组的动作先按溢出规则分流，再按分流后的归属重建。</summary>
    public void Rebuild()
    {
        var pages = BuildPages();
        if (Capacity > 0)
        {
            var relocated = RelocateOverflow(pages);
            if (relocated.Count > 0)
            {
                pages = BuildPages();
                OverflowRelocated?.Invoke(relocated);
            }
        }

        GroupPages.Clear();
        foreach (var page in pages)
        {
            GroupPages.Add(page);
        }

        RaisePageChanged();
    }

    private void RaisePageChanged() => PageChanged?.Invoke(this, EventArgs.Empty);

    private List<GroupPageModel> BuildPages()
    {
        var pages = new List<GroupPageModel>
        {
   // 默认分组（恒显示，不可隐藏）
            new GroupPageModel("默认", null, _rows, _columns,
                _page.Actions.Where(a => string.IsNullOrWhiteSpace(a.Group)).ToList(), true)
        };

   // 命名分组
        foreach (var g in _page.Groups.Where(g => !string.IsNullOrWhiteSpace(g)))
        {
            var actions = _page.Actions.Where(a => a.Group == g).ToList();
            pages.Add(new GroupPageModel(g!, g, _rows, _columns, actions, !_page.IsGroupHidden(g)));
        }

        return pages;
    }

   /// <summary>
   /// 兜底分流：重建后有动作放不进它所在分组的网格——把动作移进已满的分组、往半满的页里连续拖入多个文件、
   /// 行列数被调小等都会这样。这些动作的 Position 已被 <see cref="SlotPositionNormalizer"/> 置空，
   /// 没有任何格子能显示它们：面板只渲染 0..容量-1，管理窗的网格也摆不下，用户面前就是「动作消失了」。
   /// 这里按面板的溢出规则（Core 的 <see cref="RecycleRestore.RelocateOverflow"/>）给它们另找分组与空位，
   /// 集中在这一处处理，各个入口（菜单移动 / 拖拽 / 拖入文件 / 示例库）不必各自记得补。
   /// </summary>
    private List<OverflowMove> RelocateOverflow(List<GroupPageModel> pages)
    {
        var moved = new List<OverflowMove>();
        foreach (var page in pages)
        {
            foreach (var victim in page.Overflow)
            {
                string? from = victim.Group;
                string? to = RecycleRestore.RelocateOverflow(_page, victim, Capacity);
                moved.Add(new OverflowMove(victim, from, to));
            }
        }

        return moved;
    }

   /// <summary>
   /// 设置某个动作页的显影状态：false=隐藏（不在中键动作面板中显示，但保留在本窗口可编辑）。
   /// 默认分组（internalName 为空）不可隐藏，直接忽略。
   /// </summary>
    public void SetGroupShown(string? groupInternalName, bool shown)
    {
        if (string.IsNullOrWhiteSpace(groupInternalName)) return;
        _page.SetGroupHidden(groupInternalName, !shown);

        var model = GroupPages.FirstOrDefault(p =>
            string.Equals(p.GroupNameInternal, groupInternalName, StringComparison.OrdinalIgnoreCase));
        if (model is not null) model.IsShown = shown;
   // 显影变化会改变面板分组标签/可见页集合，必须通知仍打开的钉住面板同步
        RaisePageChanged();
    }

   /// <summary>新建分组。</summary>
    public bool AddGroup(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (_page.Groups.Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)))
            return false;
        _page.Groups.Add(name);
        _page.SetGroupHidden(name, false); // 同名页曾隐藏过时，新建视为恢复显示
        var page = new GroupPageModel(name, name, _rows, _columns, new(), true);
        GroupPages.Add(page);
        RaisePageChanged();
        return true;
    }

   /// <summary>重命名分组。</summary>
    public bool RenameGroup(int index, string newName)
    {
        if (index <= 0) return false; // 不能重命名默认分组
        if (string.IsNullOrWhiteSpace(newName)) return false;
        var oldName = GroupPages[index].GroupName;
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return true;
        if (_page.Groups.Any(g => string.Equals(g, newName, StringComparison.OrdinalIgnoreCase)))
            return false;

   // 重命名前记录显影状态，随新名一并迁移
        bool hidden = _page.IsGroupHidden(oldName);

   // 更新数据
        int gIdx = _page.Groups.FindIndex(g => g == oldName);
        if (gIdx >= 0) _page.Groups[gIdx] = newName;
        foreach (var a in _page.Actions) if (a.Group == oldName) a.Group = newName;

        if (hidden)
        {
            _page.SetGroupHidden(oldName, false);
            _page.SetGroupHidden(newName, true);
        }

   // 更新 UI
        GroupPages[index] = new GroupPageModel(newName, newName, _rows, _columns,
            _page.Actions.Where(a => a.Group == newName).ToList(), !hidden);
        RaisePageChanged();
        return true;
    }

   /// <summary>
   /// 删除分组：该分组下的所有动作一并删除（不再回流默认分组），返回被删动作供调用方移入回收站。
   /// 这样删除动作页不会触发「回流→默认满→新建页」的连锁，避免「删不掉」的错觉。
   /// </summary>
    public List<ActionBase> DeleteGroup(int index)
    {
        if (index <= 0) return new(); // 不能删除默认分组
        var page = GroupPages[index];
        string? groupName = page.GroupNameInternal;

   // 收集该分组下所有动作（删除前记录，供调用方移入回收站）
        var removed = _page.Actions
            .Where(a => string.Equals(a.Group, groupName, StringComparison.OrdinalIgnoreCase))
            .ToList();

   // 从动作集合移除（不再回流默认分组）
        foreach (var a in removed) _page.Actions.Remove(a);

   // 从分组列表移除
        _page.Groups.RemoveAll(g => g == groupName);
        _page.SetGroupHidden(groupName, false); // 一并清掉隐藏记录，避免重名重建时残留
        GroupPages.RemoveAt(index);

   // 全量重建（被删分组已移除，动作也已离开集合）
        Rebuild();
        return removed;
    }

   /// <summary>在指定分组的指定位置添加动作。</summary>
    public void AddActionToGroup(int groupIndex, ActionBase action)
    {
        if (groupIndex < 0 || groupIndex >= GroupPages.Count) return;
        var targetGroup = GroupPages[groupIndex];
        action.Group = targetGroup.GroupNameInternal;
        targetGroup.Slots.Add(new SlotModel(0, 0, action)); // 会在 Rebuild 中重新排列
        Rebuild(); // 完整重建以重新排列格子
    }

   /// <summary>从源分组移除动作并添加到目标分组。目标分组放不下时由 <see cref="Rebuild"/> 统一分流。</summary>
    public void MoveActionBetweenGroups(int sourceGroupIndex, string actionId, int targetGroupIndex)
    {
        var action = _page.Actions.FirstOrDefault(a => a.Id == actionId);
        if (action is null) return;

        var targetGroup = GroupPages[targetGroupIndex];
        action.Group = targetGroup.GroupNameInternal;
        Rebuild();
    }

   /// <summary>删除指定动作。</summary>
    public void DeleteAction(string actionId)
    {
        var action = _page.Actions.FirstOrDefault(a => a.Id == actionId);
        if (action is not null) _page.Actions.Remove(action);
        Rebuild();
    }

   /// <summary>获取指定分组的动作列表（用于保存顺序）。</summary>
    public List<ActionBase> GetActionsInGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= GroupPages.Count) return new();
        return GroupPages[groupIndex].Slots
            .Where(s => s.HasAction)
            .Select(s => s.Action!)
            .ToList();
    }
}

/// <summary>分组页面模型：代表一个分组的完整网格。</summary>
public class GroupPageModel : ObservableObject
{
   /// <summary>显示名称。</summary>
    public string DisplayName { get; }

   /// <summary>内部名称（null=默认分组）。</summary>
    public string? GroupNameInternal { get; }

   /// <summary>该分组的网格行数。</summary>
    public int Rows { get; }

   /// <summary>该分组的网格列数。</summary>
    public int Columns { get; }

   /// <summary>该分组的所有格子。</summary>
    public ObservableCollection<SlotModel> Slots { get; }

   /// <summary>该分组里放不进网格的动作（超出容量；Position 已被置空），等视图模型分流到别的分组。</summary>
    public IReadOnlyList<ActionBase> Overflow { get; }

   /// <summary>
   /// 显影状态：true=在中键动作面板中显示（默认），false=隐藏（仅本管理窗口可见）。
   /// 默认分组恒为 true。
   /// </summary>
    private bool _isShown;
    public bool IsShown
    {
        get => _isShown;
        set => SetProperty(ref _isShown, value);
    }

    public string GroupName => DisplayName;

    public GroupPageModel(string displayName, string? internalName, int rows, int columns, List<ActionBase> actions, bool isShown = true)
    {
        DisplayName = displayName;
        GroupNameInternal = internalName;
        Rows = rows;
        Columns = columns;
        _isShown = isShown;
        Slots = new ObservableCollection<SlotModel>();

   // 按 Position 排列，将动作放入对应槽位（Position 驱动，删除留空、新建落点）
        int capacity = rows * columns;

   // 先把「越界/重复/缺失」的位置修进网格范围，再摆放。
   // 否则本视图只能把越界动作塞进「第一个空位」，于是看起来像「删了别的动作它却往前跳」，
   // 而中键面板那边（只渲染 0..capacity-1）干脆看不到它 —— 两个视图口径必须一致。
   // 修完还放不下的（分组已满）记入 Overflow：此前这里直接丢弃返回值，动作既不显示也不分流。
        Overflow = SlotPositionNormalizer.Normalize(actions, capacity);

        var sorted = actions.OrderBy(a => a.Position ?? int.MaxValue).ToList();

   // 先创建全空网格
        for (int i = 0; i < capacity; i++)
        {
            int r = i / columns;
            int c = i % columns;
            Slots.Add(new SlotModel(r, c, null));
        }

   // 按 Position 放置动作（超出容量的追加到末尾空位）
        foreach (var action in sorted)
        {
            int pos = action.Position ?? 0;
            if (pos >= 0 && pos < capacity && Slots[pos].Action is null)
            {
   // 有明确 Position 且该位置为空 → 放入
                var slot = Slots[pos];
                Slots[pos] = new SlotModel(slot.Row, slot.Col, action);
            }
            else
            {
   // 无 Position 或位置已被占/越界 → 找第一个空位
                var empty = Slots.FirstOrDefault(s => s.Action is null);
                if (empty is not null)
                {
                    int idx = Slots.IndexOf(empty);
                    Slots[idx] = new SlotModel(empty.Row, empty.Col, action);
                }
            }
        }
    }
}
