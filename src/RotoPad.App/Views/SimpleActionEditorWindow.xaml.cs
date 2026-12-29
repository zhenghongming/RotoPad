using System;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using RotoPad.App.Infrastructure;
using RotoPad.App.ViewModels;

namespace RotoPad.App.Views;

/// <summary>
/// 简单动作编辑器：直接编辑 启动程序 / 打开网址 / 发送按键 / 文本列表 / 文件夹列表 / 运行脚本 的参数。
/// 与组合动作编辑器不同，简单动作没有步骤树，这里只编辑单一操作的参数。
/// </summary>
public partial class SimpleActionEditorWindow : Window, IUnsavedChangesGuard
{
    public SimpleActionEditorViewModel ViewModel { get; }
    private bool _saving;
    public bool HasUnsavedChanges => !ViewModel.WasSaved && ViewModel.HasUnsavedChanges;

    public SimpleActionEditorWindow(SimpleActionEditorViewModel vm)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        ViewModel = vm;
        DataContext = vm;

   // 未保存的改动在关窗（右上角 × / Esc / 取消）时先确认，不再静默丢弃
        Closing += (_, e) =>
        {
            if (ViewModel.WasSaved || !ViewModel.HasUnsavedChanges)
            {
                return;
            }

            if (!EditorCloseGuard.ConfirmDiscard(this))
            {
                e.Cancel = true;
            }
        };
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_saving) return;
        _saving = true;
        try
        {
            if (await ViewModel.SaveAsync())
            {
                DialogResult = true;
                Close();
            }
            else
            {
                AppMessageBox.Show(this,
                    "保存失败，窗口保持打开以便重试。\n" + (ViewModel.LastSaveError ?? "页面未能写入磁盘"),
                    "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            _saving = false;
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
   // 不设 DialogResult：它会立刻触发一次 Close；若有未保存改动且用户选「否」，
   // 紧随其后的 Close() 又会再弹一次确认框。只调用 Close() 由 Closing 统一接管；
   // ShowDialog 返回 null，调用方按「未保存/取消」处理。
        Close();
    }

    private void BrowseIcon_Click(object? sender, RoutedEventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "图片/SVG/程序|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.gif;*.webp;*.svg;*.exe;*.dll;*.lnk|图片/SVG 文件|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.gif;*.webp;*.svg|可执行文件|*.exe;*.dll;*.lnk|所有文件|*.*",
            Title = "选择图标（图片 / SVG / 程序，将导入或提取图标）"
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            var saved = IconStore.ImportFromFile(dlg.FileName);
            if (saved is not null)
            {
                ViewModel.Icon = saved;
            }
        }
    }

   /// <summary>"图标库"按钮：打开图标管理面板（单选模式），把选中的库内图标路径写回 VM。</summary>
    private void PickFromLibrary_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new IconManagerWindow(pickMode: true);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && dlg.SelectedRelativePath is not null)
        {
            ViewModel.Icon = dlg.SelectedRelativePath;
        }
    }

   /// <summary>"…"浏览按钮：弹出文件选择对话框，筛选可执行文件和快捷方式。</summary>
    private void BrowseExe_Click(object? sender, RoutedEventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "可执行文件|*.exe;*.com;*.bat;*.cmd;*.ps1;*.vbs;*.wsf|快捷方式|*.lnk|所有文件|*.*",
            Title = "选择程序文件"
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            string path = dlg.FileName;
   // 如果是 .lnk 快捷方式，解析为实际目标
            if (ShortcutResolver.IsShortcut(path))
                path = ShortcutResolver.Resolve(path);
            ViewModel.Exe = path;
        }
    }

   /// <summary>拖拽经过 Exe 文本框（Preview 级别）：仅接受文件拖拽，显示复制光标。
   /// 使用 Preview 事件确保在 TextBox 内置拖放行为之前处理，避免默认文本操作吞掉事件。</summary>
    private void ExeTextBox_PreviewDragOver(object? sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
        }
    }

   /// <summary>释放拖拽到 Exe 文本框的文件（Preview 级别）：取第一个文件路径填入 ViewModel，自动解析快捷方式。</summary>
    private void ExeTextBox_PreviewDrop(object? sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) && e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            string path = files[0];
   // 如果是 .lnk 快捷方式，解析为实际目标
            if (ShortcutResolver.IsShortcut(path))
                path = ShortcutResolver.Resolve(path);
            ViewModel.Exe = path;
            e.Handled = true;
        }
    }

   // ==================== 文件夹列表 ====================

    private void AddFolderPath_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择要加入列表的文件夹",
            Multiselect = true
        };

        if (dlg.ShowDialog(this) == true)
        {
            ViewModel.AddPaths(dlg.FolderNames);
        }
    }

    private void AddFilePath_Click(object? sender, RoutedEventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择要加入列表的文件",
            Multiselect = true,
            Filter = "所有文件|*.*"
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            ViewModel.AddPaths(dlg.FileNames);
        }
    }

    private void PastePaths_Click(object? sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = System.Windows.Clipboard.GetText();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, "读取剪贴板失败：" + ex.Message, "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            AppMessageBox.Show(this, "剪贴板中没有文本路径。", "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var paths = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        int added = ViewModel.AddPaths(paths);

        if (added == 0)
        {
            AppMessageBox.Show(this, "没有新增路径（可能为空行、重复或已存在）。", "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void RemovePath_Click(object? sender, RoutedEventArgs e) => ViewModel.RemoveSelectedPath();

    private void MovePathUp_Click(object? sender, RoutedEventArgs e) => ViewModel.MoveSelectedPath(-1);

    private void MovePathDown_Click(object? sender, RoutedEventArgs e) => ViewModel.MoveSelectedPath(1);

    private void BrowseFileManager_Click(object? sender, RoutedEventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择文件管理器程序",
            Filter = "可执行文件|*.exe|所有文件|*.*"
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            ViewModel.FileManagerExe = dlg.FileName;
        }
    }

   // ==================== 输入文本列表 ====================

    private void AddTextItem_Click(object? sender, RoutedEventArgs e)
    {
        ViewModel.AddTextItem();
        TextItemsList.ScrollIntoView(ViewModel.SelectedTextItem);
    }

    private void RemoveTextItem_Click(object? sender, RoutedEventArgs e) => ViewModel.RemoveTextItem();

    private void MoveTextItemUp_Click(object? sender, RoutedEventArgs e) => ViewModel.MoveTextItem(-1);

    private void MoveTextItemDown_Click(object? sender, RoutedEventArgs e) => ViewModel.MoveTextItem(1);

   /// <summary>批量粘贴：剪贴板文本按行拆成多条（跳过空行）。</summary>
    private void PasteTextItems_Click(object? sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = System.Windows.Clipboard.GetText();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, "读取剪贴板失败：" + ex.Message, "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            AppMessageBox.Show(this, "剪贴板中没有文本。", "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int added = ViewModel.AddTextItemsFromLines(text);
        if (added == 0)
        {
            AppMessageBox.Show(this, "没有新增文本（可能全是空行）。", "批量粘贴",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
