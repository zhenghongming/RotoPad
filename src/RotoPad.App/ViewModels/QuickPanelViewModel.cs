using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.App.ViewModels;

/// <summary>面板网格中的一个格子：可为空（新建占位）或包含一个动作。</summary>
public class SlotModel : ObservableObject
{
   /// <summary>在网格中的行号（0-based）。</summary>
    public int Row { get; }

   /// <summary>在网格中的列号（0-based）。</summary>
    public int Col { get; }

   /// <summary>该格子包含的动作；null 表示空格（可新建动作）。</summary>
    private ActionBase? _action;
    public ActionBase? Action
    {
        get => _action;
        set { _action = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasAction)); OnPropertyChanged(nameof(DisplayName)); }
    }

   /// <summary>该格子是否有动作（用于模板切换显示内容）。</summary>
    public bool HasAction => _action is not null;

   /// <summary>显示名称：有动作时用动作名，空格时显示空。</summary>
    public string DisplayName => _action?.Name ?? string.Empty;

    public SlotModel(int row, int col, ActionBase? action = null)
    {
        Row = row;
        Col = col;
        _action = action;
    }
}

/// <summary>分组标签页（Tab）的展示模型。Name 为 null 表示"默认"分组。</summary>
public class GroupTab : ObservableObject
{
    public string Display { get; }
    public string? Name { get; }
    public bool IsDefault => string.IsNullOrEmpty(Name);

    private bool _isCurrent;
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public GroupTab(string display, string? name)
    {
        Display = name ?? display;
        Name = name;
    }
}

/// <summary>
/// 快捷面板视图模型（固定网格布局）。
/// 面板始终显示 Rows × Columns 的固定网格，当前分组的动作按顺序填入格子，
/// 剩余格子为空（可点击新建）。所有分组共享相同网格大小。
/// </summary>
public class QuickPanelViewModel : ObservableObject
{
   /// <summary>"默认"分组的展示名。</summary>
    public const string DefaultGroupName = "默认";

    private ActionPage _page;
    private int _rows;
    private int _columns;
    private string? _currentGroup;

   // 槽位位置（空洞）由 Action.Position 表达，无需单独的空洞集合。

    public int Rows
    {
        get => _rows;
        set => SetProperty(ref _rows, value);
    }

    public int Columns
    {
        get => _columns;
        set => SetProperty(ref _columns, value);
    }

   /// <summary>网格总容量（Rows × Columns）。</summary>
    public int Capacity => Rows * Columns;

    public string? CurrentGroup
    {
        get => _currentGroup;
        private set => SetProperty(ref _currentGroup, value);
    }

   /// <summary>分组标签列表：第一个永远是"默认"，其后为页面命名分组。</summary>
    public ObservableCollection<GroupTab> GroupTabs { get; }

   /// <summary>固定网格：Rows × Columns 个 SlotModel，按行优先排列。</summary>
    public ObservableCollection<SlotModel> Slots { get; }

   // ===== 面板搜索框（实时过滤） =====

