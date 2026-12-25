using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RotoPad.App.Infrastructure;
using RotoPad.Storage.Json;

namespace RotoPad.App.Views;

/// <summary>
/// 图标管理面板：浏览 Data/icons 图标库，支持导入（图片或 exe/dll 等）、删除、预览、
/// 复制相对路径、拖放。pickMode=true 时作为“从图标库选择”对话框，双击或点“选择”返回图标引用。
/// 增加「内置图标」来源：切换后网格展示内置矢量图标（builtin:名称），
/// 选择/复制返回 <c>builtin:&lt;名称&gt;</c>，可直接写入动作 Icon 字段。
/// </summary>
public partial class IconManagerWindow : Window
{
    private enum SourceKind { File, Builtin }

    private readonly List<string> _allItems = new();
    private readonly ObservableCollection<string> _items = new();
    private readonly bool _pickMode;
    private SourceKind _source = SourceKind.File;
    private string? _selectedRef;

   /// <summary>pickMode 下选中并确认后返回的图标引用（文件来源=相对路径；内置来源=builtin:名称）。</summary>
    public string? SelectedRelativePath { get; private set; }

    public IconManagerWindow(bool pickMode = false)
    {
   // 注入绑定用的转换器，必须在 InitializeComponent 之前，供 XAML {StaticResource} 解析
        Resources["IconPathConv"] = new IconPathConverter();
        Resources["FileNameConv"] = new FileNameConverter();

        InitializeComponent();
        RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, TitleMinBtn, TitleMaxBtn, TitleCloseBtn, allowMaximize: true);
        Icon = AppIcon.WpfIcon;

        _pickMode = pickMode;
        LbIcons.ItemsSource = _items;
        if (_pickMode)
        {
            BtnPick.Visibility = Visibility.Visible;
            Title = "从图标库选择";
            TxtWindowTitle.Text = "从图标库选择";
        }

        SyncSourceUi();

