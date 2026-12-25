using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.Core.ViewModels;

/// <summary>
/// 全局动作搜索启动器视图模型（增强）。
/// 持全部动作，按 Query 实时过滤；暴露 Results / SelectedIndex 供窗口绑定。
/// 执行通过构造传入的 Action&lt;ActionBase&gt; 委托回调，VM 不直接依赖动作执行服务。
/// 最近使用（MRU）置顶加权、按分组/类型过滤标签、结果保持扁平（键盘导航用）。
/// 本类置于 Core（被 App 引用的程序集），以满足 WPF 标记编译对“XAML/code-behind 引用的新类型”的可见性要求。
/// </summary>
public class ActionLauncherViewModel : ObservableObject
{
    private readonly List<ActionBase> _all;
    private readonly Action<ActionBase> _onExecute;
    private readonly IReadOnlyList<string>? _recentIds;
    private string _query = string.Empty;
    private int _selectedIndex = -1;
    private FilterChip? _activeFilter;

   /// <summary>过滤后的结果列表（绑定到结果 ListBox，保持扁平以支持 ↑↓ 导航）。</summary>
    public ObservableCollection<ActionBase> Results { get; } = new();

   /// <summary>过滤标签集合（全部 / 类型 / 分组），绑定到窗口顶部标签栏。</summary>
    public ObservableCollection<FilterChip> FilterChips { get; } = new();

   /// <summary>当前搜索关键字；变更即触发实时过滤。</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value))
            {
                Refresh();
            }
        }
    }

   /// <summary>当前高亮项索引（与结果 ListBox 双向绑定）。</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (SetProperty(ref _selectedIndex, value))
            {
   // 索引变化（键盘↑↓或鼠标点击）需同步通知预览面板绑定。
                OnPropertyChanged(nameof(SelectedAction));
                OnPropertyChanged(nameof(SelectedPreview));
            }
        }
    }

   /// <summary>当前高亮动作（SelectedIndex 映射到 Results）；无选中为 null。</summary>
    public ActionBase? SelectedAction =>
        (SelectedIndex >= 0 && SelectedIndex < Results.Count) ? Results[SelectedIndex] : null;

   /// <summary>当前高亮动作的“多列预览”信息；无选中为 null。</summary>
    public ActionPreviewInfo? SelectedPreview =>
        SelectedAction is null ? null : ActionLauncherPreview.Build(SelectedAction);

   /// <summary>是否有结果（供空状态提示用）。</summary>
    public bool HasResults => Results.Count > 0;

   /// <summary>当前激活的非“全部”过滤标签；为 null 表示未过滤（显示全部）。</summary>
    public FilterChip? ActiveFilter
    {
        get => _activeFilter;
        private set
        {
            if (SetProperty(ref _activeFilter, value))
            {
                OnPropertyChanged(nameof(IsFiltered));
            }
        }
    }

   /// <summary>是否处于过滤状态（存在激活的非全部标签）。</summary>
    public bool IsFiltered => _activeFilter is not null;

    public ActionLauncherViewModel(
        IEnumerable<ActionBase> actions,
        Action<ActionBase> onExecute,
        IReadOnlyList<string>? recentIds = null)
    {
        _all = actions?.ToList() ?? new List<ActionBase>();
        _onExecute = onExecute ?? throw new System.ArgumentNullException(nameof(onExecute));
        _recentIds = recentIds;
        BuildFilterChips();
        Refresh();
    }

    private void BuildFilterChips()
    {
        FilterChips.Clear();

        var all = new FilterChip(FilterChipKind.All, "全部") { IsActive = true };
        FilterChips.Add(all);

   // 类型标签：按当前动作中出现的 Kind 生成（Simple/Combo/Text）。
        var typeLabels = new Dictionary<ActionKind, string>
        {
            [ActionKind.Simple] = "简单",
            [ActionKind.Combo] = "组合",
            [ActionKind.Text] = "文本",
        };
        foreach (var kind in _all.Select(a => a.Kind).Distinct().OrderBy(k => k.ToString()))
        {
            if (typeLabels.TryGetValue(kind, out var label))
            {
                FilterChips.Add(new FilterChip(FilterChipKind.Type, label, kind.ToString()));
            }
        }

   // 分组标签：按当前动作中出现的非空分组生成。
        foreach (var g in _all.Select(a => a.Group).Where(g => !string.IsNullOrEmpty(g)).Distinct().OrderBy(g => g, StringComparer.OrdinalIgnoreCase))
        {
            FilterChips.Add(new FilterChip(FilterChipKind.Group, g!, g!));
        }
    }

   /// <summary>切换某个过滤标签：再次点击已激活标签或点击“全部”则清除过滤，回到全部。</summary>
    public void ToggleFilter(FilterChip chip)
    {
        if (chip is null)
        {
            return;
        }

        if (chip.Kind == FilterChipKind.All || chip.IsActive)
        {
   // 清除过滤：全部激活，其余关闭。
            foreach (var c in FilterChips)
            {
                c.IsActive = c.Kind == FilterChipKind.All;
            }

            ActiveFilter = null;
        }
        else
        {
            foreach (var c in FilterChips)
            {
                c.IsActive = c == chip;
            }

            ActiveFilter = chip;
        }

        Refresh();
    }

    private void Refresh()
    {
   // 先按激活的过滤标签裁剪候选集。
        var candidates = _all;
        if (_activeFilter is not null)
        {
            candidates = _all.Where(_activeFilter.Matches).ToList();
        }

        Results.Clear();
        foreach (var a in ActionSearch.Search(candidates, _query, _recentIds))
        {
            Results.Add(a);
        }

        SelectedIndex = Results.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(HasResults));
    }

   /// <summary>在结果列表中上下移动高亮（delta=±1），夹在有效范围内。</summary>
    public void MoveSelection(int delta)
    {
        if (Results.Count == 0)
        {
            return;
        }

        int idx = SelectedIndex + delta;
        if (idx < 0)
        {
            idx = 0;
        }

        if (idx >= Results.Count)
        {
            idx = Results.Count - 1;
        }

        SelectedIndex = idx;
    }

   /// <summary>执行当前高亮项（通过构造时传入的回调）。</summary>
    public void ExecuteSelected()
    {
        if (SelectedIndex >= 0 && SelectedIndex < Results.Count)
        {
            _onExecute(Results[SelectedIndex]);
        }
    }
}
