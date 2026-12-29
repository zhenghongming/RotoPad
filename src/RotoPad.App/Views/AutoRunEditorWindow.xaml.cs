using System.Windows;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

/// <summary>自动运行任务编辑器（新增/编辑共用；结果通过 Result 返回克隆对象）。</summary>
public partial class AutoRunEditorWindow : Window, IUnsavedChangesGuard
{
    private readonly AutoRunTask _working;
    private readonly string _baseline;
    private static readonly System.Text.Json.JsonSerializerOptions SnapshotJson = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

   /// <summary>编辑器结果（克隆后的任务）；取消时为 null。</summary>
    public AutoRunTask? Result { get; private set; }

    public bool HasUnsavedChanges => Result is null
        && !string.Equals(_baseline, System.Text.Json.JsonSerializer.Serialize(_working, SnapshotJson), StringComparison.Ordinal);

    public AutoRunEditorWindow(AutoRunTask existing, IEnumerable<(string Id, string Name)> actions, bool isNew = false)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        Icon = AppIcon.WpfIcon;
        Title = isNew ? "新建自动运行任务" : "编辑自动运行任务";

        _working = existing.Clone();
        _baseline = System.Text.Json.JsonSerializer.Serialize(_working, SnapshotJson);
        DataContext = _working;

   // 直接关窗（右上角 ×）若有未保存改动先确认，不再静默丢弃
        Closing += (_, e) =>
        {
            if (Result is not null)
            {
                return;
            }

            if (string.Equals(_baseline, System.Text.Json.JsonSerializer.Serialize(_working, SnapshotJson), StringComparison.Ordinal))
            {
                return;
            }

            if (!RotoPad.App.Infrastructure.EditorCloseGuard.ConfirmDiscard(this))
            {
                e.Cancel = true;
            }
        };

        KindCombo.ItemsSource = new[]
        {
            new { Label = "启动后运行", Value = AutoRunKind.Startup },
            new { Label = "定时(Cron)", Value = AutoRunKind.Scheduled },
        };
        KindCombo.DisplayMemberPath = "Label";
        KindCombo.SelectedValuePath = "Value";
        KindCombo.SetBinding(
            System.Windows.Controls.Primitives.Selector.SelectedValueProperty,
            new System.Windows.Data.Binding("Kind") { Mode = System.Windows.Data.BindingMode.TwoWay });

        ActionCombo.ItemsSource = actions
            .Select(a => new { Name = a.Name, Id = a.Id })
            .ToList();

        SyncVisibility();
    }

    private void KindCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        SyncVisibility();
    }

    private void SyncVisibility()
    {
        bool isStartup = _working.Kind == AutoRunKind.Startup;
        StartupOptionsPanel.Visibility = isStartup ? Visibility.Visible : Visibility.Collapsed;
        CronPanel.Visibility = isStartup ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
   // Cron 任务必须有表达式
        if (_working.Kind == AutoRunKind.Scheduled && string.IsNullOrWhiteSpace(_working.Cron))
        {
            AppMessageBox.Show("定时任务需要填写 Cron 表达式。", "RotoPad", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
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

    private void GenerateCron_Click(object sender, RoutedEventArgs e)
    {
   // 取当前界面文本（含用户已输入但尚末失焦的内容）作为生成器初值
        var initial = CronBox.Text;
        var gen = new CronGeneratorWindow(initial) { Owner = this };
        if (gen.ShowDialog() == true && !string.IsNullOrWhiteSpace(gen.ResultExpression))
        {
            CronBox.Text = gen.ResultExpression;
            _working.Cron = gen.ResultExpression;
        }
    }
}