   // 允许把文件拖入网格导入
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (_source != SourceKind.File) return; // 内置视图不接受拖入导入
            if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
            {
                ImportFiles(files);
            }
        };

   // 右键图标前先选中该项，保证右键菜单（删除/复制路径）作用于正确图标
        LbIcons.PreviewMouseRightButtonDown += LbIcons_PreviewMouseRightButtonDown;

        Refresh();
    }

    private void Refresh()
    {
        _allItems.Clear();
        if (_source == SourceKind.File)
        {
            foreach (var f in IconStore.ListLibrary())
            {
                _allItems.Add(f);
            }
        }
        else
        {
            foreach (var name in BuiltinIcons.Names)
            {
                _allItems.Add(BuiltinIcons.Prefix + name);
            }
        }

        ApplyFilter();
    }

   /// <summary>按 TxtSearch 文本过滤 _allItems 到显示的 _items，并更新计数文案。</summary>
    private void ApplyFilter()
    {
        var q = TxtSearch?.Text?.Trim() ?? string.Empty;
        if (TxtSearchHint is not null)
        {
            TxtSearchHint.Visibility = string.IsNullOrEmpty(TxtSearch?.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
        _items.Clear();
        foreach (var it in _allItems)
        {
   // 文件来源按文件名；内置来源按 builtin: 之后的名称
            var display = _source == SourceKind.Builtin && it.StartsWith(BuiltinIcons.Prefix, StringComparison.OrdinalIgnoreCase)
                ? it.Substring(BuiltinIcons.Prefix.Length)
                : Path.GetFileName(it);
            if (q.Length == 0 || display.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _items.Add(it);
            }
        }

        TxtCount.Text = _source == SourceKind.File
            ? $"共显示 {_items.Count} / {_allItems.Count} 个图标"
            : $"共显示 {_items.Count} / {_allItems.Count} 个内置矢量图标";
    }

    private void Search_TextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();

    private void LbIcons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedRef = LbIcons.SelectedItem as string;
    }

    private void Import_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入图标",
            Filter = "图片/SVG/程序|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.gif;*.webp;*.svg;*.exe;*.dll;*.lnk|SVG 矢量图标|*.svg|所有文件|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog() == true)
        {
            ImportFiles(dlg.FileNames);
        }
    }

    private void ImportFiles(IEnumerable<string> files)
    {
        int ok = 0, fail = 0;
        foreach (var f in files)
        {
            var rel = IconStore.ImportFromFile(f);
            if (rel is null) fail++; else ok++;
        }

        Refresh();
        if (fail > 0)
        {
            AppMessageBox.Show($"成功导入 {ok} 个，失败 {fail} 个（文件不存在或图标无法提取）。",
                "导入图标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (_source == SourceKind.Builtin)
        {
            AppMessageBox.Show("内置矢量图标不可删除。", "删除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_selectedRef is null)
        {
            AppMessageBox.Show("请先选择要删除的图标。", "删除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var name = Path.GetFileName(_selectedRef);
        if (AppMessageBox.Show($"确定删除图标「{name}」？引用它的动作将回退为首字母头像。",
                "删除图标", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            IconStore.DeleteLibraryFile(_selectedRef);
            Refresh();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("删除失败：" + ex.Message, "删除", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LbIcons_PreviewMouseRightButtonDown(object? sender, System.Windows.Input.MouseButtonEventArgs e)
    {
   // 右键图标时先选中该项，确保右键菜单（删除/复制路径）作用于正确图标
        if (sender is not System.Windows.Controls.ListBox lb) return;
        var hit = System.Windows.Media.VisualTreeHelper.HitTest(lb, e.GetPosition(lb));
        var dep = hit?.VisualHit;
        while (dep is not null && dep is not ListBoxItem)
        {
            dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
        }
        if (dep is ListBoxItem item) item.IsSelected = true;
    }

    private void CtxDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (_source == SourceKind.Builtin)
        {
            AppMessageBox.Show("内置矢量图标不可删除。", "删除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_selectedRef is null)
        {
            AppMessageBox.Show("请先选择要删除的图标。", "删除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var name = Path.GetFileName(_selectedRef);
        if (AppMessageBox.Show($"确定删除图标「{name}」？引用它的动作将回退为首字母头像。",
                "删除图标", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            IconStore.DeleteLibraryFile(_selectedRef);
            Refresh();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("删除失败：" + ex.Message, "删除", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CtxCopyPath_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedRef is null) return;
   // 文件来源→相对路径；内置来源→builtin:名称（本身就是动作 Icon 需要的字面值）
        var value = _source == SourceKind.File ? ToRelative(_selectedRef) : _selectedRef;
        System.Windows.Clipboard.SetText(value);
        TxtHint.Text = $"已复制图标引用：{value}";
    }

    private void CopyPath_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedRef is null) return;
   // 文件来源→相对路径；内置来源→builtin:名称（本身就是动作 Icon 需要的字面值）
        var value = _source == SourceKind.File ? ToRelative(_selectedRef) : _selectedRef;
        System.Windows.Clipboard.SetText(value);
        TxtHint.Text = $"已复制图标引用：{value}";
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e) => Refresh();

    private void SrcFile_Click(object? sender, RoutedEventArgs e)
    {
        if (_source == SourceKind.File) return;
        _source = SourceKind.File;
        SyncSourceUi();
        Refresh();
    }

    private void SrcBuiltin_Click(object? sender, RoutedEventArgs e)
    {
        if (_source == SourceKind.Builtin) return;
        _source = SourceKind.Builtin;
        SyncSourceUi();
        Refresh();
    }

    private void SyncSourceUi()
    {
        var fileActive = _source == SourceKind.File;
        if (BtnSrcFile is not null) BtnSrcFile.FontWeight = fileActive ? FontWeights.Bold : FontWeights.Normal;
        if (BtnSrcBuiltin is not null) BtnSrcBuiltin.FontWeight = fileActive ? FontWeights.Normal : FontWeights.Bold;
        if (BtnImport is not null) BtnImport.Visibility = fileActive ? Visibility.Visible : Visibility.Collapsed;
        if (BtnDelete is not null) BtnDelete.Visibility = fileActive ? Visibility.Visible : Visibility.Collapsed;
        TxtHint.Text = fileActive
            ? "可将文件（图片、SVG 或 exe/dll）直接拖入左侧网格导入。"
            : "内置矢量图标为线性风格，选择后动作 Icon 写入 builtin:名称（跨分辨率清晰、可统一着色）。";
    }

    private void Pick_Click(object? sender, RoutedEventArgs e) => ConfirmPick();

    private void ConfirmPick()
    {
        if (_selectedRef is null) return;
   // 文件来源→相对路径；内置来源→builtin:名称
        SelectedRelativePath = _source == SourceKind.File ? ToRelative(_selectedRef) : _selectedRef;
        DialogResult = true;
        Close();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void LbIcons_MouseDoubleClick(object? sender, System.Windows.Input.MouseButtonEventArgs e)
    {
   // 仅在「从图标库选择」(pickMode) 下：双击图标 = 选中并关闭窗口。
   // 调用方通过 ShowDialog()==true 读取 SelectedRelativePath 自动回填，与「选择」按钮同路径。
        if (!_pickMode) return;
        if (LbIcons.SelectedItem is null) return;
        ConfirmPick();
    }

    private static string ToRelative(string absolute) => Path.GetRelativePath(AppDataLocations.BaseDir, absolute);
}

/// <summary>把绝对路径转为仅文件名，用于缩略图下方文字。</summary>
internal sealed class FileNameConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is string s && !string.IsNullOrEmpty(s) ? (object)Path.GetFileName(s) : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
