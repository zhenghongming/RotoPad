using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using RotoPad.Core.Models;
using Button = System.Windows.Controls.Button;
using Border = System.Windows.Controls.Border;
using StackPanel = System.Windows.Controls.StackPanel;
using TextBlock = System.Windows.Controls.TextBlock;
using Grid = System.Windows.Controls.Grid;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using CornerRadius = System.Windows.CornerRadius;
using Thickness = System.Windows.Thickness;

namespace RotoPad.App.Views;

/// <summary>
/// 轮盘动作项子动作配置：最多 7 个子动作，按顺序排布在父动作展开环上。
/// 直接写入 RadialMenuConfig.SubActions（与轮盘其它配置一样即改即生效）。
/// </summary>
public partial class RadialSubActionEditorWindow : Window
{
    private readonly RadialMenuConfig _cfg;
    private readonly RadialRing _ring;
    private readonly int _index;
    private readonly List<ActionBase> _actions;
    private readonly Dictionary<string, ActionBase> _actionById = new(StringComparer.Ordinal);
    private readonly List<string?> _ids = new();

    public RadialSubActionEditorWindow(RadialMenuConfig cfg, RadialRing ring, int index, IEnumerable<ActionBase> actions)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, closeButton: TitleCloseBtn, allowMaximize: false);
        _cfg = cfg;
        _ring = ring;
        _index = index;
        _actions = actions.ToList();
        foreach (var a in _actions) _actionById[a.Id] = a;

        var existing = cfg.GetSubActionIds(ring, index);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawId in existing)
        {
            if (_ids.Count >= RadialMenuConfig.MaxSubActions) break;
            if (string.IsNullOrWhiteSpace(rawId) || !seen.Add(rawId)) continue;
            _ids.Add(rawId);
        }
        while (_ids.Count < RadialMenuConfig.MaxSubActions)
            _ids.Add(null);

        BuildRows();
    }

   /// <summary>从应用主题资源取画刷（深浅色调随当前主题）。</summary>
    private static Brush ThemeBrush(string key, Brush fallback)
        => System.Windows.Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private void BuildRows()
    {
        SlotsPanel.Children.Clear();
        var surface = ThemeBrush("BgSurfaceBrush", Brushes.White);
        var border = ThemeBrush("ThemeBorderBrush", new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)));
        var strongBorder = ThemeBrush("ThemeBorderStrongBrush", new SolidColorBrush(Color.FromRgb(0xD7, 0xDF, 0xEC)));
        var muted = ThemeBrush("TextMutedBrush", new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)));
        for (int slot = 0; slot < _ids.Count; slot++)
        {
            int s = slot;
            string? id = _ids[slot];
            ActionBase? action = id is not null && _actionById.TryGetValue(id, out var a) ? a : null;

            var row = new Border
            {
                Background = surface,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });

            var num = new TextBlock
            {
                Text = (slot + 1).ToString(),
                Foreground = muted,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            Grid.SetColumn(num, 0);
            grid.Children.Add(num);

            var chooseBtn = new Button
            {
                Content = action is null ? "（空）点击选择子动作…" : action.Name,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Height = 30,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Background = surface,
                BorderBrush = strongBorder,
                Foreground = ThemeBrush("TextPrimaryBrush", Brushes.Black),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (action is null)
            {
                chooseBtn.Foreground = muted;
            }
            chooseBtn.Click += (_, _) => PickAction(s);
            Grid.SetColumn(chooseBtn, 1);
            grid.Children.Add(chooseBtn);

            var clearBtn = new Button
            {
                Content = "清空",
                Width = 54,
                Height = 30,
                IsEnabled = action is not null,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            clearBtn.Click += (_, _) =>
            {
                _ids[s] = null;
                ClearValidationHint();
                Save();
                BuildRows();
            };
            Grid.SetColumn(clearBtn, 2);
            grid.Children.Add(clearBtn);

            row.Child = grid;
            SlotsPanel.Children.Add(row);
        }
    }

    private void PickAction(int slot)
    {
   // 收集其它子项已占用的动作 Id，传入选择器直接标灰防重
        var usedByOthers = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _ids.Count; i++)
        {
            if (i != slot && !string.IsNullOrWhiteSpace(_ids[i]))
                usedByOthers.Add(_ids[i]!);
        }

        var picker = new RadialActionPicker(_actions, usedByOthers) { Owner = this };
        if (picker.ShowDialog() != true) return;

        string? pickedId = picker.Cleared ? null : picker.SelectedAction?.Id;

   // 二次校验：严格阻止与其它子项重复配置，避免弹框显示与保存结果不一致
        int dupSlot = RadialMenuConfig.FindDuplicateSubActionSlot(_ids, slot, pickedId);
        if (dupSlot >= 0)
        {
            string dupName = pickedId is not null && _actionById.TryGetValue(pickedId, out var dupAct)
                ? dupAct.Name
                : (pickedId ?? string.Empty);
            string msg = $"「{dupName}」已在第 {dupSlot + 1} 项中配置，不能重复选择";
            ShowValidationHint(msg);
            RotoPad.App.Infrastructure.ToastService.Show(msg, RotoPad.App.Infrastructure.ToastType.Warning);
            return;
        }

        ClearValidationHint();
        _ids[slot] = pickedId;
        Save();
        BuildRows();
    }

    private void ShowValidationHint(string message)
    {
        ValidationHintText.Text = message;
        ValidationHintText.Visibility = Visibility.Visible;
    }

    private void ClearValidationHint()
    {
        ValidationHintText.Text = string.Empty;
        ValidationHintText.Visibility = Visibility.Collapsed;
    }

    private void Save() => _cfg.SetSubActionIds(_ring, _index, _ids);

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _ids.Count; i++) _ids[i] = null;
        ClearValidationHint();
        Save();
        BuildRows();
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
