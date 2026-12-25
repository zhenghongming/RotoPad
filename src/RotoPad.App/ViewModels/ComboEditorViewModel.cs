using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.App.Infrastructure;
using RotoPad.Storage.Pages;
using System.Windows;
using RotoPad.App.Services;

namespace RotoPad.App.ViewModels;

/// <summary>编辑器左侧工具箱的一个分类分组。</summary>
public class ToolboxGroup
{
    public string Category { get; set; } = string.Empty;
    public ObservableCollection<ModuleMeta> Items { get; } = new();
}

/// <summary>步骤树节点（包装 Step，并维护与模型 Step.Children 的同步视图）。</summary>
public class StepNode : ObservableObject
{
    public Step Step { get; }

    public StepNode? Parent { get; set; }

    public ObservableCollection<StepNode> Children { get; } = new();

    public StepNode(Step step)
    {
        Step = step;
    }

    private bool _isExpanded;
    private bool _searchHit;
    private bool _dimmed;

    public string Module => Step.Module;

    public string Id => Step.Id;

    public string Display { get; set; } = string.Empty;

   /// <summary>折叠状态（绑定到 TreeViewItem.IsExpanded，TwoWay）。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

   /// <summary>搜索命中（显示高亮背景）。</summary>
    public bool SearchHit
    {
        get => _searchHit;
        set
        {
            if (_searchHit == value) return;
            _searchHit = value;
            OnPropertyChanged();
        }
    }

   /// <summary>搜索时未命中且子树也无命中：淡化显示。</summary>
    public bool Dimmed
    {
        get => _dimmed;
        set
        {
            if (_dimmed == value) return;
            _dimmed = value;
            OnPropertyChanged();
        }
    }

    public bool Enabled
    {
        get => Step.Enabled;
        set
        {
            if (Step.Enabled != value)
            {
                Step.Enabled = value;
                OnPropertyChanged();
            }
        }
    }

    public int DelayAfter
    {
        get => Step.DelayAfter;
        set
        {
            if (Step.DelayAfter != value)
            {
                Step.DelayAfter = value;
                OnPropertyChanged();
            }
        }
    }
}

/// <summary>属性面板里参数的一行（键/值），改动实时写回 Step.Params。</summary>
public class ParamRow : ObservableObject
{
    private string _key;
    private string _value;
    private readonly Action _onChanged;
    private readonly Func<string, bool>? _isLongKey;
    private readonly HashSet<string> _definedVars;
    private List<string>? _choices;
    private bool _isBool;
    private readonly ObservableCollection<VarRefChip> _refChips = new();

   /// <summary>参数友好名称（来自模块元信息 ParamSpec.Label，用作提示/悬停文案）。</summary>
    public string Label { get; } = string.Empty;

   /// <summary>填写提示 / 示例（来自 ParamSpec.Hint）；为空则不显示提示图标。</summary>
    public string Hint { get; } = string.Empty;

   /// <summary>是否有提示可展示（控制「?」提示图标可见性）。</summary>
    public bool HasHint => !string.IsNullOrWhiteSpace(Hint);

   /// <summary>该参数是否支持表达式引擎（控制「ƒ」函数列表按钮可见性）。</summary>
    public bool SupportsExpression { get; }

   /// <summary>参数名输入框的悬停说明（Label + key）。</summary>
    public string KeyTip => string.IsNullOrWhiteSpace(Label) ? $"参数名：{Key}" : $"{Label}（{Key}）";

   /// <summary>通用普通文本参数的值输入框悬停说明。</summary>
    public const string DefaultValueTip = "参数值（文本类参数支持 $= 表达式 / $$= 插值 / @变量）";

   /// <summary>
   /// 参数值输入框的悬停说明：普通文本参数提示 $= / $$= / @；
   /// C# 代码 / JSON 字段定义 / DLL 引用路径等参数给出对应说明，避免误以为要加 $= 前缀。
   /// </summary>
    public string ValueTip { get; } = DefaultValueTip;

    public string Key
    {
        get => _key;
        set
        {
            if (_key == value) return;
            _key = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLong));
            OnPropertyChanged(nameof(KeyTip));
            _onChanged();
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLong));
            RecomputeRefs();
            _onChanged();
        }
    }

   /// <summary>参数值中引用到的变量 chip 集合（蓝=已定义，红=悬空），实时跟随编辑。</summary>
    public ObservableCollection<VarRefChip> RefChips => _refChips;

   /// <summary>是否为长文本参数（多行 JSON / 脚本等）：由模块元信息的 Multiline 标记，或值本身含换行判断。</summary>
    public bool IsLong => (_isLongKey?.Invoke(_key) ?? false) || _value.Contains('\n') || _value.Contains('\r');

   /// <summary>枚举（下拉）参数的候选值：由模块元 Options 提供（非空即 IsChoice）。</summary>
    public IReadOnlyList<string>? Choices => _choices;

   /// <summary>是否为枚举型参数（Options 非空）——渲染为下拉框。</summary>
    public bool IsChoice => _choices is { Count: > 0 };

   /// <summary>是否为布尔参数（复选框）：由模块元 IsBool 标记。设置时同步刷新三种渲染可见性。</summary>
    public bool IsBool
    {
        get => _isBool;
        private set
        {
            if (_isBool == value) return;
            _isBool = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextBoxVisibility));
            OnPropertyChanged(nameof(ComboBoxVisibility));
            OnPropertyChanged(nameof(BoolBoxVisibility));
        }
    }

   /// <summary>布尔参数的值（true/false ↔ 字符串 "true"/"false"），与 Value 双向同步。</summary>
    public bool BoolValue
    {
        get => string.Equals(_value, "true", StringComparison.OrdinalIgnoreCase);
        set
        {
            var s = value ? "true" : "false";
            if (string.Equals(_value, s, StringComparison.OrdinalIgnoreCase)) return;
            _value = s;
            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(IsLong));
            RecomputeRefs();
            _onChanged();
        }
    }

   /// <summary>文本框可见性：非布尔且非枚举时显示（含长文本多行）。</summary>
    public Visibility TextBoxVisibility =>
        (!IsBool && !IsChoice) ? Visibility.Visible : Visibility.Collapsed;

   /// <summary>下拉框可见性：非布尔且枚举时显示。</summary>
    public Visibility ComboBoxVisibility =>
        (!IsBool && IsChoice) ? Visibility.Visible : Visibility.Collapsed;

   /// <summary>复选框可见性：布尔参数时显示。</summary>
    public Visibility BoolBoxVisibility => IsBool ? Visibility.Visible : Visibility.Collapsed;

    public ParamRow(string key, string value, Action onChanged, Func<string, bool>? isLongKey = null, HashSet<string>? definedVars = null, IReadOnlyList<string>? choices = null, bool isBool = false, string? hint = null, string? label = null, bool supportsExpression = false, string? valueTip = null)
    {
        _key = key;
        _value = value;
        _onChanged = onChanged;
        _isLongKey = isLongKey;
        _definedVars = definedVars ?? new HashSet<string>(StringComparer.Ordinal);
        if (choices is not null) _choices = choices.ToList();
        _isBool = isBool;
        Hint = hint ?? string.Empty;
        Label = label ?? string.Empty;
        SupportsExpression = supportsExpression;
        ValueTip = string.IsNullOrWhiteSpace(valueTip) ? DefaultValueTip : valueTip!;
        RecomputeRefs();
    }

   /// <summary>重新解析本行值引用到的变量，刷新 <see cref="RefChips"/>。</summary>
    public void RecomputeRefs()
    {
        _refChips.Clear();
        var refs = VariableUsageAnalyzer.ExtractReferences(_value, _definedVars);
        foreach (var (name, kind) in refs)
        {
            _refChips.Add(new VarRefChip(name, kind, _definedVars.Contains(name)));
        }
    }
}

