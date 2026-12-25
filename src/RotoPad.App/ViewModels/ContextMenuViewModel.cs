using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.ViewModels;

/// <summary>上下文右键菜单中的单个动作条目。</summary>
public class ContextMenuItemModel : ObservableObject
{
    private bool _isSelected;

    public ActionBase Action { get; }

    public string Name => Action.Name ?? string.Empty;

    public ImageSource? Icon => IconLoader.Load(Action.Icon);

   /// <summary>键盘导航高亮（上下键移动）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public System.Windows.Input.ICommand ExecuteCommand { get; }

    public ContextMenuItemModel(ActionBase action, System.Action<ActionBase> onExecute)
    {
        Action = action;
        ExecuteCommand = new WpfRelayCommand(_ => onExecute(action));
    }
}

/// <summary>
/// 上下文右键菜单视图模型：竖向动作列表 + 顶栏上下文提示。
/// 点击条目通过 onExecute 回调把动作抛给宿主（App）执行并关闭菜单。
/// </summary>
public class ContextMenuViewModel : ObservableObject
{
    public ObservableCollection<ContextMenuItemModel> Items { get; }

   /// <summary>顶栏提示文字，如「开发 · code」或「默认」。</summary>
    public string Header { get; }

    public bool IsEmpty => Items.Count == 0;

    public ContextMenuViewModel(IEnumerable<ActionBase> actions, string header, System.Action<ActionBase> onExecute)
    {
        Header = header;
        Items = new ObservableCollection<ContextMenuItemModel>();
        foreach (var a in actions)
        {
            Items.Add(new ContextMenuItemModel(a, onExecute));
        }

        if (Items.Count > 0)
        {
            Items[0].IsSelected = true;
        }
    }

    public void MoveSelection(int delta)
    {
        if (Items.Count == 0) return;
        int cur = -1;
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].IsSelected) { cur = i; break; }
        }
        if (cur < 0) cur = 0;
        int next = (cur + delta + Items.Count) % Items.Count;
        Items[cur].IsSelected = false;
        Items[next].IsSelected = true;
    }

    public ContextMenuItemModel? Selected => System.Linq.Enumerable.FirstOrDefault(Items, i => i.IsSelected);
}
