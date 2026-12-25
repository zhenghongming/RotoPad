using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.Core.ViewModels;

/// <summary>
/// 示例动作库窗口的视图模型。
/// 提供分类列表、搜索过滤、目标分组选择，以及“添加”请求事件。
///
/// 置于 Core 程序集，使 WPF 标记编译的临时目标程序集能解析本类型
/// （临时程序集引用 Core 而非尚未生成的主程序集）。
/// </summary>
public class ActionTemplateGalleryViewModel : ObservableObject
{
   /// <summary>目标分组（示例库窗口底部下拉用）。</summary>
    public sealed record GroupTarget(string DisplayName, string? InternalName);

    private const string AllCategory = "全部";

    private string _selectedCategory = AllCategory;
    private string _searchText = string.Empty;
    private GroupTarget? _selectedTargetGroup;

   /// <summary>左侧分类（含“全部”）。</summary>
    public ObservableCollection<string> Categories { get; }

   /// <summary>过滤后的模板列表（右侧卡片绑定）。</summary>
    public ObservableCollection<BuiltinTemplate> Templates { get; }

   /// <summary>可供选择的目标分组（含“默认”）。</summary>
    public ObservableCollection<GroupTarget> TargetGroups { get; }

   /// <summary>当前选中的分类。</summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                RebuildTemplates();
            }
        }
    }

   /// <summary>搜索关键字（同时匹配名称与描述，忽略大小写）。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RebuildTemplates();
            }
        }
    }

   /// <summary>选中的目标分组（添加时写入动作.Group）。</summary>
    public GroupTarget? SelectedTargetGroup
    {
        get => _selectedTargetGroup;
        set => SetProperty(ref _selectedTargetGroup, value);
    }

   /// <summary>添加请求：参数 1=模板，参数 2=目标分组内部名（null=默认）。</summary>
    public event EventHandler<(BuiltinTemplate Template, string? TargetGroup)>? TemplateAddRequested;

    public ActionTemplateGalleryViewModel(IEnumerable<(string DisplayName, string? InternalName)> groups)
    {
        Categories = new ObservableCollection<string> { AllCategory };
        foreach (var c in BuiltinActionTemplates.All.Select(t => t.Category).Distinct())
        {
            Categories.Add(c);
        }

        Templates = new ObservableCollection<BuiltinTemplate>();

        TargetGroups = new ObservableCollection<GroupTarget>();
        foreach (var g in groups)
        {
            TargetGroups.Add(new GroupTarget(g.DisplayName, g.InternalName));
        }
        _selectedTargetGroup = TargetGroups.FirstOrDefault();

        RebuildTemplates();
    }

    private void RebuildTemplates()
    {
        Templates.Clear();
        var kw = _searchText.Trim();
        foreach (var t in BuiltinActionTemplates.All)
        {
            if (_selectedCategory != AllCategory && t.Category != _selectedCategory)
            {
                continue;
            }
            if (kw.Length > 0 &&
                t.Name.IndexOf(kw, System.StringComparison.OrdinalIgnoreCase) < 0 &&
                t.Description.IndexOf(kw, System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }
            Templates.Add(t);
        }
    }

   /// <summary>请求添加某个模板（由 UI 调用，最终触发 TemplateAddRequested 事件）。</summary>
    public void RequestAdd(BuiltinTemplate template)
    {
        TemplateAddRequested?.Invoke(this, (template, _selectedTargetGroup?.InternalName));
    }
}