/// <summary>
/// 组合动作可视化编辑器视图模型。
/// 三栏：工具箱（按分类）/ 步骤树（增删改、复制、上下移、嵌套容器）/ 属性面板（参数 + 变量）。
/// 支持“运行”用真实 ComboEngine 调试，及“保存”回写页面 JSON。
/// </summary>
public class ComboEditorViewModel : ObservableObject
{
    private readonly ActionPage _page;
    private readonly ComboAction _source;
    private readonly ComboAction _working;
    private readonly IModuleRegistry _registry;

    private readonly ObservableCollection<StepNode> _roots = new();
    private StepNode? _selectedNode;
    private ModuleMeta? _selectedMeta;
    private readonly ObservableCollection<ParamRow> _paramRows = new();
    private readonly ObservableCollection<Variable> _variables = new();
    private readonly ObservableCollection<ToolboxGroup> _toolbox = new();
    private readonly ObservableCollection<string> _runLog = new();
    private string _name = string.Empty;
    private bool _rebuildingParams;
    private bool _wasSaved;
    private Variable? _selectedVariable;

   // 未保存检测与「撤销删除」：打开时的签名 + 关闭时重算签名比较；删除步骤入栈，可撤销
    private string _baselineSignature = string.Empty;
    private readonly Stack<DeletedStepNode> _deletedNodes = new();

    private sealed record DeletedStepNode(StepNode? Parent, int Index, StepNode Node);

    private static readonly JsonSerializerOptions SignatureJson = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
   // 上移/下移过程中 TreeView 的 Remove+Insert 会触发临时选中变化事件，
   // 禁止它回写 SelectedNode（否则右侧属性会被临时节点覆盖且之后不回填）。
    private bool _reorderingTree;

   // 变量可视化
    private readonly HashSet<string> _definedVarNames = new(StringComparer.Ordinal);
    private readonly ObservableCollection<VarUsageItem> _usageItems = new();
    private readonly ObservableCollection<DanglingItem> _danglingItems = new();

    public event EventHandler? RequestClose;

   /// <summary>
   /// 保存动作页的落盘入口，返回是否写入成功。由宿主（App）注入，走统一的保存管线
   /// （自动备份、热键重注册、退出前等待、失败提示）；未注入时退化为直接写页面文件。
   /// 此前编辑器自建 PageRepository 落盘，绕过了上面这一切，且保存前就标记“已保存”。
   /// </summary>
    public Func<Task<bool>> PersistAsync { get; set; }

    /// <summary>保存失败并回滚源动作后调用，供宿主重新同步依赖动作字段的外部状态（如全局热键）。</summary>
    public Action? RolledBack { get; set; }

    public ComboEditorViewModel(ActionPage page, ComboAction source, IModuleRegistry registry)
    {
        _page = page;
        _source = source;
        _registry = registry;
        _working = DeepClone(source);
        PersistAsync = SavePageDirectlyAsync;

        _name = _working.Name;
        foreach (var v in _working.Variables)
        {
            _variables.Add(v);
        }

   // 变量表增删（含 DataGrid 末尾占位行自动新增/Delete 删除）时同步工作副本并刷新引用分析
        _variables.CollectionChanged += (_, _) => RebuildUsage();

        BuildTree();
        BuildToolbox();
        RebuildUsage();
        _baselineSignature = ComputeSignature();

        AddStepCommand = new WpfRelayCommand(p => AddStep(p as string));
        DeleteCommand = new WpfRelayCommand(_ => DeleteSelected(), _ => HasSelection);
        UndoDeleteCommand = new WpfRelayCommand(_ => UndoDelete(), _ => _deletedNodes.Count > 0);
        DuplicateCommand = new WpfRelayCommand(_ => DuplicateSelected(), _ => HasSelection);
        MoveUpCommand = new WpfRelayCommand(_ => MoveSelected(-1), _ => HasSelection);
        MoveDownCommand = new WpfRelayCommand(_ => MoveSelected(1), _ => HasSelection);
        AddParamCommand = new WpfRelayCommand(_ => AddParam(), _ => HasSelection);
        DeleteParamCommand = new WpfRelayCommand(p => DeleteParam((ParamRow)p!), _ => HasSelection);
        FillSuggestedParamsCommand = new WpfRelayCommand(_ => FillSuggestedParams(), _ => HasSelection);
        EditParamCommand = new WpfRelayCommand(p => EditParam((ParamRow)p!), _ => HasSelection);
        AddVariableCommand = new WpfRelayCommand(_ => AddVariable());
        DeleteVariableCommand = new WpfRelayCommand(p => DeleteVariable((Variable)p!));
        DeleteSelectedVariableCommand = new WpfRelayCommand(_ => DeleteSelectedVariable(), _ => SelectedVariable is not null);
        SaveCommand = new WpfRelayCommand(_ => _ = SaveAndCloseAsync());
        RunCommand = new WpfRelayCommand(_ => _ = RunAsync(), _ => !IsRunning);
        StopCommand = new WpfRelayCommand(_ => StopRun(), _ => IsRunning);
        CloseCommand = new WpfRelayCommand(_ => RequestClose?.Invoke(this, EventArgs.Empty));
        ExpandAllCommand = new WpfRelayCommand(_ => SetExpandedAll(true));
        CollapseAllCommand = new WpfRelayCommand(_ => SetExpandedAll(false));
        NextMatchCommand = new WpfRelayCommand(_ => GotoMatch(1), _ => HasMatches);
        PrevMatchCommand = new WpfRelayCommand(_ => GotoMatch(-1), _ => HasMatches);
        JumpToReferenceCommand = new WpfRelayCommand(p => SelectStepFromParam(p));
    }

   // ---------------- 属性 ----------------

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

