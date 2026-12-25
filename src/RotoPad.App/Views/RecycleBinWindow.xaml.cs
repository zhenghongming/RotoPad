using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RotoPad.App.Services;
using RotoPad.Core.Models;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>
/// 动作回收站窗口：列出已删除动作，支持还原 / 永久删除 / 清空。
/// </summary>
public partial class RecycleBinWindow : Window
{
    private readonly RecycleBinService _bin;
   /// <summary>还原回调：把动作放回页面并等待页面保存，返回成功后窗口才把它从回收站移除。</summary>
    private readonly Func<RecycledItem, Task<bool>>? _onRestore;
    private readonly ObservableCollection<RecycledItem> _items = new();

    public RecycleBinWindow(RecycleBinService bin, Func<RecycledItem, Task<bool>>? onRestore = null)
    {
        InitializeComponent();
        RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, TitleMinBtn, TitleMaxBtn, TitleCloseBtn, allowMaximize: true);
        _bin = bin;
        _onRestore = onRestore;

        ItemsList.ItemsSource = _items;
        RefreshList();
    }

    private void RefreshList()
    {
        _items.Clear();
        foreach (var item in _bin.Items)
        {
            _items.Add(item);
        }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not RecycledItem item) return;

   // 先确认动作已经放回页面，再从回收站移除：此前是先移除再还原，还原一旦失败就等于把动作永久删了。
        if (_onRestore is null || !await _onRestore(item)) return;

        try
        {
            _bin.Remove(item.Action.Id);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"从回收站移除「{item.Action.Name}」失败");
            AppMessageBox.Show(
                $"动作已还原，但从回收站移除时出错（再次点还原即可清除这条记录）：\n{ex.Message}",
                "还原", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        RefreshList();
    }

    private void PermanentDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not RecycledItem item) return;

        var result = AppMessageBox.Show(
            $"永久删除「{item.Action.Name}」？此操作不可恢复。",
            "永久删除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        _bin.Remove(item.Action.Id);
        RefreshList();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) return;

        var result = AppMessageBox.Show(
            $"清空回收站（共 {_items.Count} 个动作）？此操作不可恢复。",
            "清空回收站",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        _bin.Clear();
        RefreshList();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
