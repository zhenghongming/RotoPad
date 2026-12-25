using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

/// <summary>
/// 鼠标手势绑定管理：维护「方向序列 → 动作 Id」映射（工作副本，确定时写回原字典）。
/// 方向可选 8 基础方向或常用双笔组合；动作为全局动作页中的动作。
/// </summary>
public partial class GestureBindingsWindow : Window
{
    private readonly Dictionary<string, string?> _original;
    private readonly List<GestureBindingRow> _rows = new();

    public GestureBindingsWindow(Dictionary<string, string?> gestures, IEnumerable<ActionBase> availableActions)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, closeButton: TitleCloseBtn, allowMaximize: false);
        _original = gestures;

        DirectionCombo.ItemsSource = MouseGestureConfig.BaseDirections
            .Concat(MouseGestureConfig.CommonCombos)
            .ToList();
        var actions = availableActions.OrderBy(a => a.Name).ToList();
        ActionCombo.ItemsSource = actions;

        foreach (var kv in gestures)
        {
            if (string.IsNullOrWhiteSpace(kv.Value))
            {
                continue; // 跳过未绑定的槽位
            }

            var act = actions.FirstOrDefault(a => a.Id == kv.Value);
            _rows.Add(new GestureBindingRow
            {
                Gesture = kv.Key,
                ActionId = kv.Value,
                ActionName = act?.Name ?? "(动作已删除)"
            });
        }

        BindingList.ItemsSource = _rows;
    }

    private void AddBinding_Click(object sender, RoutedEventArgs e)
    {
        if (DirectionCombo.SelectedItem is not string gesture)
        {
            return;
        }

        if (ActionCombo.SelectedItem is not ActionBase act)
        {
            return;
        }

        var existing = _rows.FirstOrDefault(r => r.Gesture == gesture);
        if (existing is not null)
        {
            existing.ActionId = act.Id;
            existing.ActionName = act.Name;
        }
        else
        {
            _rows.Add(new GestureBindingRow { Gesture = gesture, ActionId = act.Id, ActionName = act.Name });
        }

        BindingList.Items.Refresh();
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (BindingList.SelectedItem is GestureBindingRow row)
        {
            _rows.Remove(row);
            BindingList.Items.Refresh();
        }
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        _rows.Clear();
        BindingList.Items.Refresh();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        _original.Clear();
        foreach (var r in _rows)
        {
            if (!string.IsNullOrEmpty(r.ActionId))
            {
                _original[r.Gesture] = r.ActionId;
            }
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

/// <summary>绑定列表行：方向序列 + 动作 Id + 显示名。</summary>
public class GestureBindingRow
{
    public string Gesture { get; set; } = string.Empty;
    public string? ActionId { get; set; }
    public string ActionName { get; set; } = string.Empty;
}