   /// <summary>组合动作无默认图标回退：直接读写工作副本的 Icon 字段（空则无预览）。</summary>
    public string Icon
    {
        get => _working.Icon;
        set
        {
            if (_working.Icon == value) return;
            _working.Icon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectiveIconPath));
        }
    }

   /// <summary>实际用于显示预览的图标路径；为空时返回 null（预览隐藏）。</summary>
    public string? EffectiveIconPath => string.IsNullOrWhiteSpace(Icon) ? null : Icon;

    public ObservableCollection<StepNode> Roots => _roots;

   /// <summary>节点上移/下移重排期间为 true，窗口应忽略 TreeView 的临时选中变化。</summary>
    public bool IsReorderingTree => _reorderingTree;

    public StepNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_reorderingTree) return;   // 重排产生的临时选中事件不回写
            if (SetProperty(ref _selectedNode, value))
            {
                RefreshSelectedStepPanel();
            }
        }
    }

   /// <summary>
   /// 按当前 <see cref="_selectedNode"/> 重新加载右侧属性面板（模块元信息 + 参数行 + 命令可用态）。
   /// 抽取为独立方法——上移/下移后节点引用未变但必须强制重载，避免属性区残留临时节点内容。
   /// </summary>
    private void RefreshSelectedStepPanel()
    {
        _rebuildingParams = true;
        _paramRows.Clear();
        _selectedMeta = _selectedNode is null ? null : _registry.GetMeta(_selectedNode.Module);
        if (_selectedNode is not null)
        {
            foreach (var kv in _selectedNode.Step.Params)
            {
                var spec = _selectedMeta?.Params.FirstOrDefault(p => p.Key == kv.Key);
                _paramRows.Add(CreateParamRow(kv.Key, kv.Value, spec));
            }
        }

        OnPropertyChanged(nameof(SelectedMeta));
        OnPropertyChanged(nameof(HasSelection));
        _rebuildingParams = false;

   // 通知所有依赖 HasSelection 的 Command 重新评估 CanExecute
        DeleteCommand.RaiseCanExecuteChanged();
        DuplicateCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        AddParamCommand.RaiseCanExecuteChanged();
        DeleteParamCommand.RaiseCanExecuteChanged();
        FillSuggestedParamsCommand.RaiseCanExecuteChanged();
    }

    public ModuleMeta? SelectedMeta => _selectedMeta;

    public ObservableCollection<ParamRow> ParamRows => _paramRows;

    public ObservableCollection<Variable> Variables => _variables;

   /// <summary>变量类型下拉候选（供变量表模板列 ComboBox 使用，统一走主题控件样式）。</summary>
    public IReadOnlyList<VariableType> VariableTypes { get; } = Enum.GetValues<VariableType>();

   /// <summary>变量引用地图：每个已定义变量一行（名称/类型/引用次数/首处位置）。</summary>
    public ObservableCollection<VarUsageItem> UsageItems => _usageItems;

   /// <summary>悬空引用（引用了未定义变量的位置）。</summary>
    public ObservableCollection<DanglingItem> DanglingItems => _danglingItems;

   /// <summary>是否存在悬空引用（控制警告区可见）。</summary>
    public bool HasDangling => _danglingItems.Count > 0;

   /// <summary>变量表格当前选中项（双向绑定到 DataGrid.SelectedItem）。</summary>
    public Variable? SelectedVariable
    {
        get => _selectedVariable;
        set
        {
            if (SetProperty(ref _selectedVariable, value))
            {
                DeleteSelectedVariableCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ObservableCollection<ToolboxGroup> Toolbox => _toolbox;

    public ObservableCollection<string> RunLog => _runLog;

    public bool HasSelection => _selectedNode is not null;

    private string _searchText = string.Empty;

   /// <summary>步骤搜索关键字（实时高亮匹配并显示相关分支）。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplySearch();
            }
        }
    }

   // ---------------- 搜索匹配导航（增强）----------------

    private readonly List<StepNode> _matches = new();
    private int _matchCount;
    private int _matchIndex = -1;

   /// <summary>命中数量。</summary>
    public int MatchCount => _matchCount;

   /// <summary>当前命中序号（1 基；无命中时为 0）。</summary>
    public int CurrentMatch => _matchIndex + 1;

   /// <summary>是否存在命中（控制上一个/下一个按钮可用）。</summary>
    public bool HasMatches => _matchCount > 0;

   /// <summary>搜索状态文本：空=无；"无匹配"=有关键字但没命中；"x/N"=第 x 个 / 共 N 个。</summary>
    public string MatchStatus
    {
        get
        {
            if (_matchCount == 0)
                return string.IsNullOrWhiteSpace(_searchText) ? string.Empty : "无匹配";
            return $"{CurrentMatch}/{_matchCount}";
        }
    }

   /// <summary>是否成功保存（App 用于判断“新建但取消”时回滚）。</summary>
    public bool WasSaved => _wasSaved;

   /// <summary>
   /// 工作副本相对打开时是否有改动（名称、图标、热键、变量表、步骤树）。
   /// 窗口关闭时据此提示「有未保存的修改」，不再静默丢弃。
   /// </summary>
    public bool HasUnsavedChanges => !string.Equals(_baselineSignature, ComputeSignature(), StringComparison.Ordinal);

   /// <summary>
   /// 删除含子步骤的容器前的确认（由窗口注入，带窗口自己的所有者与置顶层级）；
   /// 参数为被删节点与将一并移除的子步骤数，返回 true 表示确认删除。未注入时直接删除。
   /// </summary>
    public Func<StepNode, int, bool> ConfirmContainerDelete { get; set; } = (_, _) => true;

    private string ComputeSignature()
    {
   // 把当前正在编辑的参数行刷进步骤再算（参数编辑实时同步，这里兜底未失焦的输入）
        SyncParams();
        return JsonSerializer.Serialize(new
        {
            Name = _name,
            _working.Icon,
            _working.Hotkey,
            Variables = _variables.ToList(),
            _working.Steps
        }, SignatureJson);
    }

   /// <summary>递归统计节点自身及其全部后代的数量。</summary>
    private static int CountSubtree(StepNode node)
    {
        int n = 1;
        foreach (var c in node.Children)
        {
            n += CountSubtree(c);
        }

        return n;
    }

   // ---------------- 命令 ----------------

    public WpfRelayCommand AddStepCommand { get; }
    public WpfRelayCommand DeleteCommand { get; }
    public WpfRelayCommand UndoDeleteCommand { get; }
    public WpfRelayCommand DuplicateCommand { get; }
    public WpfRelayCommand MoveUpCommand { get; }
    public WpfRelayCommand MoveDownCommand { get; }
    public WpfRelayCommand AddParamCommand { get; }
    public WpfRelayCommand DeleteParamCommand { get; }
    public WpfRelayCommand FillSuggestedParamsCommand { get; }
    public WpfRelayCommand EditParamCommand { get; }
    public WpfRelayCommand AddVariableCommand { get; }
    public WpfRelayCommand DeleteVariableCommand { get; }
    public WpfRelayCommand DeleteSelectedVariableCommand { get; }
    public WpfRelayCommand SaveCommand { get; }
    public WpfRelayCommand RunCommand { get; }
    public WpfRelayCommand StopCommand { get; }
    public WpfRelayCommand CloseCommand { get; }
    public WpfRelayCommand ExpandAllCommand { get; }
    public WpfRelayCommand CollapseAllCommand { get; }
    public WpfRelayCommand NextMatchCommand { get; }
    public WpfRelayCommand PrevMatchCommand { get; }
    public WpfRelayCommand JumpToReferenceCommand { get; }

   // ---------------- 树构建 / 工具箱 ----------------

    private void BuildTree()
    {
        _roots.Clear();
        foreach (var s in _working.Steps)
        {
            _roots.Add(Wrap(s, null));
        }
    }

    private StepNode Wrap(Step step, StepNode? parent)
    {
        var node = new StepNode(step) { Parent = parent, Display = MetaName(step.Module) };
        foreach (var c in step.Children)
        {
            node.Children.Add(Wrap(c, node));
        }

        return node;
    }

    private void BuildToolbox()
    {
        var groups = _registry.All
            .GroupBy(m => m.Category)
            .OrderBy(g => g.Key);

        foreach (var g in groups)
        {
            var tg = new ToolboxGroup { Category = g.Key };
            foreach (var m in g.OrderBy(m => m.DisplayName))
            {
                tg.Items.Add(m);
            }

            _toolbox.Add(tg);
        }
    }

    private string MetaName(string type) => _registry.GetMeta(type)?.DisplayName ?? type;

    private bool IsContainer(string type) => _registry.GetMeta(type)?.IsContainer ?? false;

   // ---------------- 步骤增删改 ----------------

   /// <summary>返回某父节点对应的（模型列表, 视图列表）对；parentNode 为 null 表示根。</summary>
    private (List<Step> Model, ObservableCollection<StepNode> View) ChildrenOf(StepNode? parentNode)
        => parentNode is null
            ? (_working.Steps, _roots)
            : (parentNode.Step.Children, parentNode.Children);

    private void AddStep(string? type)
    {
        if (string.IsNullOrEmpty(type)) return;

        StepNode? parentNode;
        int index;
        if (_selectedNode is null)
        {
            parentNode = null;
            index = _working.Steps.Count;
        }
        else if (IsContainer(_selectedNode.Module))
        {
            parentNode = _selectedNode;
            index = _selectedNode.Step.Children.Count;
        }
        else
        {
            parentNode = _selectedNode.Parent;
            var (model, _) = ChildrenOf(parentNode);
            index = model.IndexOf(_selectedNode.Step) + 1;
        }

   // 「否则」必须归「如果」所有。用户在工具箱里点「否则」时，
   // 若恰好没选中「如果」容器（例如选中了「获取选中文本」或什么都没选），旧实现会把它加成顶层步骤，
   // 引擎只认 If.Children 里的 Else → 否则分支永远不执行（Toast 不弹）。
   // 这里统一：找当前选中的 If / 选中步骤前面的那个 If / 最后一个 If，把 Else 插进它的 Children 末尾。
        if (string.Equals(type, "Else", StringComparison.Ordinal)
            && !string.Equals(_selectedNode?.Module, "If", StringComparison.Ordinal))
        {
            var targetIf = FindOwningIfForElse();
            if (targetIf is not null)
            {
                AddChildStep(targetIf, type);
                return;
            }
        }

        var (modelList, viewList) = ChildrenOf(parentNode);
        var step = new Step { Module = type };
        modelList.Insert(index, step);
        var node = new StepNode(step) { Parent = parentNode, Display = MetaName(type) };
        viewList.Insert(index, node);
        SelectedNode = node;
        RebuildUsage();
    }

   /// <summary>为新建的「否则」找一个归属的「如果」节点。</summary>
    private StepNode? FindOwningIfForElse()
    {
        var roots = _roots;
        if (_selectedNode is null)
        {
            return roots.LastOrDefault(n => n.Module == "If");
        }

        if (string.Equals(_selectedNode.Module, "If", StringComparison.Ordinal))
        {
            return _selectedNode;
        }

   // 选中步骤的兄弟里，找它前面最近的一个 If
        var siblings = _selectedNode.Parent is null ? roots : _selectedNode.Parent.Children;
        int idx = siblings.IndexOf(_selectedNode);
        for (int i = idx - 1; i >= 0; i--)
        {
            if (string.Equals(siblings[i].Module, "If", StringComparison.Ordinal))
            {
                return siblings[i];
            }
        }

        return roots.LastOrDefault(n => n.Module == "If");
    }

   /// <summary>把一个步骤作为子节点加到指定容器末尾，并选中它。</summary>
    private void AddChildStep(StepNode parent, string type)
    {
        var (model, view) = ChildrenOf(parent);
        var step = new Step { Module = type };
        model.Add(step);
        var node = new StepNode(step) { Parent = parent, Display = MetaName(type) };
        view.Add(node);
        SelectedNode = node;
        RebuildUsage();
    }

    private void DeleteSelected()
    {
        var node = _selectedNode;
        if (node is null) return;

   // 删除带子步骤的容器前先确认（子步骤会一并移除）；单步骤直接删，删错可撤销
        int descendants = CountSubtree(node) - 1;
        if (descendants > 0 && !ConfirmContainerDelete(node, descendants))
        {
            return;
        }

        var parentNode = node.Parent;
        var (model, view) = ChildrenOf(parentNode);
        int idx = model.IndexOf(node.Step);
        if (idx < 0) return;
        model.RemoveAt(idx);
        view.RemoveAt(idx);

   // 记下被删的子树，可用「撤销删除」（Ctrl+Z）放回原位
        _deletedNodes.Push(new DeletedStepNode(parentNode, idx, node));
        UndoDeleteCommand.RaiseCanExecuteChanged();

   // 删除后自动选中相邻项（优先同位置，否则末尾），避免"空选"导致按钮全禁用
        if (view.Count > 0)
        {
            int selectIdx = Math.Min(idx, view.Count - 1);
            SelectedNode = view[selectIdx];
        }
        else if (parentNode is not null)
        {
   // 容器的最后一个子步骤被删光：选中父容器本身。此前这里置 null，而步骤树的视觉高亮仍停在
   // 已高亮的父节点上，VM 与视图选中不同步（属性区空白，再点父节点也不触发 SelectedItemChanged）。
            SelectedNode = parentNode;
        }
        else
        {
            SelectedNode = null;
        }

        RebuildUsage();
    }

   /// <summary>撤销最近一次删除：把被删步骤（连同其子步骤）放回原父级的原位置并选中。返回是否做了撤销。</summary>
    public bool UndoDelete()
    {
        if (_deletedNodes.Count == 0)
        {
            return false;
        }

        var deleted = _deletedNodes.Pop();
        var parentNode = deleted.Parent;
        var (model, view) = ChildrenOf(parentNode);
        int idx = Math.Clamp(deleted.Index, 0, model.Count);
        model.Insert(idx, deleted.Node.Step);
        view.Insert(idx, deleted.Node);
        deleted.Node.Parent = parentNode;
        if (parentNode is not null)
        {
            parentNode.IsExpanded = true;
        }

        SelectedNode = deleted.Node;
        RebuildUsage();
        UndoDeleteCommand.RaiseCanExecuteChanged();
        return true;
    }

    private void DuplicateSelected()
    {
        if (_selectedNode is null) return;
        var parentNode = _selectedNode.Parent;
        var (model, view) = ChildrenOf(parentNode);
        int idx = model.IndexOf(_selectedNode.Step);
        if (idx < 0) return;
        var clone = DeepClone(_selectedNode.Step);
        model.Insert(idx + 1, clone);
        var node = new StepNode(clone) { Parent = parentNode, Display = MetaName(clone.Module) };
        view.Insert(idx + 1, node);
        SelectedNode = node;
        RebuildUsage();
    }

   /// <summary>该步骤类型是否支持子步骤（容器：分组/如果/否则/遍历/循环）。</summary>
    public bool IsContainerStep(StepNode node) => IsContainer(node.Module);

   /// <summary>上移/下移选中步骤（同父级内），delta=-1 上移、+1 下移。</summary>
    public bool MoveSelected(int delta)
    {
        if (_selectedNode is null) return false;
        var node = _selectedNode;
        var (model, _) = ChildrenOf(node.Parent);
        int idx = model.IndexOf(node.Step);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= model.Count) return false;

   // MoveStep 的 insertIndex 按“删除前”的列表下标理解：目标在下方时需 +1
        int insertIndex = target > idx ? target + 1 : target;
        return MoveStep(node, node.Parent, insertIndex);
    }

   /// <summary>
   /// Ctrl+→「移入上一步骤的子项」——选中节点成为同级上一步骤的最后一个子步骤。
   /// 仅当上一步骤是容器（支持子步骤）时允许；「否则」只能移入「如果」。
   /// </summary>
    public bool TryIndentSelected(out string? reason)
    {
        reason = null;
        var node = _selectedNode;
        if (node is null)
        {
            reason = "请先选中步骤";
            return false;
        }

        var siblings = node.Parent is null ? _roots : node.Parent.Children;
        int idx = siblings.IndexOf(node);
        if (idx <= 0)
        {
            reason = "已是同级第一个步骤，没有可移入的上一步骤";
            return false;
        }

        var prev = siblings[idx - 1];
        if (!IsContainer(prev.Module))
        {
            reason = $"上一步骤「{MetaName(prev.Module)}」不支持子步骤，无法移入";
            return false;
        }

        if (string.Equals(node.Module, "Else", StringComparison.Ordinal)
            && !string.Equals(prev.Module, "If", StringComparison.Ordinal))
        {
            reason = "「否则」只能移入「如果」步骤";
            return false;
        }

        if (!MoveStep(node, prev, prev.Children.Count))
        {
            reason = "无法移入该步骤";
            return false;
        }

        prev.IsExpanded = true;
        return true;
    }

   /// <summary>
   /// Ctrl+←「移出到上一级」——选中节点从父容器中移出，成为父容器之后的同级步骤。
   /// 已在顶层或为「否则」（必须留在「如果」内）时不允许。
   /// </summary>
    public bool TryOutdentSelected(out string? reason)
    {
        reason = null;
        var node = _selectedNode;
        if (node is null)
        {
            reason = "请先选中步骤";
            return false;
        }

        if (node.Parent is null)
        {
            reason = "已在顶层，无法再移出";
            return false;
        }

        if (string.Equals(node.Module, "Else", StringComparison.Ordinal))
        {
            reason = "「否则」必须留在「如果」内，不能移出";
            return false;
        }

        var parent = node.Parent;
        var grand = parent.Parent;
        var (grandModel, _) = ChildrenOf(grand);
        int parentIdx = grandModel.IndexOf(parent.Step);
        if (parentIdx < 0)
        {
            reason = "无法移出";
            return false;
        }

   // 插到父容器之后（grandModel 不含 node，所以用 parentIdx+1 作为删除前下标）
        if (!MoveStep(node, grand, parentIdx + 1))
        {
            reason = "无法移出";
            return false;
        }

        return true;
    }

   /// <summary>拖拽/键盘移动前的合法性检查（不改动数据）。</summary>
    public bool CanMoveStep(StepNode node, StepNode? newParent, int insertIndex)
        => TryNormalizeStepMove(node, newParent, insertIndex, out _, out _);

   /// <summary>
   /// 把 <paramref name="node"/> 移动到 <paramref name="newParent"/>（null=顶层）的第
   /// <paramref name="insertIndex"/> 位（按“移出旧位置前”的目标列表下标理解；同列表下移会自动修正）。
   /// 同一份方法同时服务上移/下移、Ctrl+←/→ 移入移出、鼠标拖拽，保证三套操作行为一致且选中/属性同步。
   /// </summary>
    public bool MoveStep(StepNode node, StepNode? newParent, int insertIndex)
    {
        if (!TryNormalizeStepMove(node, newParent, insertIndex, out var targetParent, out int targetIndex))
        {
            return false;
        }

        var oldParent = node.Parent;
        var (oldModel, oldView) = ChildrenOf(oldParent);
        int oldIdx = oldModel.IndexOf(node.Step);
        if (oldIdx < 0) return false;
        var (newModel, newView) = ChildrenOf(targetParent);

        _reorderingTree = true;
        try
        {
   // 先从原位置移除（Step 对象携带其 Children，容器子树随节点整体移动）
            oldModel.RemoveAt(oldIdx);
            oldView.RemoveAt(oldIdx);
            node.Parent = targetParent;

   // 同列表时 targetIndex 已按删除后的位置修正；跨列表时为目标列表插入点
            newModel.Insert(targetIndex, node.Step);
            newView.Insert(targetIndex, node);
        }
        finally
        {
            _reorderingTree = false;
        }

   // 展开新父级及祖先，确保移动后的节点可见
        for (var p = targetParent; p is not null; p = p.Parent)
        {
            p.IsExpanded = true;
        }

   // 保持选中同一节点并强制重载右侧属性面板（防止 TreeView 临时选中事件造成错位）
        _selectedNode = node;
        RefreshSelectedStepPanel();
        OnPropertyChanged(nameof(SelectedNode));
        OnPropertyChanged(nameof(Roots));
        RebuildUsage();
        return true;
    }

   /// <summary>
   /// 校验并归一化一次移动：返回最终父节点与“移除节点之后”的插入下标。
   /// 规则：目标父级必须为 null 或容器；不能移入自身/子孙；「否则」只能位于「如果」内；原地不动视为无效。
   /// </summary>
    private bool TryNormalizeStepMove(StepNode node, StepNode? newParent, int insertIndex,
        out StepNode? normalizedParent, out int normalizedIndex)
    {
        normalizedParent = newParent;
        normalizedIndex = 0;

        var oldParent = node.Parent;
        var (oldModel, _) = ChildrenOf(oldParent);
        int oldIdx = oldModel.IndexOf(node.Step);
        if (oldIdx < 0) return false;

        if (newParent is not null)
        {
            if (!ReferenceEquals(newParent, oldParent) && !IsContainer(newParent.Module))
            {
                return false;
            }

   // 不能把步骤拖入自身或其子孙（会形成环）
            for (var p = newParent; p is not null; p = p.Parent)
            {
                if (ReferenceEquals(p, node)) return false;
            }
        }

        if (string.Equals(node.Module, "Else", StringComparison.Ordinal)
            && !string.Equals(newParent?.Module, "If", StringComparison.Ordinal))
        {
            return false;
        }

        var (newModel, _) = ChildrenOf(newParent);
        int idx = Math.Max(0, Math.Min(insertIndex, newModel.Count));

        if (ReferenceEquals(newParent, oldParent))
        {
   // 原地：插到自己前面/后面均视为无变化
            if (idx == oldIdx || idx == oldIdx + 1) return false;
            if (idx > oldIdx) idx--;
            if (idx == oldIdx) return false;
        }

        normalizedIndex = idx;
        return true;
    }

   // ---------------- 折叠 / 搜索 ----------------

   /// <summary>递归遍历整棵步骤树（含根与所有后代）。</summary>
    private IEnumerable<StepNode> AllNodes()
    {
        foreach (var r in _roots)
        {
            yield return r;
            foreach (var d in Descendants(r))
            {
                yield return d;
            }
        }
    }

    private static IEnumerable<StepNode> Descendants(StepNode node)
    {
        foreach (var c in node.Children)
        {
            yield return c;
            foreach (var d in Descendants(c))
            {
                yield return d;
            }
        }
    }

   /// <summary>全部展开 / 全部折叠（清空搜索高亮）。</summary>
    private void SetExpandedAll(bool expanded)
    {
        foreach (var n in AllNodes())
        {
            n.IsExpanded = expanded;
            n.SearchHit = false;
            n.Dimmed = false;
        }

   // 全部折叠时顺带清空搜索关键字
        if (!expanded)
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
        }
    }

   /// <summary>
   /// 应用步骤搜索：高亮命中节点、展开相关分支、淡化无关节点，并收集命中用于导航。
   /// 搜索为空时恢复（清除高亮/淡化，并折叠整棵树以恢复紧凑视图）。
   /// 匹配范围（增强）：步骤显示名 / 模块类型 / 参数键 / 参数值（含 $=Vars[...]、{变量} 引用）。
   /// </summary>
    private void ApplySearch()
    {
        var q = (_searchText ?? string.Empty).Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            foreach (var n in AllNodes())
            {
                n.SearchHit = false;
                n.Dimmed = false;
                n.IsExpanded = false;
            }

            _matches.Clear();
            _matchCount = 0;
            _matchIndex = -1;
            RaiseMatchProps();
            return;
        }

   // 1) 标记直接命中的节点（显示名 / 模块类型 / 参数键 / 参数值）
        foreach (var n in AllNodes())
        {
            n.SearchHit = NodeMatches(n, q);
        }

   // 2) 展开相关分支（命中或子树含命中），并淡化无关节点
        foreach (var n in AllNodes())
        {
            bool relevant = SubtreeHasHit(n);
            n.IsExpanded = relevant;
            n.Dimmed = !relevant;
        }

   // 3) 收集命中，供“上一个/下一个”导航
        _matches.Clear();
        foreach (var n in AllNodes())
        {
            if (n.SearchHit) _matches.Add(n);
        }

        _matchCount = _matches.Count;
        _matchIndex = -1;
        RaiseMatchProps();
    }

   /// <summary>判断某步骤节点是否命中搜索关键字（名称/类型/参数内容，大小写不敏感）。</summary>
    private static bool NodeMatches(StepNode n, string q)
    {
        if (n.Display.ToLowerInvariant().Contains(q)) return true;
        if (n.Module.ToLowerInvariant().Contains(q)) return true;
        foreach (var kv in n.Step.Params)
        {
            if (kv.Key.ToLowerInvariant().Contains(q)) return true;
            if ((kv.Value ?? string.Empty).ToLowerInvariant().Contains(q)) return true;
        }

        return false;
    }

    private static bool SubtreeHasHit(StepNode node)
    {
        if (node.SearchHit) return true;
        foreach (var c in node.Children)
        {
            if (SubtreeHasHit(c)) return true;
        }

        return false;
    }

   /// <summary>上一个/下一个匹配跳转：展开命中节点的祖先路径并选中，同步更新状态文本。</summary>
    private void GotoMatch(int delta)
    {
        if (_matchCount == 0) return;
        int start = _matchIndex < 0 ? 0 : _matchIndex;
        _matchIndex = (start + delta + _matchCount) % _matchCount;
        var node = _matches[_matchIndex];

   // 保证命中节点的所有祖先分支展开（用户手动收起后也能跳到）
        var p = node.Parent;
        while (p is not null)
        {
            p.IsExpanded = true;
            p = p.Parent;
        }

        SelectedNode = node;
        RaiseMatchProps();
    }

    private void RaiseMatchProps()
    {
        OnPropertyChanged(nameof(MatchCount));
        OnPropertyChanged(nameof(CurrentMatch));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(MatchStatus));
        NextMatchCommand.RaiseCanExecuteChanged();
        PrevMatchCommand.RaiseCanExecuteChanged();
    }

   // ---------------- 参数行 ----------------

   /// <summary>判断某参数键是否对应“长文本”模块参数（多行 JSON / 脚本等）。</summary>
    private bool IsLongKey(string key)
    {
        if (_selectedMeta is null) return false;
        var spec = _selectedMeta.Params.FirstOrDefault(p => p.Key == key);
        return spec?.Multiline ?? false;
    }

   /// <summary>
   /// 参数的语言标记：<c>"csharp"</c> 时「展开编辑」用带语法高亮的代码编辑器，
   /// 其它（含空）用普通多行文本框。
   /// </summary>
    private string LanguageOf(string key)
    {
        if (_selectedMeta is null) return string.Empty;
        var spec = _selectedMeta.Params.FirstOrDefault(p => p.Key == key);
        return spec?.Language ?? string.Empty;
    }

    private void SyncParams()
    {
        if (_rebuildingParams || _selectedNode is null) return;
        var dict = _selectedNode.Step.Params;
        dict.Clear();
        foreach (var r in _paramRows)
        {
            if (!string.IsNullOrWhiteSpace(r.Key))
            {
                dict[r.Key] = r.Value;
            }
        }

        RebuildUsage();
    }

    private void AddParam()
    {
        if (_selectedNode is null) return;
        int i = 1;
        string key = "新参数";
        while (_paramRows.Any(r => r.Key == key))
        {
            key = "新参数" + i++;
        }

        _paramRows.Add(new ParamRow(key, string.Empty, SyncParams, IsLongKey, _definedVarNames,
            hint: null, label: null, supportsExpression: true));
        SyncParams();
    }

   /// <summary>
   /// 构造参数行：带上模块元信息里的 Label/Hint，并判断该参数是否可填表达式引擎函数。
   /// 枚举/布尔参数在界面上走下拉/复选，C# 代码、JSON 定义、脚本/引用路径等不按表达式解析，不显示函数按钮。
   /// </summary>
    private ParamRow CreateParamRow(string key, string value, ParamSpec? spec)
    {
        return new ParamRow(
            key, value, SyncParams, IsLongKey, _definedVarNames,
            spec?.Options, spec?.IsBool ?? false,
            spec?.Hint, spec?.Label,
            SupportsExpressionFor(key, spec, _selectedNode?.Module),
            BuildValueTip(key, spec));
    }

   /// <summary>
   /// 按参数类型生成值输入框悬停说明——代码类参数明确提示「直接填写、不需要 $= 前缀」，
   /// 与普通文本参数的通用提示区分开。
   /// </summary>
    private static string BuildValueTip(string key, ParamSpec? spec)
    {
        if (string.Equals(spec?.Language, "csharp", StringComparison.OrdinalIgnoreCase)
            || key is "script" or "expr")
        {
            return "直接填写 C# 代码（不需要 $= / $$= 前缀）；变量请用 Vars[\"名称\"] 读写，表达式的求值结果即返回值";
        }

        if (string.Equals(key, "fields", StringComparison.OrdinalIgnoreCase))
        {
            return "直接填写 JSON 数组（字段定义，不需要 $= 前缀）";
        }

        if (string.Equals(key, "references", StringComparison.OrdinalIgnoreCase))
        {
            return "每行或分号分隔一个 DLL 路径（支持绝对路径或相对 exe 目录的路径）";
        }

        return ParamRow.DefaultValueTip;
    }

   /// <summary>该参数是否支持 `$=` 表达式 / 表达式引擎函数列表。</summary>
    private static bool SupportsExpressionFor(string key, ParamSpec? spec, string? module = null)
    {
        if (spec is null)
        {
            return true; // 用户手动添加的自定义参数：默认按普通文本走 ValueResolver，可填表达式
        }

   // 发送按键的按键序列是 SendKeys 语法（^ + % 与花括号），不是表达式，不显示「ƒ」函数列表按钮
        if (string.Equals(module, "SendKeys", StringComparison.OrdinalIgnoreCase)
            && string.Equals(key, "text", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (spec.IsBool || spec.Options is { Count: > 0 })
        {
            return false;
        }

        if (string.Equals(spec.Language, "csharp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return key switch
        {
            "references" or "fields" or "script" or "expr" => false,
            _ => true
        };
    }

    private void DeleteParam(ParamRow row)
    {
        if (_selectedNode is null) return;
        _paramRows.Remove(row);
        SyncParams();
    }

   /// <summary>打开大文本编辑对话框编辑某个参数值（用于多行 JSON / 脚本等）。</summary>
    private void EditParam(ParamRow row)
    {
        if (row is null || _selectedNode is null) return;
        var owner = System.Windows.Application.Current?.Windows
            .OfType<Views.ComboEditorWindow>().FirstOrDefault();

   // C# 脚本参数用带行号与语法高亮的代码编辑器，其它长文本仍用普通多行框
        bool csharp = string.Equals(LanguageOf(row.Key), "csharp", StringComparison.OrdinalIgnoreCase);
        if (csharp)
        {
            var code = new Views.CSharpEditorWindow(row.Key, row.Value) { Owner = owner };
            if (code.ShowDialog() == true)
            {
                row.Value = code.ResultText;
            }

            return;
        }

        var dlg = new Views.BigTextEditorWindow(row.Key, row.Value) { Owner = owner };
        if (dlg.ShowDialog() == true)
        {
            row.Value = dlg.ResultText;
        }
    }

    private void FillSuggestedParams()
    {
        if (_selectedNode is null || _selectedMeta is null) return;
        foreach (var spec in _selectedMeta.Params)
        {
            if (_paramRows.Any(r => r.Key == spec.Key)) continue;
            _paramRows.Add(CreateParamRow(spec.Key, spec.Default ?? string.Empty, spec));
        }

        SyncParams();
    }

   // ---------------- 变量 ----------------

    private void AddVariable()
    {
        _variables.Add(new Variable { Name = "var" + (_variables.Count + 1), Type = VariableType.Text });
    }

    private void DeleteVariable(Variable v)
    {
        _variables.Remove(v);
    }

    private void DeleteSelectedVariable()
    {
        if (_selectedVariable is not null)
        {
            _variables.Remove(_selectedVariable);
            SelectedVariable = null;
        }
    }

   /// <summary>
   /// 把变量表当前内容（含 DataGrid 单元格刚编辑完的名称/类型/默认值）同步到工作副本并重建引用分析。
   /// 修复：此前只在保存时 <c>_working.Variables = _variables.ToList()</c>，编辑器中新增/改名变量后
   /// 引用分析仍按旧列表判断 → 参数 chip 一直红色「引用了未定义变量」且引用地图不计数。
   /// </summary>
    public void RefreshVariablesFromEditor() => RebuildUsage();

   /// <summary>把界面变量表写回工作副本（保持名称/类型/默认值最新；供分析、试运行与保存共用）。</summary>
    private void SyncVariablesToWorking()
    {
        _working.Variables = _variables.Where(v => v is not null).ToList();
    }

   // ---------------- 变量可视化----------------

   /// <summary>
   /// 重建变量使用情况：同步已定义变量名集合、刷新引用地图与悬空列表、刷新当前参数行 chip。
   /// 在变量增删、参数值变化、步骤结构变化后调用。
   /// </summary>
    private void RebuildUsage()
    {
        SyncVariablesToWorking();
        _definedVarNames.Clear();
        foreach (var name in VariableUsageAnalyzer.CollectAvailableNames(_working))
        {
            _definedVarNames.Add(name);
        }

        var report = VariableUsageAnalyzer.Build(_working);

        var ordered = _variables
            .Select(v =>
            {
                report.DefinedRefs.TryGetValue(v.Name, out var refs);
                return new VarUsageItem(v, VariableTypeLabel(v.Type), refs ?? new List<RawVariableRef>());
            })
            .OrderBy(i => i.IsUnused)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _usageItems.Clear();
        foreach (var i in ordered) _usageItems.Add(i);

        _danglingItems.Clear();
        foreach (var d in report.Dangling)
        {
            _danglingItems.Add(new DanglingItem(d.VariableName, MetaName(d.ModuleType), d.ParamKey, d.Step));
        }

        OnPropertyChanged(nameof(HasDangling));
        RefreshParamChips();
    }

   /// <summary>刷新当前属性面板所有参数行的变量引用 chip（变量表变化后同步定义状态）。</summary>
    private void RefreshParamChips()
    {
        foreach (var r in _paramRows) r.RecomputeRefs();
    }

    private static string VariableTypeLabel(VariableType t) => t switch
    {
        VariableType.Text => "文本",
        VariableType.Number => "数字",
        VariableType.Integer => "整数",
        VariableType.Boolean => "布尔",
        VariableType.DateTime => "日期时间",
        VariableType.List => "列表",
        VariableType.Dictionary => "字典",
        VariableType.Dynamic => "动态",
        VariableType.Image => "图像",
        _ => t.ToString()
    };

    private void SelectStepFromParam(object? param)
    {
        if (param is Step step) SelectStep(step);
    }

   /// <summary>展开并选中引用所在的步骤（从引用地图/悬空警告跳转）。</summary>
    private void SelectStep(Step step)
    {
        foreach (var n in AllNodes())
        {
            if (ReferenceEquals(n.Step, step))
            {
                var p = n.Parent;
                while (p is not null)
                {
                    p.IsExpanded = true;
                    p = p.Parent;
                }

                SelectedNode = n;
                return;
            }
        }
    }

   // ---------------- 运行 / 保存 ----------------

   // 正在调试运行的编辑器 VM：试运行不经过 ActionLauncher，「紧急停止」要在这里一并取消
    private static readonly List<ComboEditorViewModel> _runningVms = new();
    private static readonly object _runningSync = new();

    private CancellationTokenSource? _runCts;
    private bool _isRunning;
   /// <summary>本 VM 创建时所在线程的调度器（运行日志绑定在界面上，追加必须回到这个线程）。</summary>
    private readonly System.Windows.Threading.Dispatcher? _dispatcher = System.Windows.Application.Current?.Dispatcher;

   /// <summary>调试运行是否进行中。运行期间「运行」按钮禁用：两次运行会共用同一份日志与引擎追踪输出。</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RunCommand.RaiseCanExecuteChanged();
                StopCommand.RaiseCanExecuteChanged();
            }
        }
    }

   /// <summary>取消所有编辑器里的调试运行（「紧急停止」时由 App 调用），返回被取消的数量。</summary>
    public static int CancelAllRuns()
    {
        CancellationTokenSource[] targets;
        lock (_runningSync)
        {
            targets = _runningVms.Select(vm => vm._runCts).Where(c => c is not null).Select(c => c!).ToArray();
        }

        foreach (var cts in targets)
        {
            cts.Cancel();
        }

        return targets.Length;
    }

   /// <summary>编辑器关闭时取消调试运行：否则写错的死循环会一直跑到进程退出。</summary>
    public void CancelRun() => _runCts?.Cancel();

   /// <summary>
   /// 停止调试运行。组合动作在下一个取消检查点（每一步入口、每一轮循环、Delay）停下，
   /// 正在等待的脚本子进程被结束。
   /// </summary>
    private void StopRun()
    {
        if (_runCts is null)
        {
            return;
        }

        AddRunLog("正在停止…");
        _runCts.Cancel();
    }

   /// <summary>
   /// 往运行日志追加一行。引擎在 await 之后可能从线程池线程回调（等待脚本子进程等），
   /// 而 RunLog 绑定在界面上，跨线程直接 Add 会抛异常。
   /// </summary>
    private void AddRunLog(string line)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _runLog.Add(line);
            return;
        }

        try
        {
            dispatcher.Invoke(() => _runLog.Add(line));
        }
        catch
        {
            // 程序正在退出、调度器已关闭：日志写不进去不影响运行本身
        }
    }

    public async Task RunAsync()
    {
        if (IsRunning)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _runCts = cts;
        IsRunning = true;
        lock (_runningSync)
        {
            _runningVms.Add(this);
        }

        RunLog.Clear();
        AddRunLog("开始运行（调试）…");
   // 试运行前同步变量表，避免刚在变量表里改完名称/默认值仍按旧变量运行
        SyncVariablesToWorking();

   // 运行期间让编辑器**保持置顶**。
   // 回退到 Ctrl+C 时程序必须把前台切给目标窗口，编辑器一失去激活就会释放置顶、被盖住，
   // 看起来就是“点运行后编辑器隐藏了一下”。置顶住就只会在目标窗口跑完后原地还在。
        var editorWindow = FindEditorWindow();
        if (editorWindow is not null)
        {
            try
            {
                editorWindow.Topmost = true;
            }
            catch
            {
   // 个别状态（已关闭/最小化）下设置失败，不影响运行
            }
        }

        using var traceScope = EngineTrace.PushScope(AddRunLog);
        try
        {
            var engine = new ComboEngine(_registry);
            var clone = DeepClone(_working);

   // 编辑器**不指定**目标窗口（传 0），让「获取选中文本」按顺序自己试：
   //   ① 当前前台（含本程序 —— 在编辑器里选中文字再运行，就是这种情况，旧版正是这样“能用”）
   //   ② 记忆里的外部前台窗口（在浏览器/记事本中选中后再运行）
   // 先前台后外部，是因为用户刚在编辑器里点过按钮，若编辑器自己就有选区，应当优先取它。
   // 之前只发外部窗口，既不支持“编辑器内选中”，记忆值还会被划词翻译弹窗污染（hwnd=0x10980 / 0x0）。
            IntPtr target = IntPtr.Zero;
            var hint = RotoPad.App.Infrastructure.InputTargetBridge.GetLastExternalForeground();
            AddRunLog(hint == IntPtr.Zero
                ? "（取词顺序：当前前台 → 外部窗口（当前没有记录））"
                : $"（取词顺序：当前前台 → 外部窗口 0x{hint.ToInt64():X}）");

            var ctx = new StepContext
            {
                Variables = new Dictionary<string, object?>(),
                TargetHwnd = target,
                Notify = m => AddRunLog("[提示] " + m),
                Log = m => AddRunLog("[日志] " + m)
            };
            await engine.ExecuteAsync(clone, ctx, cts.Token);
            AddRunLog(cts.IsCancellationRequested ? "—— 运行已停止 ——" : "—— 运行结束 ——");
        }
        catch (OperationCanceledException)
        {
            AddRunLog("—— 运行已停止 ——");
        }
        catch (Exception ex)
        {
            AddRunLog("错误：" + ex.Message);
        }
        finally
        {
   // 把编辑器拉回前台。
   // 调试运行时键入/复制类步骤会把前台切给目标窗口（这是必须的，否则 Ctrl+C 打在编辑器自己身上），
   // 于是编辑器会被目标程序盖住、看起来像“运行时自己隐藏了”。运行结束立刻还回来。
            RestoreEditorFocus();

            if (editorWindow is not null)
            {
                try
                {
                    editorWindow.Topmost = false;   // 恢复成普通窗口（改由 TransientTopmost 管理）
                }
                catch
                {
   // 忽略
                }
            }

            _runCts = null;
            IsRunning = false;
            lock (_runningSync)
            {
                _runningVms.Remove(this);
            }
        }
    }

   /// <summary>找回本 VM 对应的编辑器窗口（同一个 DataContext）。</summary>
    private Views.ComboEditorWindow? FindEditorWindow()
    {
        try
        {
            return System.Windows.Application.Current?.Windows
                .OfType<Views.ComboEditorWindow>()
                .FirstOrDefault(w => ReferenceEquals(w.DataContext, this));
        }
        catch
        {
            return null;
        }
    }

   /// <summary>运行结束后把本编辑器窗口重置到前台（被目标程序盖住/被 Owner 带走时都恢复）。</summary>
    private void RestoreEditorFocus()
    {
        try
        {
            var win = FindEditorWindow();
            if (win is null)
            {
                return;
            }

            if (!win.IsVisible)
            {
   // 被 Owner（二级窗口/面板）连带隐藏时重新显示，否则用户以为编辑器没了
                win.Show();
            }

            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            if (hwnd != IntPtr.Zero)
            {
                RotoPad.App.Infrastructure.FocusHelper.TrySetForeground(hwnd);
            }

            win.Activate();
        }
        catch (Exception ex)
        {
            RunLog.Add("（恢复编辑器前台失败：" + ex.Message + "）");
        }
    }

    private async Task SaveAndCloseAsync()
    {
   // 把工作副本写回源动作（源动作就在页面的 Actions 里，故页面对象同步更新）。
        _working.Name = Name;
        _working.Variables = _variables.ToList();
        if (_selectedNode is not null)
        {
            SyncParams();
        }

   // PersistAsync 目前通过页面保存入口落盘，需要先把候选写回页面中的动作对象；
        // 因此先保留旧引用/字段，保存失败时完整回滚，避免“放弃/重试”后活对象已被污染。
        string oldSourceName = _source.Name;
        string? oldSourceIcon = _source.Icon;
        string? oldSourceHotkey = _source.Hotkey;
        var oldSourceVariables = _source.Variables;
        var oldSourceSteps = _source.Steps;
        var outcome = await EditorSession.SaveAsync(
            () =>
            {
                _source.Name = _working.Name;
                _source.Icon = _working.Icon;
                _source.Hotkey = _working.Hotkey;
                _source.Variables = _working.Variables;
                _source.Steps = _working.Steps;
            },
            PersistAsync,
            () =>
            {
                _source.Name = oldSourceName;
                _source.Icon = oldSourceIcon;
                _source.Hotkey = oldSourceHotkey;
                _source.Variables = oldSourceVariables;
                _source.Steps = oldSourceSteps;
                try { RolledBack?.Invoke(); }
                catch (Exception ex) { RunLog.Add("回滚后刷新热键失败：" + ex.Message); }
            });

        if (!outcome.Saved)
        {
            if (outcome.Error is not null) RunLog.Add("保存失败：" + outcome.Error.Message);
   // 写盘失败时不能关窗：否则“保存失败”这行日志随窗口一起消失，用户以为已经存上了。
            RunLog.Add("页面未能写入磁盘，编辑器保持打开；刚才的内容仍在，请重试或查看日志。");
            return;
        }

        RunLog.Add("已保存到页面。");

   // 只在真正落盘后才算“已保存”：宿主据此决定是否把新建动作留在页面上。
        _wasSaved = true;
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

   /// <summary>未注入宿主保存入口时的兜底：直接写页面文件。</summary>
    private async Task<bool> SavePageDirectlyAsync()
    {
        var repo = new PageRepository();
        await repo.SaveAsync(_page);
        return true;
    }

   // ---------------- 工具 ----------------

    private static T DeepClone<T>(T obj)
    {
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        var json = JsonSerializer.Serialize(obj, opts);
        return JsonSerializer.Deserialize<T>(json, opts)!;
    }
}

