using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using RotoPad.App.Infrastructure;
using RotoPad.App.ViewModels;

namespace RotoPad.App.Views;

/// <summary>
/// 文本动作编辑器：编辑文本内容、变量、追加回车、剪贴板粘贴等参数。
/// 与简单动作编辑器一致，采用克隆式工作副本，仅保存时落盘。
/// </summary>
public partial class TextActionEditorWindow : Window, IUnsavedChangesGuard
{
    public TextActionEditorViewModel ViewModel { get; }
    private bool _saving;
    public bool HasUnsavedChanges => !ViewModel.WasSaved && ViewModel.HasUnsavedChanges;

    public TextActionEditorWindow(TextActionEditorViewModel vm)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        ViewModel = vm;
        DataContext = vm;

   // 未保存的改动在关窗（右上角 × / 取消）时先确认，不再静默丢弃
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

   /// <summary>在光标处插入变量占位符（如 {date}）。</summary>
    private void InsertVar_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string token && ContentBox is not null)
        {
            int caret = ContentBox.CaretIndex;
            ContentBox.Text = ContentBox.Text.Insert(caret, token);
            ContentBox.CaretIndex = caret + token.Length;
            ContentBox.Focus();
        }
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

    private void PickFromLibrary_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new IconManagerWindow(pickMode: true);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && dlg.SelectedRelativePath is not null)
        {
            ViewModel.Icon = dlg.SelectedRelativePath;
        }
    }
}
