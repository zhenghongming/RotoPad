using System;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.App.Services;

namespace RotoPad.App.ViewModels;

/// <summary>
/// 文本动作编辑器视图模型：以“克隆”方式包裹源 TextAction，
/// UI 绑定到工作副本，仅当用户点击“保存”时才写回源对象（避免取消时污染原数据）。
/// </summary>
public sealed class TextActionEditorViewModel : ObservableObject
{
    private readonly TextAction _original;
    private readonly TextAction _working;

    public TextActionEditorViewModel(TextAction original)
    {
        _original = original ?? throw new ArgumentNullException(nameof(original));
        _working = Clone(original);
        _baseline = Snapshot();
    }

    private readonly string _baseline;

   /// <summary>工作副本相对打开时是否有改动（关窗时据此提示「有未保存的修改」）。</summary>
    public bool HasUnsavedChanges => !string.Equals(_baseline, Snapshot(), StringComparison.Ordinal);

    private string Snapshot() =>
        string.Join("\u001F",
            _working.Name, _working.Icon, _working.Text.Content,
            _working.Text.AppendEnter ? "1" : "0", _working.Text.SendViaClipboard ? "1" : "0");

   /// <summary>直接绑定到工作副本，便于 XAML 以 {Binding Content} 等方式双向绑定。</summary>
    public TextAction Working => _working;

    /// <summary>用户是否已点击保存（App 据此决定是否需要把页面落盘）。</summary>
    public bool WasSaved { get; private set; }

    /// <summary>由宿主注入的统一持久化入口；返回 false 时本次保存会回滚原动作。</summary>
    public Func<Task<bool>>? PersistAsync { get; set; }

    public string? LastSaveError { get; private set; }

    public string Name
    {
        get => _working.Name;
        set => _working.Name = value;
    }

    public string Content
    {
        get => _working.Text.Content;
        set => _working.Text.Content = value;
    }

    public bool AppendEnter
    {
        get => _working.Text.AppendEnter;
        set => _working.Text.AppendEnter = value;
    }

    public bool SendViaClipboard
    {
        get => _working.Text.SendViaClipboard;
        set => _working.Text.SendViaClipboard = value;
    }

    public string Icon
    {
        get => _working.Icon;
        set
        {
            _working.Icon = value;
            OnPropertyChanged();
        }
    }

   /// <summary>把工作副本写回源对象（仅在用户点击保存时调用）。</summary>
    public void Save()
    {
        _original.Name = _working.Name;
        _original.Icon = _working.Icon;
        _original.PositionKey = _working.PositionKey;
        _original.Text.Content = _working.Text.Content;
        _original.Text.AppendEnter = _working.Text.AppendEnter;
        _original.Text.SendViaClipboard = _working.Text.SendViaClipboard;
        WasSaved = true;
    }

    /// <summary>保存失败时回滚源动作，避免“取消/放弃”后已修改的活对象被后续保存写盘。</summary>
    public async Task<bool> SaveAsync()
    {
        if (WasSaved) return true;

        var backup = Clone(_original);
        LastSaveError = null;
        var outcome = await EditorSession.SaveAsync(
            Save,
            PersistAsync,
            () =>
            {
                _original.Name = backup.Name;
                _original.Icon = backup.Icon;
                _original.PositionKey = backup.PositionKey;
                _original.Text = backup.Text;
                WasSaved = false;
            });
        LastSaveError = outcome.Error?.Message;
        return outcome.Saved;
    }

    private static TextAction Clone(TextAction src)
    {
        return new TextAction
        {
            Id = src.Id,
            Name = src.Name,
            Icon = src.Icon,
            Hotkey = src.Hotkey,
            PositionKey = src.PositionKey,
            Group = src.Group,
            Text = new TextActionDef
            {
                Content = src.Text.Content,
                AppendEnter = src.Text.AppendEnter,
                SendViaClipboard = src.Text.SendViaClipboard
            }
        };
    }
}
