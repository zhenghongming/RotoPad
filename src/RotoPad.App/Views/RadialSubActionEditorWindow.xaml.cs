using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;

using ListBox = System.Windows.Controls.ListBox;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace RotoPad.App.Views;

/// <summary>左栏“可选动作”列表项。</summary>
public sealed class SubActionChoiceItem
{
    public ActionBase Action { get; }
    public string Name => Action.Name;
    public string GroupDisplay => string.IsNullOrWhiteSpace(Action.Group) ? "默认" : Action.Group!;

    public SubActionChoiceItem(ActionBase action) => Action = action;
}

/// <summary>右栏“已选子动作”列表项；Order 从 1 开始，对应展开顺序。</summary>
public sealed class SubActionSelectedItem : INotifyPropertyChanged
{
    private int _order;

    public ActionBase Action { get; }
    public int Order
    {
        get => _order;
        private set
        {
            if (_order == value) return;
            _order = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Order)));
        }
    }

    public string Name => Action.Name;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SubActionSelectedItem(ActionBase action, int order)
    {
        Action = action;
        _order = order;
    }

    public void SetOrder(int order) => Order = order;
}

/// <summary>
/// 轮盘动作项子动作配置：双栏列表（左=可选动作，右=已选子动作，最多 7 项，按顺序排布在父动作展开环上）。
/// 中间按钮支持添加 / 移除 / 上移 / 下移，也支持双击添加与移除；每次变更写入传入的
/// RadialMenuConfig.SubActions。分组管理窗口传入的是「工作副本」：关闭本窗口后暂存在草稿里，
/// 由分组管理窗口点「保存并关闭」时统一提交、「取消」时全部丢弃。
/// </summary>
public partial class RadialSubActionEditorWindow : Window
{
    private readonly RadialMenuConfig _cfg;
    private readonly RadialRing _ring;
    private readonly int _index;
    private readonly List<ActionBase> _actions = new();
    private readonly Dictionary<string, ActionBase> _actionById = new(StringComparer.Ordinal);
    private readonly RadialSubActionSelection _selection;
    private readonly ObservableCollection<SubActionChoiceItem> _availableItems = new();
    private readonly ObservableCollection<SubActionSelectedItem> _selectedItems = new();
    private bool _isRefreshing;

   // ---- 右栏鼠标按住拖动排序 ----
    private const double DragReorderThreshold = 4;
    private SubActionSelectedItem? _pendingDragItem;
    private Point _dragStartPoint;
    private bool _isDraggingSelected;
    private int _dragInsertionIndex = -1;