   /// <summary>搜索关键字（实时过滤面板动作）。空表示不过滤。</summary>
    private string? _searchText;
    public string? SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value;
            OnPropertyChanged();
            RebuildFiltered();
            OnPropertyChanged(nameof(IsSearching));
            OnPropertyChanged(nameof(DisplaySlots));
            OnPropertyChanged(nameof(DisplayRows));
            OnPropertyChanged(nameof(DisplayColumns));
            OnPropertyChanged(nameof(HasNoMatch));
        }
    }

   /// <summary>是否正在按关键字过滤。</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(_searchText);

   /// <summary>搜索框是否展开（点击搜索图标才显示，不常驻顶栏以节省空间）。收起时自动清空关键字并恢复完整网格。</summary>
    private bool _isSearchOpen;
    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set
        {
            if (_isSearchOpen == value) return;
            _isSearchOpen = value;
            OnPropertyChanged();
            if (!_isSearchOpen)
            {
   // 收起搜索框：清空关键字，恢复完整网格显示
                _searchText = string.Empty;
                OnPropertyChanged(nameof(SearchText));
                RebuildFiltered();
                OnPropertyChanged(nameof(IsSearching));
                OnPropertyChanged(nameof(DisplaySlots));
                OnPropertyChanged(nameof(DisplayRows));
                OnPropertyChanged(nameof(DisplayColumns));
                OnPropertyChanged(nameof(HasNoMatch));
            }
        }
    }

   /// <summary>顶栏上下文提示文字（如「开发 · code」）；空表示不显示。多分组时自动隐藏（与 GroupTabs 避免重叠）。</summary>
    private string? _contextLabel;
    public string? ContextLabel
    {
        get => (GroupTabs.Count > 1) ? null : _contextLabel;
        set => SetProperty(ref _contextLabel, value);
    }

   /// <summary>过滤后的动作集合；仅搜索时非空。</summary>
    private readonly ObservableCollection<SlotModel> _filtered = new();

   /// <summary>面板实际显示的格子集合：搜索时用 <see cref="_filtered"/>，否则用完整 <see cref="Slots"/>。</summary>
    public ObservableCollection<SlotModel> DisplaySlots => IsSearching ? _filtered : Slots;

   /// <summary>搜索时网格列数（与常态一致），便于视觉连贯。</summary>
    public int DisplayColumns => _columns;

   /// <summary>搜索时网格行数：按过滤结果数量自适应；常态等于 <see cref="Rows"/>。</summary>
    public int DisplayRows => IsSearching
        ? Math.Max(1, (int)Math.Ceiling(_filtered.Count / (double)Math.Max(1, _columns)))
        : _rows;

   /// <summary>搜索无结果时显示提示。</summary>
    public bool HasNoMatch => IsSearching && _filtered.Count == 0;

    public QuickPanelViewModel(ActionPage page, AppConfig config, string? currentGroup = null)
    {
        _page = page;
        _rows = config.PanelRows;
        _columns = config.PanelColumns;
        _currentGroup = NormalizeGroup(currentGroup);

        GroupTabs = new ObservableCollection<GroupTab>();
        Slots = new ObservableCollection<SlotModel>();

        RebuildGroupTabs();
        RebuildSlots();
    }

    private static string? NormalizeGroup(string? group) => string.IsNullOrWhiteSpace(group) ? null : group;

    /// <summary>
    /// 就地刷新已有面板视图模型：保持当前分组 / 搜索关键字 / 展开状态不变，仅重读动作页与网格配置。
    /// <para>
    /// 旧实现每次刷新都 new 一个 VM 替换 DataContext，会丢掉搜索框内容且整块重绘；
    /// 钉住面板需要在分组管理、动作编辑、快捷键修改后实时同步，必须保留用户的浏览状态。
    /// </para>
    /// </summary>
    public void Reload(ActionPage page, AppConfig config, string? currentGroup)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));

        int rows = Math.Max(1, config.PanelRows);
        int columns = Math.Max(1, config.PanelColumns);
        bool sizeChanged = rows != _rows || columns != _columns;
        _rows = rows;
        _columns = columns;

        var normalized = GroupSelection.Normalize(NormalizeGroup(currentGroup), _page.Groups, _page.IsGroupHidden);
        CurrentGroup = normalized;

        if (sizeChanged)
        {
            OnPropertyChanged(nameof(Rows));
            OnPropertyChanged(nameof(Columns));
            OnPropertyChanged(nameof(Capacity));
        }

        RebuildGroupTabs();
        RebuildSlots();

        OnPropertyChanged(nameof(DisplaySlots));
        OnPropertyChanged(nameof(DisplayColumns));
        OnPropertyChanged(nameof(DisplayRows));
        OnPropertyChanged(nameof(HasNoMatch));
    }

    private void RebuildGroupTabs()
    {
   // 当前分组若已被删除/改名，或已被设为隐藏（管理窗口改了显影），
   // 一律回退默认分组 —— 否则会一直按一个不存在的分组过滤，面板整页空白。
        var normalized = GroupSelection.Normalize(_currentGroup, _page.Groups, _page.IsGroupHidden);
        if (!string.Equals(normalized, _currentGroup, StringComparison.Ordinal))
        {
            CurrentGroup = normalized;
        }

        GroupTabs.Clear();
        GroupTabs.Add(new GroupTab(DefaultGroupName, null) { IsCurrent = _currentGroup is null });
   // 隐藏的动作页不出现在面板中（标签、滚轮切换、右键「移动到分组」均由本集合驱动）
        foreach (var g in _page.Groups.Where(g => !string.IsNullOrWhiteSpace(g) && !_page.IsGroupHidden(g)))
        {
            GroupTabs.Add(new GroupTab(g!, g) { IsCurrent = g == _currentGroup });
        }

   // ContextLabel 的 getter 依赖 GroupTabs.Count（多于一个分组时返回 null），
   // 但 backing field 可能没变，必须显式通知重新读取。
        OnPropertyChanged(nameof(ContextLabel));
    }

   /// <summary>重建固定网格：按动作槽位序号（Position）放置，空缺槽位留空（删除后形成空洞，其余动作不前移）。</summary>
    public void RebuildSlots()
    {
        Slots.Clear();
        var groupActions = _page.Actions
            .Where(a => NormalizeGroup(a.Group) == _currentGroup)
            .ToList();

   // 规范化位置：给缺失/冲突位置的动作分配空闲槽位（保留已有位置与空洞）
        AssignMissingPositions(groupActions);

        var byPos = new Dictionary<int, ActionBase>();
        foreach (var a in groupActions)
            if (a.Position.HasValue) byPos[a.Position.Value] = a;

        int total = Capacity;
        for (int i = 0; i < total; i++)
        {
            int row = i / Columns;
            int col = i % Columns;
            if (byPos.TryGetValue(i, out var action))
                Slots.Add(new SlotModel(row, col, action));
            else
                Slots.Add(new SlotModel(row, col, null));
        }

   // 网格重建后，若正在搜索需同步刷新过滤结果
        RebuildFiltered();
    }

   /// <summary>按 <see cref="SearchText"/> 重建过滤集合；必须在 <see cref="Slots"/> 就绪后调用。</summary>
    private void RebuildFiltered()
    {
        _filtered.Clear();
        if (!IsSearching) return;
        var q = _searchText!.Trim().ToLowerInvariant();
        if (q.Length == 0) return;
        foreach (var s in Slots)
        {
            if (SlotMatches(s, q)) _filtered.Add(s);
        }
    }

   /// <summary>判断格子是否匹配搜索关键字（动作名 / 分组 / 快捷键，忽略大小写）。</summary>
    private static bool SlotMatches(SlotModel s, string lower)
    {
        if (!s.HasAction || s.Action is null) return false;
        return PanelSearch.Matches(s.Action, lower);
    }

   /// <summary>
   /// 给缺少、冲突**或越界**（Position ≥ 网格容量）的动作分配最小空闲槽位；
   /// 已有且不冲突的位置予以保留（空洞因此持续存在）。
   /// 越界必须一起修 —— 面板只渲染 0..Capacity-1，越界的动作在面板里会**彻底消失**，
   /// 而分组管理窗口又会把它塞进第一个空位，于是表现为“删了别的动作它反而往前跳、面板里还看不到”。
   /// </summary>
    private void AssignMissingPositions(List<ActionBase> groupActions)
    {
        var unresolved = SlotPositionNormalizer.Normalize(groupActions, Capacity);
        if (unresolved.Count > 0)
        {
            Logger.Warn($"[面板] 分组内 {unresolved.Count} 个动作放不进 {Rows}×{Columns} 网格（容量 {Capacity}），" +
                        $"面板上不可见：{string.Join("、", unresolved.Select(a => a.Name))}；" +
                        "请在「分组与动作管理」里把它们分到别的分组或减少动作数");
        }
    }

   /// <summary>切换当前分组并重建网格。隐藏的动作页不参与切换（会被忽略）。</summary>
    public void SetCurrentGroup(string? group)
    {
        var g = NormalizeGroup(group);
        if (_page.IsGroupHidden(g)) return; // 隐藏页不出现在面板中，拒绝切入
        if (g == _currentGroup) return;
        CurrentGroup = g;
        foreach (var tab in GroupTabs)
            tab.IsCurrent = tab.Name == g;
        RebuildSlots();
    }

   /// <summary>把指定动作移动到目标分组（null = 默认分组），并刷新两个分组的网格。</summary>
    public void MoveActionToGroup(string actionId, string? group)
    {
        var g = NormalizeGroup(group);
        var action = _page.Actions.FirstOrDefault(a => a.Id == actionId);
        if (action is null) return;
        if (NormalizeGroup(action.Group) != g)
            action.Position = null; // 跨组后在新组重新安排槽位
        action.Group = g;
   // 无论从哪组移到哪组，都需刷新当前显示的组
        RebuildSlots();
    }

   /// <summary>新建一个命名分组。</summary>
    public void AddGroup(string name)
    {
        var g = NormalizeGroup(name);
        if (string.IsNullOrEmpty(g)) return;
        if (_page.Groups.Any(x => x == g)) return;
        _page.Groups.Add(g!);
        RebuildGroupTabs();
    }

   /// <summary>重命名分组。</summary>
    public void RenameGroup(string oldName, string newName)
    {
        var oldG = NormalizeGroup(oldName);
        var newG = NormalizeGroup(newName);
        if (string.IsNullOrEmpty(newG) || newG == oldG) return;
        if (_page.Groups.Any(x => x == newG)) return;

        if (!string.IsNullOrEmpty(oldG))
        {
            int idx = _page.Groups.FindIndex(x => x == oldG);
            if (idx >= 0) _page.Groups[idx] = newG!;
            foreach (var a in _page.Actions)
                if (NormalizeGroup(a.Group) == oldG) a.Group = newG;
        }

        if (_currentGroup == oldG) _currentGroup = newG;
        RebuildGroupTabs();
        RebuildSlots();
    }

   /// <summary>删除分组：其下动作移回默认，并刷新。</summary>
    public void DeleteGroup(string name)
    {
        var g = NormalizeGroup(name);
        if (string.IsNullOrEmpty(g)) return;
        _page.Groups.RemoveAll(x => x == g);
        foreach (var a in _page.Actions)
            if (NormalizeGroup(a.Group) == g) a.Group = null;
        if (_currentGroup == g) _currentGroup = null;
        RebuildGroupTabs();
        RebuildSlots();
    }

   /// <summary>返回全部分组名（含 null=默认），供子菜单使用。</summary>
    public List<string?> AllGroupNames() => GroupTabs.Select(t => t.Name).ToList();

   /// <summary>
   /// 检查当前分组是否已满（动作数 >= 容量）。
   /// 用于在新建动作前判断是否需要溢出到新分组。
   /// </summary>
    public bool IsCurrentGroupFull()
    {
        return _page.Actions.Count(a => NormalizeGroup(a.Group) == _currentGroup) >= Capacity;
    }

   /// <summary>
   /// 当网格缩小时，把**放不进网格**的动作溢出到新分组（自动创建或指定）。
   /// 判定口径从「列表里第 Capacity 个之后的」改为「位置越界/重复后仍安排不下的」——
   /// 旧口径会把位置合法但排在后面的动作错误溢出，同时把真正越界的动作留在原组（面板上消失）。
   /// </summary>
    public (List<ActionBase> Overflowed, string? TargetGroup) OverflowExcessActions(string? targetGroup = null)
    {
        var actionsInGroup = _page.Actions
            .Where(a => NormalizeGroup(a.Group) == _currentGroup)
            .ToList();

        var overflowed = SlotPositionNormalizer.Normalize(actionsInGroup, Capacity);
        if (overflowed.Count == 0)
            return (new List<ActionBase>(), null);

        var tgt = NormalizeGroup(targetGroup);

   // 若未指定目标分组，自动新建
        if (tgt is null)
        {
            tgt = $"{DefaultGroupName}{_page.Groups.Count + 1}";
            _page.Groups.Add(tgt);
            RebuildGroupTabs();
        }

        foreach (var a in overflowed)
        {
            a.Group = tgt;
            a.Position = null;   // 到新分组里重新落位
        }

        RebuildSlots();
        return (overflowed, tgt);
    }

   /// <summary>更新网格尺寸并重建（设置窗口调整行列后调用）。</summary>
    public void ResizeGrid(int rows, int columns)
    {
        if (rows == _rows && columns == _columns) return;
        _rows = Math.Max(1, rows);
        _columns = Math.Max(1, columns);
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Columns));
        OnPropertyChanged(nameof(Capacity));
        RebuildSlots();
    }

   /// <summary>获取当前分组的动作数（用于判断是否需要溢出处理）。</summary>
    public int CurrentGroupActionCount() =>
        _page.Actions.Count(a => NormalizeGroup(a.Group) == _currentGroup);
}
