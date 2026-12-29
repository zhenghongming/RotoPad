namespace RotoPad.Core.Models;

/// <summary>
/// 轮盘子动作的“双栏”选择状态：一栏是全部可选动作（按原始顺序），另一栏是已选子动作（按展开顺序）。
/// <para>
/// 动作页里动作很多时，旧版逐个弹单选框选择既慢又容易重复；这里把「可选 / 已选」分开维护：
/// 已选项从可选栏移除，因此天然不会重复；移动、移除只改已选顺序；最多保留
/// <see cref="RadialMenuConfig.MaxSubActions"/> 项。纯逻辑类，不依赖 WPF，便于离线测试。
/// </para>
/// </summary>
public sealed class RadialSubActionSelection
{
    private readonly List<string> _allIds = new();
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly List<string> _selected = new();

    /// <summary>全部候选动作 Id（去重后按传入顺序）。</summary>
    public IReadOnlyList<string> AllIds => _allIds;

    /// <summary>当前已选子动作 Id（按展开顺序，最多 7 项）。</summary>
    public IReadOnlyList<string> SelectedIds => _selected;

    /// <summary>尚未被选中的候选动作 Id（按原始顺序，供左栏显示）。</summary>
    public IReadOnlyList<string> UnselectedIds
    {
        get
        {
            var selectedSet = new HashSet<string>(_selected, StringComparer.Ordinal);
            return _allIds.Where(id => !selectedSet.Contains(id)).ToList();
        }
    }

    /// <summary>已选数量（0..7）。</summary>
    public int SelectedCount => _selected.Count;

    /// <summary>是否还能继续添加子动作。</summary>
    public bool CanAddMore => _selected.Count < RadialMenuConfig.MaxSubActions && UnselectedCount > 0;

    /// <summary>未选中候选数量。</summary>
    public int UnselectedCount => _allIds.Count - _selected.Count;

    public RadialSubActionSelection(IEnumerable<string>? allIds, IEnumerable<string?>? initialSelectedIds = null)
    {
        if (allIds is not null)
        {
            foreach (var raw in allIds)
            {
                var id = raw?.Trim();
                if (string.IsNullOrEmpty(id) || !_known.Add(id!)) continue;
                _allIds.Add(id!);
            }
        }

        if (initialSelectedIds is not null)
        {
            foreach (var raw in initialSelectedIds)
            {
                if (_selected.Count >= RadialMenuConfig.MaxSubActions) break;
                var id = raw?.Trim();
                if (string.IsNullOrEmpty(id) || !_known.Contains(id!)) continue;
                if (_selected.Contains(id!, StringComparer.Ordinal)) continue;
                _selected.Add(id!);
            }
        }
    }

    /// <summary>添加一个动作到已选末尾；未知、重复或已满时返回 false。</summary>
    public bool TryAdd(string? id)
    {
        var trimmed = id?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (!_known.Contains(trimmed!)) return false;
        if (_selected.Count >= RadialMenuConfig.MaxSubActions) return false;
        if (_selected.Contains(trimmed!, StringComparer.Ordinal)) return false;
        _selected.Add(trimmed!);
        return true;
    }

    /// <summary>
    /// 按给定顺序批量添加，达到上限即停止。返回实际添加的数量
    /// （传入数量超出剩余名额时调用方据此提示）。
    /// </summary>
    public int TryAddMany(IEnumerable<string?>? ids)
    {
        if (ids is null) return 0;
        int added = 0;
        foreach (var id in ids)
        {
            if (TryAdd(id)) added++;
        }
        return added;
    }

    /// <summary>从已选列表中移除；不存在返回 false。</summary>
    public bool Remove(string? id)
    {
        var trimmed = id?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        return _selected.Remove(trimmed!);
    }

    /// <summary>把指定已选项上移一位；已在首位或不存在返回 false。</summary>
    public bool MoveUp(string? id)
    {
        int index = IndexOfSelected(id);
        if (index <= 0) return false;
        (_selected[index - 1], _selected[index]) = (_selected[index], _selected[index - 1]);
        return true;
    }

    /// <summary>把指定已选项下移一位；已在末尾或不存在返回 false。</summary>
    public bool MoveDown(string? id)
    {
        int index = IndexOfSelected(id);
        if (index < 0 || index >= _selected.Count - 1) return false;
        (_selected[index + 1], _selected[index]) = (_selected[index], _selected[index + 1]);
        return true;
    }

    /// <summary>把指定已选项移动到目标下标（0-based，自动夹紧到有效范围）；无需移动或不存在返回 false。</summary>
    public bool MoveTo(string? id, int newIndex)
    {
        int oldIndex = IndexOfSelected(id);
        if (oldIndex < 0 || _selected.Count == 0) return false;
        int target = Math.Clamp(newIndex, 0, _selected.Count - 1);
        if (target == oldIndex) return false;
        string item = _selected[oldIndex];
        _selected.RemoveAt(oldIndex);
        _selected.Insert(target, item);
        return true;
    }

    /// <summary>清空已选（全部动作回到可选栏）。</summary>
    public void Clear() => _selected.Clear();

    /// <summary>返回指定动作在已选列表中的下标；不存在返回 -1。</summary>
    public int IndexOfSelected(string? id)
    {
        var trimmed = id?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return -1;
        return _selected.FindIndex(x => string.Equals(x, trimmed, StringComparison.Ordinal));
    }
}