    public RadialSubActionEditorWindow(RadialMenuConfig cfg, RadialRing ring, int index, IEnumerable<ActionBase> actions)
    {
        InitializeComponent();
        RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, closeButton: TitleCloseBtn, allowMaximize: false);
        _cfg = cfg;
        _ring = ring;
        _index = index;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (action is null || string.IsNullOrWhiteSpace(action.Id)) continue;
            if (!seen.Add(action.Id)) continue;
            _actions.Add(action);
            _actionById[action.Id] = action;
        }

        _selection = new RadialSubActionSelection(_actions.Select(a => a.Id), cfg.GetSubActionIds(ring, index));

        ActionList.ItemsSource = _availableItems;
        SelectedList.ItemsSource = _selectedItems;
        RefreshLists();
    }

    /// <summary>重建左右两栏列表并恢复指定选中项；hintOverride 用于一次性操作反馈。</summary>
    private void RefreshLists(string? availableSelectionId = null, string? selectedSelectionId = null, string? hintOverride = null)
    {
        _isRefreshing = true;
        try
        {
            string query = (SearchBox.Text ?? string.Empty).Trim();
            _availableItems.Clear();
            foreach (var id in _selection.UnselectedIds)
            {
                if (!_actionById.TryGetValue(id, out var action)) continue;
                if (query.Length > 0 && !MatchesQuery(action, query)) continue;
                _availableItems.Add(new SubActionChoiceItem(action));
            }

            _selectedItems.Clear();
            int order = 1;
            foreach (var id in _selection.SelectedIds)
            {
                if (!_actionById.TryGetValue(id, out var action)) continue;
                _selectedItems.Add(new SubActionSelectedItem(action, order++));
            }
        }
        finally
        {
            _isRefreshing = false;
        }

        if (!string.IsNullOrEmpty(availableSelectionId))
        {
            var item = _availableItems.FirstOrDefault(i => string.Equals(i.Action.Id, availableSelectionId, StringComparison.Ordinal));
            if (item is not null)
            {
                ActionList.SelectedItem = item;
                ActionList.ScrollIntoView(item);
            }
        }

        if (!string.IsNullOrEmpty(selectedSelectionId))
        {
            var item = _selectedItems.FirstOrDefault(i => string.Equals(i.Action.Id, selectedSelectionId, StringComparison.Ordinal));
            if (item is not null)
            {
                SelectedList.SelectedItem = item;
                SelectedList.ScrollIntoView(item);
            }
        }

        UpdateUiState();
        UpdateHint(hintOverride);
    }

    private static bool MatchesQuery(ActionBase action, string query)
    {
        if (action.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrWhiteSpace(action.Group)
               && action.Group.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateUiState()
    {
        int selectedCount = _selection.SelectedCount;
        SelectedCountText.Text = $"{selectedCount} / {RadialMenuConfig.MaxSubActions}";
        AvailableCountText.Text = $"{_availableItems.Count} 项";

        var selectedLeft = ActionList.SelectedItems.OfType<SubActionChoiceItem>().ToList();
        AddButton.IsEnabled = selectedLeft.Count > 0 && _selection.CanAddMore;

        var selectedRight = SelectedList.SelectedItems.OfType<SubActionSelectedItem>().ToList();
        RemoveButton.IsEnabled = selectedRight.Count > 0;
   // 上移/下移按单个选中项调整顺序；多选时可先移除，或用鼠标拖动单项排序
        int rightIndex = selectedRight.Count == 1 ? _selection.IndexOfSelected(selectedRight[0].Action.Id) : -1;
        UpButton.IsEnabled = rightIndex > 0;
        DownButton.IsEnabled = rightIndex >= 0 && rightIndex < selectedCount - 1;
        ClearAllButton.IsEnabled = selectedCount > 0;

        EmptySelectedText.Visibility = selectedCount == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_availableItems.Count == 0)
        {
            EmptyAvailableText.Text = _selection.UnselectedCount == 0 && selectedCount > 0
                ? "所有动作都已加入子动作列表"
                : "没有匹配的动作";
            EmptyAvailableText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyAvailableText.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateHint(string? overrideMessage = null)
    {
        string? message = overrideMessage;
        if (string.IsNullOrEmpty(message) && _selection.SelectedCount >= RadialMenuConfig.MaxSubActions)
        {
            message = $"已选满 {RadialMenuConfig.MaxSubActions} 项（上限）；可移除或调整顺序后再添加。";
        }

        if (string.IsNullOrEmpty(message))
        {
            ValidationHintText.Text = string.Empty;
            ValidationHintText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ValidationHintText.Text = message;
            ValidationHintText.Visibility = Visibility.Visible;
        }
    }

    private void Save() => _cfg.SetSubActionIds(_ring, _index, _selection.SelectedIds);

    // ==================== 列表与搜索交互 ====================

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder is not null)
        {
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_selection is null) return;
        string? leftId = (ActionList.SelectedItem as SubActionChoiceItem)?.Action.Id;
        string? rightId = (SelectedList.SelectedItem as SubActionSelectedItem)?.Action.Id;
        RefreshLists(leftId, rightId);
    }

    private void ActionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing) return;
        UpdateUiState();
    }

    private void SelectedList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing) return;
        UpdateUiState();
    }

    private void ActionList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var item = FindItemData<SubActionChoiceItem>(ActionList, e.OriginalSource);
        if (item is null) return;
        AddSingle(item);
        e.Handled = true;
    }

    private void SelectedList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var item = FindItemData<SubActionSelectedItem>(SelectedList, e.OriginalSource);
        if (item is null) return;
        RemoveById(item.Action.Id);
        e.Handled = true;
    }

    private static T? FindItemData<T>(ListBox list, object? originalSource) where T : class
    {
        if (originalSource is not DependencyObject source) return null;
        return ItemsControl.ContainerFromElement(list, source) is ListBoxItem { DataContext: T data } ? data : null;
    }

    // ==================== 中间按钮 ====================

    private void Add_Click(object sender, RoutedEventArgs e) => AddSelected();

    private void AddSelected()
    {
        var picked = _availableItems.Where(item => ActionList.SelectedItems.Contains(item)).ToList();
        if (picked.Count == 0) return;

        if (!_selection.CanAddMore)
        {
            UpdateUiState();
            UpdateHint($"已达到上限 {RadialMenuConfig.MaxSubActions} 项，请先移除或调整已有子动作。");
            return;
        }

   // 记录添加完最后一项后左栏应当选中的下一项，保持连续添加顺手
        int lastPickedIndex = _availableItems.IndexOf(picked[^1]);
        string? nextLeftId = null;
        for (int i = lastPickedIndex + 1; i < _availableItems.Count; i++)
        {
            if (!picked.Contains(_availableItems[i]))
            {
                nextLeftId = _availableItems[i].Action.Id;
                break;
            }
        }

        int added = _selection.TryAddMany(picked.Select(p => p.Action.Id));
        if (added <= 0) return;

        Save();
        string lastAddedId = picked[added - 1].Action.Id;
        string? hint = picked.Count > added
            ? $"最多只能配置 {RadialMenuConfig.MaxSubActions} 个子动作，本次仅添加了 {added} 项，其余未加入。"
            : null;
        RefreshLists(nextLeftId, lastAddedId, hint);
    }

    private void AddSingle(SubActionChoiceItem item)
    {
        if (!_selection.TryAdd(item.Action.Id))
        {
            UpdateHint($"已达到上限 {RadialMenuConfig.MaxSubActions} 项，请先移除或调整已有子动作。");
            return;
        }

        Save();
        int index = _availableItems.IndexOf(item);
        string? nextLeftId = index >= 0 && index + 1 < _availableItems.Count
            ? _availableItems[index + 1].Action.Id
            : (index > 0 ? _availableItems[index - 1].Action.Id : null);
        RefreshLists(nextLeftId, item.Action.Id);
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => RemoveSelected();

    private void RemoveSelected()
    {
        var selected = _selectedItems
            .Where(item => SelectedList.SelectedItems.Contains(item))
            .ToList();
        if (selected.Count == 0) return;

        int firstIndex = _selection.IndexOfSelected(selected[0].Action.Id);
        foreach (var item in selected)
        {
            _selection.Remove(item.Action.Id);
        }

        Save();
        string? nextRightId = null;
        if (_selection.SelectedCount > 0)
        {
            nextRightId = _selection.SelectedIds[Math.Min(Math.Max(firstIndex, 0), _selection.SelectedCount - 1)];
        }

        // 移除后左栏选中首个被移回的动作，便于误操作后立即重新添加
        RefreshLists(selected[0].Action.Id, nextRightId);
    }

    private void RemoveById(string id)
    {
        int index = _selection.IndexOfSelected(id);
        if (index < 0 || !_selection.Remove(id)) return;

        Save();
        string? nextRightId = null;
        if (_selection.SelectedCount > 0)
        {
            nextRightId = _selection.SelectedIds[Math.Min(index, _selection.SelectedCount - 1)];
        }

        // 移除后左栏选中刚移回的动作，便于误操作后立即重新添加
        RefreshLists(id, nextRightId);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (SelectedList.SelectedItems.Count != 1) return;
        if (SelectedList.SelectedItem is not SubActionSelectedItem item) return;
        bool moved = delta < 0 ? _selection.MoveUp(item.Action.Id) : _selection.MoveDown(item.Action.Id);
        if (!moved) return;

        Save();
        RefreshLists(null, item.Action.Id);
    }

   // ==================== 右栏鼠标按住拖动排序（横线指示，松手才生效） ====================

    private void SelectedList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pendingDragItem = null;
        _isDraggingSelected = false;
        var item = FindItemData<SubActionSelectedItem>(SelectedList, e.OriginalSource);
        if (item is null) return;

        _pendingDragItem = item;
        _dragStartPoint = e.GetPosition(SelectedList);
        // 不设置 e.Handled，保留点击/多选/双击的原有行为
    }

    private void SelectedList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pendingDragItem is null) return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _pendingDragItem = null;
            return;
        }

        if (_isDraggingSelected) return;

        var p = e.GetPosition(SelectedList);
        if (Math.Abs(p.X - _dragStartPoint.X) < DragReorderThreshold &&
            Math.Abs(p.Y - _dragStartPoint.Y) < DragReorderThreshold)
        {
            return;
        }

        _isDraggingSelected = true;
        // 拖动时只移动当前按住的那一项；多选状态先收敛为单选，避免歧义
        SelectedList.SelectedItem = _pendingDragItem;
        ShowDragGhost(_pendingDragItem);
        DragOverlay.Visibility = Visibility.Visible;
        DragOverlay.Cursor = Cursors.SizeAll;
        DragOverlay.CaptureMouse();
        UpdateDragIndicator(p);
        UpdateDragGhost(p);
        e.Handled = true;
    }

    private void SelectedList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingSelected)
        {
            CommitSelectedDrag();
            e.Handled = true;
            return;
        }

        _pendingDragItem = null;
    }

    private void DragOverlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSelected) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelSelectedDrag();
            return;
        }

        var p = e.GetPosition(SelectedList);
        UpdateDragIndicator(p);
        UpdateDragGhost(p);
        e.Handled = true;
    }

    private void DragOverlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSelected) return;
        CommitSelectedDrag();
        e.Handled = true;
    }

    private void DragOverlay_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isDraggingSelected) CancelSelectedDrag();
    }

    /// <summary>拖动过程中只更新插入指示横线，不改动集合与配置（松手后才提交顺序）。</summary>
    private void UpdateDragIndicator(Point pointerInList)
    {
        if (_pendingDragItem is null || _selectedItems.Count == 0) return;

        int insertion = _selectedItems.Count;
        double lineY = 0;
        double lastBottom = 0;
        for (int i = 0; i < _selectedItems.Count; i++)
        {
            if (SelectedList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;
            double top = container.TranslatePoint(new Point(0, 0), SelectedList).Y;
            double bottom = top + container.ActualHeight;
            lastBottom = bottom;
            if (pointerInList.Y < top + container.ActualHeight / 2)
            {
                insertion = i;
                lineY = top;
                break;
            }
        }

        if (insertion >= _selectedItems.Count)
        {
            lineY = lastBottom;
        }

        _dragInsertionIndex = insertion;
        double indicatorTop = Math.Max(0, lineY - DropIndicator.Height / 2);
        DropIndicator.Margin = new Thickness(4, indicatorTop, 4, 0);
        DropIndicator.Visibility = Visibility.Visible;
    }

    private void ShowDragGhost(SubActionSelectedItem item)
    {
        var action = item.Action;
        var icon = ActionIconConverter.ConvertStatic(action);
        if (icon is not null)
        {
            DragGhostIcon.Source = icon;
            DragGhostIcon.Visibility = Visibility.Visible;
            DragGhostFallback.Visibility = Visibility.Collapsed;
        }
        else
        {
            DragGhostIcon.Visibility = Visibility.Collapsed;
            DragGhostFallback.Visibility = Visibility.Visible;
            DragGhostLetter.Text = string.IsNullOrWhiteSpace(action.Name)
                ? "?"
                : action.Name.Trim()[..1].ToUpperInvariant();
        }

        DragGhostName.Text = action.Name;
        DragItemGhost.Visibility = Visibility.Visible;
    }

    /// <summary>让半透明拖动项跟随鼠标（相对对话框内容区偏移一点，避免遮住指针）。</summary>
    private void UpdateDragGhost(Point pointerInList)
    {
        if (!_isDraggingSelected) return;
        var p = SelectedList.TranslatePoint(pointerInList, DialogContent);
        DragGhostTransform.X = p.X + 12;
        DragGhostTransform.Y = p.Y - 12;
    }

    /// <summary>松手提交：按最终插入位置一次性移动选中项并保存。</summary>
    private void CommitSelectedDrag()
    {
        var item = _pendingDragItem;
        int insertion = _dragInsertionIndex;
        bool wasDragging = _isDraggingSelected;
        int oldIndex = item is null ? -1 : _selectedItems.IndexOf(item);
        ResetDragState();

        if (!wasDragging || item is null || oldIndex < 0 || insertion < 0)
        {
            return;
        }

        int target = insertion > oldIndex ? insertion - 1 : insertion;
        target = Math.Clamp(target, 0, Math.Max(0, _selectedItems.Count - 1));
        if (target == oldIndex)
        {
            UpdateUiState();
            return;
        }

        if (!_selection.MoveTo(item.Action.Id, target))
        {
            UpdateUiState();
            return;
        }

        Save();
        // 刷新顺序号并保持当前拖动项选中；配置已即时写入
        RefreshLists(null, item.Action.Id);
    }

    private void CancelSelectedDrag()
    {
        bool wasDragging = _isDraggingSelected;
        ResetDragState();
        if (wasDragging)
        {
            UpdateUiState();
        }
    }

    private void ResetDragState()
    {
        _isDraggingSelected = false;
        _pendingDragItem = null;
        _dragInsertionIndex = -1;
        DropIndicator.Visibility = Visibility.Collapsed;
        DragItemGhost.Visibility = Visibility.Collapsed;
        DragOverlay.Visibility = Visibility.Collapsed;
        DragOverlay.Cursor = null;
        DragOverlay.ReleaseMouseCapture();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (_selection.SelectedCount == 0) return;
        CancelSelectedDrag();
        _selection.Clear();
        Save();
        RefreshLists();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_isDraggingSelected)
            {
                CancelSelectedDrag();
            }
            else
            {
                Close();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && SelectedList.IsKeyboardFocusWithin && SelectedList.SelectedItems.Count > 0)
        {
            RemoveSelected();
            e.Handled = true;
        }
    }
}