/// <summary>属性面板参数行里的变量引用 chip（蓝=已定义，红=悬空）。</summary>
public sealed class VarRefChip
{
    public VarRefChip(string name, ReferenceKind kind, bool defined)
    {
        Name = name;
        Kind = kind;
        Defined = defined;
    }

    public string Name { get; }

    public ReferenceKind Kind { get; }

   /// <summary>是否为已定义变量（false=悬空引用，红 chip）。</summary>
    public bool Defined { get; }

   /// <summary>引用方式的中文提示（用于 chip 工具提示）。</summary>
    public string KindLabel => Kind switch
    {
        ReferenceKind.Interpolate => "插值 {变量}",
        ReferenceKind.Direct => "直接引用 @变量",
        ReferenceKind.Expression => "表达式 $ 引用",
        _ => string.Empty
    };
}

/// <summary>变量引用地图的一项：每个已定义变量一行。</summary>
public sealed class VarUsageItem
{
    public VarUsageItem(Variable variable, string typeLabel, List<RawVariableRef> references)
    {
        Variable = variable;
        Name = variable.Name;
        TypeLabel = typeLabel;
        References = references;
    }

    public Variable Variable { get; }

    public string Name { get; }

    public string TypeLabel { get; }

    public List<RawVariableRef> References { get; }

    public int Count => References.Count;

    public bool IsUnused => References.Count == 0;

   /// <summary>该变量首个引用所在步骤（用于地图项点击跳转）。</summary>
    public Step? FirstStep => References.Count > 0 ? References[0].Step : null;
}

/// <summary>悬空引用：引用了变量表中不存在的变量。</summary>
public sealed class DanglingItem
{
    public DanglingItem(string variableName, string stepDisplay, string paramKey, Step step)
    {
        VariableName = variableName;
        StepDisplay = stepDisplay;
        ParamKey = paramKey;
        Step = step;
    }

    public string VariableName { get; }

    public string StepDisplay { get; }

    public string ParamKey { get; }

   /// <summary>引用所在步骤（用于点击跳转）。</summary>
    public Step Step { get; }
}
