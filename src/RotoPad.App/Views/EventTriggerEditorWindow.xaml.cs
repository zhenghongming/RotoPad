using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services.EventSources;
using RotoPad.Core.Models;
using TextBox = System.Windows.Controls.TextBox;

namespace RotoPad.App.Views;

/// <summary>事件触发规则编辑器（新增/编辑共用；结果通过 Result 返回克隆对象）。</summary>
public partial class EventTriggerEditorWindow : Window, IUnsavedChangesGuard
{
    private readonly EventTriggerRule _working;
    private readonly Dictionary<string, string> _conditionDraft = new();
    private readonly Dictionary<string, TextBox> _boxes = new();
    private readonly string _baseline;
    private static readonly System.Text.Json.JsonSerializerOptions SnapshotJson = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

   /// <summary>编辑器结果（克隆后的规则）；取消时为 null。</summary>
    public EventTriggerRule? Result { get; private set; }

    public bool HasUnsavedChanges => Result is null
        && !string.Equals(_baseline, Snapshot(), StringComparison.Ordinal);

   // 各事件类型建议的条件键（用于动态生成条件输入行）
    private static readonly Dictionary<string, string[]> Suggested = new()
    {
        [EventSourceCatalog.ProcessStarted] = new[] { "processName" },
        [EventSourceCatalog.FileSystem] = new[] { "changeType", "path" },
        [EventSourceCatalog.SessionSwitch] = new[] { "reason" },
        [EventSourceCatalog.PowerMode] = new[] { "mode" },
        [EventSourceCatalog.DisplaySettings] = Array.Empty<string>(),
        [EventSourceCatalog.Idle] = new[] { "seconds" },
        [EventSourceCatalog.Active] = new[] { "seconds" },
        [EventSourceCatalog.NetworkChange] = Array.Empty<string>(),
        [EventSourceCatalog.DiskChange] = new[] { "drive", "change" },
        [EventSourceCatalog.ClipboardChanged] = new[] { "format" },
        [EventSourceCatalog.ForegroundWindow] = new[] { "processName", "windowTitle" },
    };

    public EventTriggerEditorWindow(EventTriggerRule existing, IEnumerable<(string Id, string Name)> actions, bool isNew = false)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        Icon = AppIcon.WpfIcon;
        Title = isNew ? "新建事件触发规则" : "编辑事件触发规则";

        _working = existing.Clone();
        DataContext = _working;

   // 预填条件草稿
        foreach (var (k, v) in _working.Conditions)
        {
            _conditionDraft[k] = v;
        }

        TypeCombo.ItemsSource = EventSourceCatalog.KnownTypes;
        TypeCombo.SetBinding(
            Selector.SelectedValueProperty,
            new System.Windows.Data.Binding("EventType") { Mode = System.Windows.Data.BindingMode.TwoWay });

        ActionCombo.ItemsSource = actions
            .Select(a => new { Name = a.Name, Id = a.Id })
            .ToList();

        UpdateHint();
        RebuildConditions();
        _baseline = Snapshot();

   // 直接关窗（右上角 ×）若有未保存改动先确认，不再静默丢弃
        Closing += (_, e) =>
        {
            if (Result is not null)
            {
                return;
            }

            if (string.Equals(_baseline, Snapshot(), StringComparison.Ordinal))
            {
                return;
            }

            if (!RotoPad.App.Infrastructure.EditorCloseGuard.ConfirmDiscard(this))
            {
                e.Cancel = true;
            }
        };
    }

   /// <summary>
   /// 当前界面状态的指纹：规则字段 + 条件输入框里的草稿（忽略空值；键排序保证顺序无关）。
   /// 条件框是代码动态生成的，没有绑定，所以要在这里把框里的文字并进草稿再比较。
   /// </summary>
    private string Snapshot()
    {
        var merged = new Dictionary<string, string>(_conditionDraft, StringComparer.Ordinal);
        foreach (var (k, box) in _boxes)
        {
            merged[k] = box.Text.Trim();
        }

        var conditions = merged
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new[] { kv.Key, kv.Value })
            .ToList();

        return System.Text.Json.JsonSerializer.Serialize(new
        {
            _working.EventType,
            _working.Description,
            _working.FilterExpression,
            _working.ActionRef,
            _working.Params,
            _working.DelaySeconds,
            _working.LimitHost,
            _working.Enabled,
            _working.StopAfterMatch,
            Conditions = conditions
        }, SnapshotJson);
    }

    private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TypeCombo.SelectedValue is not string type)
        {
            return;
        }

        bool changed = !string.Equals(type, _working.EventType, StringComparison.Ordinal);
        _working.EventType = type;

        UpdateHint();
        if (changed)
        {
            PruneStaleConditions(type);
        }

        RebuildConditions();
    }

   /// <summary>
   /// 事件类型变了：旧类型的条件键对新事件没有意义（剪贴板事件不会带 processName 输出），
   /// 留在草稿里会被原样写进规则——条件永远不成立，这条规则再也不会触发。
   /// 只保留新类型也支持的键（如 processName 在「进程启动」与「前台窗口切换」之间切换时保留）。
   /// </summary>
    private void PruneStaleConditions(string newType)
    {
        foreach (var (k, box) in _boxes)
        {
            _conditionDraft[k] = box.Text.Trim();
        }

        var keys = Suggested.TryGetValue(newType, out var ks) ? ks : Array.Empty<string>();
        foreach (string stale in _conditionDraft.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _conditionDraft.Remove(stale);
        }
    }

    private void UpdateHint()
    {
        var hit = EventSourceCatalog.KnownTypes.FirstOrDefault(t => t.Type == _working.EventType);
        HintText.Text = hit is null ? string.Empty : $"可用条件：{hit.ConditionHint}";
    }

    private void RebuildConditions()
    {
   // 先把当前输入框的值刷回草稿
        foreach (var (k, box) in _boxes)
        {
            _conditionDraft[k] = box.Text.Trim();
        }

        ConditionHost.Children.Clear();
        _boxes.Clear();

        var keys = Suggested.TryGetValue(_working.EventType, out var ks) ? ks : Array.Empty<string>();
        foreach (var key in keys)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock { Text = key, FontWeight = FontWeights.Bold });
            var tb = new TextBox
            {
                Text = _conditionDraft.TryGetValue(key, out var v) ? v : string.Empty,
                Margin = new Thickness(0, 2, 0, 0),
                ToolTip = "支持 \"a;b\" 多值任一匹配；\"regex:表达式\" 正则匹配",
            };
            row.Children.Add(tb);
            ConditionHost.Children.Add(row);
            _boxes[key] = tb;
        }

        if (keys.Length == 0)
        {
            var emptyHint = new TextBlock
            {
                Text = "（该事件无可用条件，可改用过滤表达式）",
                FontSize = 11,
            };
            emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");   // 主题文字色
            ConditionHost.Children.Add(emptyHint);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_working.EventType))
        {
            AppMessageBox.Show("请选择事件类型。", "RotoPad", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

   // 收尾条件草稿并写入规则（忽略空值）
        foreach (var (k, box) in _boxes)
        {
            _conditionDraft[k] = box.Text.Trim();
        }

        _working.Conditions.Clear();
        foreach (var (k, v) in _conditionDraft)
        {
            if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
            {
                _working.Conditions[k] = v;
            }
        }

        Result = _working;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
   // 不设 DialogResult：它会立刻触发一次 Close；若有未保存改动且用户选「否」，
   // 紧随其后的 Close() 又会再弹一次确认框。只调用 Close() 由 Closing 统一接管；
   // ShowDialog 返回 null，调用方按「未保存/取消」处理。
        Close();
    }
}
