using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
// 显式别名消解 WPF 与 WinForms 同名类型冲突（项目同时 UseWPF + UseWindowsForms）。
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

/// <summary>
/// 悬浮按钮管理窗口。
/// 列出当前所有悬浮按钮，支持切换名称标签、绑定/解绑进程、删除；
/// 通过订阅 <see cref="FloatingButtonManager.Changed"/> 实时刷新（新增 / 删除 / 绑定变化都反映）。
/// </summary>
public partial class FloatingButtonManagerWindow : Window
{
    private readonly FloatingButtonManager _manager;

    public FloatingButtonManagerWindow(FloatingButtonManager manager)
    {
        _manager = manager;
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        Loaded += (_, _) =>
        {
            Rebuild();
            _manager.Changed += OnManagerChanged;
        };
        Closed += (_, _) => _manager.Changed -= OnManagerChanged;
    }

    private void OnManagerChanged() => Rebuild();

    private void Rebuild()
    {
        var rows = new ObservableCollection<FloatingButtonRow>();
        foreach (var item in _manager.Items)
        {
            var action = _manager.GetAction(item.ActionId);
            var icon = action is null ? null : ActionIconConverter.ConvertStatic(action);
            var name = action?.Name ?? "(动作已删除)";
            bool isBound = !string.IsNullOrWhiteSpace(item.BoundProcess);
            var bound = isBound ? $"仅 {item.BoundProcess}" : "始终显示";
            rows.Add(new FloatingButtonRow(item, icon, name, bound, isBound));
        }

        ListBox.ItemsSource = rows;
    }

    private void Label_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb && cb.DataContext is FloatingButtonRow row)
        {
            _manager.SetShowLabel(row.Item, cb.IsChecked == true);
        }
    }

    private void Bind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is FloatingButtonRow row)
        {
            if (row.IsBound)
            {
                _manager.Unbind(row.Item);
            }
            else
            {
                _manager.BindToCurrentProcess(row.Item);
            }
   // 管理器会通过 Changed 事件触发 Rebuild；这里也直接刷新以即时反馈。
            Rebuild();
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is FloatingButtonRow row)
        {
            _manager.Remove(row.Item);
            Rebuild();
        }
    }
}

/// <summary>管理器列表中的单行视图模型（图标 / 名称 / 绑定状态 / 标签开关）。</summary>
public sealed class FloatingButtonRow
{
    public FloatingButtonItem Item { get; }

    public ImageSource? Icon { get; }

    public string Name { get; }

    public string BoundText { get; }

    public bool IsBound { get; }

    public string BindButtonText => IsBound ? "解绑" : "绑定进程";

    public bool ShowLabel
    {
        get => Item.ShowLabel;
        set => Item.ShowLabel = value;
    }

    public FloatingButtonRow(FloatingButtonItem item, ImageSource? icon, string name, string boundText, bool isBound)
    {
        Item = item;
        Icon = icon;
        Name = name;
        BoundText = boundText;
        IsBound = isBound;
    }
}
