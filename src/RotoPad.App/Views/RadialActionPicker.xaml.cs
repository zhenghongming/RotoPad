using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RotoPad.Core.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace RotoPad.App.Views;

/// <summary>轮盘动作选择器列表项（支持标记已在其它子动作槽位占用的动作，防止重复配置）。</summary>
public sealed class RadialPickerActionItem
{
    public ActionBase Action { get; }
    public bool IsAlreadyAdded { get; }
    public string Name => Action.Name;
    public double RowOpacity => IsAlreadyAdded ? 0.48 : 1.0;
    public string TagText => IsAlreadyAdded ? "已配置" : string.Empty;
    public Visibility TagVisibility => IsAlreadyAdded ? Visibility.Visible : Visibility.Collapsed;

    public RadialPickerActionItem(ActionBase action, bool isAlreadyAdded)
    {
        Action = action;
        IsAlreadyAdded = isAlreadyAdded;
    }
}

/// <summary>轮盘动作选择器：从已有动作列表中挑选一个分配到某位置，或清空该位置。</summary>
public partial class RadialActionPicker : Window
{
    private const string DefaultPromptText = "选择一个动作分配到该位置（或清空）：";

   /// <summary>选定结果：选中的动作；null 表示“清空该位置”；未操作关闭则为 null 且 DialogResult=false。</summary>
    public ActionBase? SelectedAction { get; private set; }

   /// <summary>true 表示用户选择“清空此位置”。</summary>
    public bool Cleared { get; private set; }

    public RadialActionPicker(System.Collections.Generic.IEnumerable<ActionBase> actions, ISet<string>? disabledActionIds = null)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        ActionList.ItemsSource = actions
            .Select(a => new RadialPickerActionItem(a, disabledActionIds is not null && disabledActionIds.Contains(a.Id)))
            .ToList();
        OkButton.IsEnabled = false;
    }

    private void ActionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ActionList.SelectedItem is RadialPickerActionItem item)
        {
            OkButton.IsEnabled = !item.IsAlreadyAdded;
            PickerPromptText.Text = item.IsAlreadyAdded
                ? $"「{item.Name}」已在其它子项中配置，请选择其它动作："
                : DefaultPromptText;
            PickerPromptText.Foreground = item.IsAlreadyAdded
                ? (TryFindResource("WarningBrush") as Brush ?? Brushes.DarkOrange)
                : (TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray);
        }
        else
        {
            OkButton.IsEnabled = false;
            PickerPromptText.Text = DefaultPromptText;
            PickerPromptText.Foreground = TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        }
    }

    private void ActionList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => Confirm();

    private void Ok_Click(object sender, RoutedEventArgs e) => Confirm();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Cleared = true;
        SelectedAction = null;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Confirm()
    {
        if (ActionList.SelectedItem is RadialPickerActionItem item)
        {
            if (item.IsAlreadyAdded)
            {
                RotoPad.App.Infrastructure.ToastService.Show(
                    $"「{item.Name}」已在其它子项中配置，请勿重复选择",
                    RotoPad.App.Infrastructure.ToastType.Warning);
                return;
            }
            SelectedAction = item.Action;
            DialogResult = true;
            Close();
        }
    }
}
