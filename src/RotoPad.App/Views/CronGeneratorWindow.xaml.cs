using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TextBox = System.Windows.Controls.TextBox;
using RadioButton = System.Windows.Controls.RadioButton;
using CheckBox = System.Windows.Controls.CheckBox;
using GroupBox = System.Windows.Controls.GroupBox;
using WrapPanel = System.Windows.Controls.WrapPanel;
using StackPanel = System.Windows.Controls.StackPanel;
using TextBlock = System.Windows.Controls.TextBlock;
using Orientation = System.Windows.Controls.Orientation;
using Clipboard = System.Windows.Clipboard;
using MessageBox = System.Windows.MessageBox;
using Brushes = System.Windows.Media.Brushes;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;

namespace RotoPad.App.Views;

/// <summary>
/// Cron 表达式生成器（参考 https://cron.ren 的交互式构造思路）。
/// 针对 RotoPad 的六字段格式「秒 分 时 日 月 周几」生成表达式：
/// 每个字段支持 任意(*) / 周期(a-b[/n]) / 指定值(枚举) 三种模式；
/// 实时预览表达式文本、可读含义与接下来 5 次运行时间，并用 Core 的 CronExpression 校验合法性。
/// 结果通过 <see cref="ResultExpression"/> 返回。
/// </summary>
public partial class CronGeneratorWindow : Window
{
    private readonly List<CronField> _fields = new();
    private readonly string? _initial;

   /// <summary>用户点「确定」后生成的六字段 Cron 表达式；取消时为 null。</summary>
    public string? ResultExpression { get; private set; }

    public CronGeneratorWindow(string? initialExpression = null)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        Icon = AppIcon.WpfIcon;
        _initial = initialExpression;
        BuildFields();
        if (!string.IsNullOrWhiteSpace(_initial))
            ApplyInitial(_initial!);
        Refresh();
    }

    private void BuildFields()
    {
   // 顺序必须与 RotoPad 六字段格式一致：秒 分 时 日 月 周几
        _fields.Add(new CronField("秒", 0, 59, "秒"));
        _fields.Add(new CronField("分", 0, 59, "分"));
        _fields.Add(new CronField("时", 0, 23, "时"));
        _fields.Add(new CronField("日", 1, 31, "日"));
        _fields.Add(new CronField("月", 1, 12, "月"));
        _fields.Add(new CronField("周几", 0, 6, "周", DowLabel, headerNote: "0-7，0 与 7 都是周日"));
        foreach (var f in _fields)
        {
            f.Changed += (_, _) => Refresh();
            FieldsHost.Children.Add(f.Build());
        }
    }

    private static string DowLabel(int v) => v switch
    {
        0 => "周日", 1 => "周一", 2 => "周二", 3 => "周三",
        4 => "周四", 5 => "周五", 6 => "周六",
        _ => v.ToString()
    };

    private void ApplyInitial(string expr)
    {
        var parts = expr.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < _fields.Count && i < parts.Length; i++)
            _fields[i].SetToken(parts[i]);
    }

    private string BuildExpression() => string.Join(" ", _fields.Select(f => f.GetToken()));

    private void Refresh()
    {
        var expr = BuildExpression();
        TxtExpr.Text = expr;
        TxtError.Text = string.Empty;
        TxtDesc.Text = string.Empty;
        TxtNext.Text = string.Empty;
        try
        {
            var cron = new CronExpression(expr);
            TxtDesc.Text = "含义：" + BuildReadable(expr);
            TxtNext.Text = NextRuns(cron, 5);
        }
        catch (FormatException ex)
        {
            TxtError.Text = "表达式无效：" + ex.Message;
        }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TxtExpr.Text); } catch { /* 忽略剪贴板异常 */ }
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        var expr = BuildExpression();
        try
        {
            new CronExpression(expr);
        }
        catch (FormatException ex)
        {
            AppMessageBox.Show("表达式无效：" + ex.Message, "RotoPad", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ResultExpression = expr;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

   /// <summary>
   /// 列出从当前时刻起接下来的 count 次命中时间。
   /// 命中时刻由 <see cref="CronExpression.GetNextHits"/> 跳跃式计算（不命中的整天/整时/整分直接跳过），
   /// 此前在界面线程上逐秒扫描、上限两千万次，低频表达式（如仅 2 月 29 日）会把窗口卡住数秒到数十秒。
   /// </summary>
    private static string NextRuns(CronExpression cron, int count)
    {
        var hits = cron.GetNextHits(DateTime.Now, count);
        return hits.Count == 0
            ? "（未来 10 年内未找到匹配，表达式可能只匹配个别日期，例如特定的年月日）"
            : string.Join("\n", hits.Select(h => h.ToString("yyyy-MM-dd ddd HH:mm:ss")));
    }

   /// <summary>把六字段表达式转成一句可读中文描述（参考 cron.ren 的「含义」展示）。</summary>
    private static string BuildReadable(string expr)
    {
        var p = expr.Split(' ');
        if (p.Length != 6) return expr;
        if (p.All(t => t == "*")) return "每一秒均匹配（即持续触发）";
        var parts = new List<string>();
        if (p[5] != "*") parts.Add(FieldPhrase("周", p[5]));
        if (p[4] != "*") parts.Add(FieldPhrase("月", p[4]));
        if (p[3] != "*") parts.Add(FieldPhrase("日", p[3]));
        if (p[2] != "*") parts.Add(FieldPhrase("时", p[2]));
        if (p[1] != "*") parts.Add(FieldPhrase("分", p[1]));
        if (p[0] != "*") parts.Add(FieldPhrase("秒", p[0]));
        return parts.Count == 0 ? "每条均匹配" : "在 " + string.Join("，", parts);
    }

    private static string FieldPhrase(string name, string token)
    {
        string Label(int v) => name == "周" ? DowLabel(v) : v.ToString();
        string UnitWord() => name switch
        {
            "周" => "",
            "月" => "月",
            "日" => "日",
            "时" => "点",
            "分" => "分",
            "秒" => "秒",
            _ => name
        };
        string ListJoin(IEnumerable<int> vals) => string.Join("、", vals.Select(Label));
        (int min, int max) = FieldRange(name);

   // 取值按与解析器相同的规则展开（此前枚举里的步长会被忽略：1-5/2 被描述成 1 到 5 全部）
        var values = ExpandToken(token, min, max, v => name == "周" && v == 7 ? 0 : v);
        if (values.Count == 0)
        {
            return token;
        }

        int dash = token.IndexOf('-');
        int slash = token.IndexOf('/');
        if (slash < 0 && dash > 0 && !token.Contains(','))
        {
   // 单个连续区间
            int a = int.Parse(token.AsSpan(0, dash));
            int b = int.Parse(token.AsSpan(dash + 1));
            return name == "周" ? DowLabel(a) + "至" + DowLabel(b) : a + "至" + b + UnitWord();
        }

        if (slash >= 0 && !token.Contains(','))
        {
   // 单个带步长的记号（* / a / a-b 后接 /n；a/n 即 a 到上限按 n 步长）
            int step = int.Parse(token.AsSpan(slash + 1));
            if (name == "周")
            {
                return DescribeWeekdays(values);
            }

            return values.Count == 1
                ? Label(values[0]) + UnitWord()
                : "从" + Label(values[0]) + UnitWord() + "起每" + step + UnitWord();
        }

        if (name == "周")
        {
            return DescribeWeekdays(values);
        }

        var vals = values.OrderBy(v => v).ToList();
        return name switch
        {
            "月" => "每年" + ListJoin(vals) + "月",
            "日" => "每月" + ListJoin(vals) + "日",
            "时" => ListJoin(vals) + "点",
            "分" => ListJoin(vals) + "分",
            _ => ListJoin(vals) + "秒"
        };
    }

    private static string DescribeWeekdays(List<int> values)
    {
        var days = values.Distinct().ToList();
        if (days.Count == 7)
        {
            return "每天";
        }

        return days.Count == 1
            ? "每" + DowLabel(days[0])
            : "每周" + string.Join("、", days.Select(DowLabel));
    }

    private static (int Min, int Max) FieldRange(string name) => name switch
    {
        "周" => (0, 7),
        "月" => (1, 12),
        "日" => (1, 31),
        "时" => (0, 23),
        _ => (0, 59)
    };

   /// <summary>
   /// 把字段记号展开成实际取值，规则与 <see cref="CronExpression"/> 一致：
   /// *、a、a-b、a-b/n、a/n（a 到上限按 n 步长）、逗号枚举；周几的 7 等于周日。
   /// 记号非法时返回空列表。
   /// </summary>
    private static List<int> ExpandToken(string token, int min, int max, Func<int, int> normalize)
    {
        var result = new List<int>();
        foreach (var part in token.Split(','))
        {
            string rangePart = part;
            int step = 1;
            int slash = part.IndexOf('/');
            if (slash >= 0)
            {
                if (!int.TryParse(part.AsSpan(slash + 1), out step) || step < 1)
                {
                    return new List<int>();
                }

                rangePart = part.Substring(0, slash);
            }

            int lo, hi;
            if (rangePart == "*")
            {
                lo = min;
                hi = max;
            }
            else
            {
                int dash = rangePart.IndexOf('-');
                if (dash > 0)
                {
                    if (!int.TryParse(rangePart.AsSpan(0, dash), out lo)
                        || !int.TryParse(rangePart.AsSpan(dash + 1), out hi))
                    {
                        return new List<int>();
                    }
                }
                else
                {
                    if (!int.TryParse(rangePart, out lo))
                    {
                        return new List<int>();
                    }

                    hi = slash >= 0 ? max : lo;
                }
            }

            if (lo < min || hi > max || lo > hi)
            {
                return new List<int>();
            }

            for (int v = lo; v <= hi; v += step)
                result.Add(normalize(v));
        }

        return result;
    }

   /// <summary>单个 Cron 字段的可视化编辑器：任意(*) / 周期(a-b[/n]) / 指定值(枚举) 三种模式。</summary>
    private sealed class CronField
    {
        private readonly string _name;
        private readonly int _min, _max;
        private readonly string _unit;
        private readonly Func<int, string>? _label;
        private readonly string? _headerNote;

   /// <summary>解析器接受的输入上限：周几多一个 7（等于周日 0），其余与 <see cref="_max"/> 相同。</summary>
        private int InputMax => _label != null ? 7 : _max;

   /// <summary>
   /// 界面表示不了的原始记号（越界 / 非法）。原样留在表达式里，由预览与「确定」报无效——
   /// 此前会被悄悄换成 *，一次往返就改了计划。
   /// </summary>
        private string? _invalidToken;

        private RadioButton _rbEvery = null!;
        private RadioButton _rbPeriod = null!;
        private RadioButton _rbSpecific = null!;
        private TextBox _from = null!;
        private TextBox _to = null!;
        private TextBox _step = null!;
        private readonly List<CheckBox> _checkBoxes = new();

        public event EventHandler? Changed;

        public CronField(string name, int min, int max, string unit, Func<int, string>? label = null,
            string? headerNote = null)
        {
            _name = name; _min = min; _max = max; _unit = unit; _label = label; _headerNote = headerNote;
        }

        public GroupBox Build()
        {
            var gb = new GroupBox { Header = $"{_name}（{_headerNote ?? $"{_min}-{_max}"}）", Margin = new Thickness(0, 0, 0, 8) };
            var root = new StackPanel();

            _rbEvery = new RadioButton { Content = "任意（*）", GroupName = GroupName(), IsChecked = true };

   // 周期行
            var periodRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            _rbPeriod = new RadioButton { Content = "周期", GroupName = GroupName(), VerticalAlignment = System.Windows.VerticalAlignment.Center };
            periodRow.Children.Add(_rbPeriod);
            periodRow.Children.Add(Lbl(" 从 "));
            _from = NumBox(_min, InputMax); periodRow.Children.Add(_from);
            periodRow.Children.Add(Lbl(" 到 "));
            _to = NumBox(_min, InputMax); periodRow.Children.Add(_to);
            periodRow.Children.Add(Lbl(" 每 "));
            _step = NumBox(1, InputMax); periodRow.Children.Add(_step);
            periodRow.Children.Add(Lbl(" " + _unit + "（步长可选）"));

   // 指定值行
            var specificRow = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            var specificHead = new StackPanel { Orientation = Orientation.Horizontal };
            _rbSpecific = new RadioButton { Content = "指定值", GroupName = GroupName(), VerticalAlignment = System.Windows.VerticalAlignment.Center };
            specificHead.Children.Add(_rbSpecific);
            specificHead.Children.Add(Lbl("（可多选）", fontSize: 11, gray: true));
            specificRow.Children.Add(specificHead);
            var checks = new WrapPanel { Margin = new Thickness(0, 2, 0, 0), MaxWidth = 540 };
            for (int v = _min; v <= _max; v++)
            {
                var cb = new CheckBox
                {
                    Content = _label != null ? _label(v) : v.ToString(),
                    Tag = v,
                    Margin = new Thickness(0, 0, 8, 2),
                    FontSize = 11
                };
                cb.Checked += (_, _) => { if (_rbSpecific.IsChecked != true) _rbSpecific.IsChecked = true; OnEdited(); };
                cb.Unchecked += (_, _) => OnEdited();
                _checkBoxes.Add(cb);
                checks.Children.Add(cb);
            }
            specificRow.Children.Add(checks);

            root.Children.Add(_rbEvery);
            root.Children.Add(periodRow);
            root.Children.Add(specificRow);
            gb.Content = root;

            _rbEvery.Checked += OnModeChanged;
            _rbPeriod.Checked += OnModeChanged;
            _rbSpecific.Checked += OnModeChanged;

   // 与周期文本框交互时自动切到「周期」模式，并实时刷新预览
            _from.GotFocus += (_, _) => { _rbPeriod.IsChecked = true; };
            _to.GotFocus += (_, _) => { _rbPeriod.IsChecked = true; };
            _step.GotFocus += (_, _) => { _rbPeriod.IsChecked = true; };
            _from.TextChanged += (_, _) => OnEdited();
            _to.TextChanged += (_, _) => OnEdited();
            _step.TextChanged += (_, _) => OnEdited();

            SetEnabled();
            return gb;
        }

        private void OnModeChanged(object? sender, RoutedEventArgs e)
        {
            _invalidToken = null;
            SetEnabled();
            Changed?.Invoke(this, EventArgs.Empty);
        }

   /// <summary>用户改动本字段：丢弃保留的非法记号，并刷新预览。</summary>
        private void OnEdited()
        {
            _invalidToken = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void SetEnabled()
        {
            bool period = _rbPeriod.IsChecked == true;
            _from.IsEnabled = period; _to.IsEnabled = period; _step.IsEnabled = period;
            bool specific = _rbSpecific.IsChecked == true;
            foreach (var cb in _checkBoxes) cb.IsEnabled = specific;
        }

        private string GroupName() => "cron_" + _name;

        private static TextBox NumBox(int min, int max)
        {
            var box = new TextBox
            {
                Width = 44,
                Margin = new Thickness(2, 0, 2, 0),
                VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            // Cron 数值框只允许非负整数，并按字段范围（如秒 0-59、时 0-23）拦截越界输入
            NumericInput.SetKind(box, NumericInputKind.NonNegativeInteger);
            NumericInput.SetMin(box, min);
            NumericInput.SetMax(box, max);
            return box;
        }

        private static TextBlock Lbl(string text, int fontSize = 12, bool gray = false)
        {
            var tb = new TextBlock
            {
                Text = text,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                FontSize = fontSize,
            };
   // 随深浅主题取文字色
            tb.SetResourceReference(TextBlock.ForegroundProperty, gray ? "TextMutedBrush" : "TextPrimaryBrush");
            return tb;
        }

        public string GetToken()
        {
            if (_invalidToken is not null) return _invalidToken;
            if (_rbEvery.IsChecked == true) return "*";
            if (_rbPeriod.IsChecked == true)
            {
                int from = ParseInt(_from.Text, _min);
                int to = ParseInt(_to.Text, _max);
                int step = ParseInt(_step.Text, 1);
                if (step < 1) step = 1;
                if (from > to) (from, to) = (to, from);
                var s = $"{from}-{to}";
                if (step > 1) s += "/" + step;
                return s;
            }
            var vals = _checkBoxes.Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).OrderBy(v => v).ToList();
            return vals.Count == 0 ? "*" : string.Join(",", vals);
        }

        public void SetToken(string token)
        {
            token = token.Trim();
            _invalidToken = null;
            if (token == "*") { _rbEvery.IsChecked = true; return; }

            if (token.Contains(','))
            {
   // 按解析器规则展开（含各段的步长；此前 1-5/2 这类记号会把 1 到 5 全勾上）
                var set = new HashSet<int>(ExpandToken(token, _min, InputMax, Normalize));
                _rbSpecific.IsChecked = true;
                foreach (var cb in _checkBoxes) cb.IsChecked = set.Contains((int)cb.Tag!);
                if (set.Count == 0) _invalidToken = token;
                return;
            }

            if (token.Contains('-') || token.Contains('/'))
            {
                _rbPeriod.IsChecked = true;
                string rangePart = token;
                int step = 0;
                int slash = token.IndexOf('/');
                if (slash >= 0) { int.TryParse(token.AsSpan(slash + 1), out step); rangePart = token.Substring(0, slash); }
                if (rangePart == "*" || string.IsNullOrWhiteSpace(rangePart))
                {
                    _from.Text = _min.ToString(); _to.Text = _max.ToString();
                }
                else if (rangePart.Contains('-'))
                {
                    var d = rangePart.IndexOf('-');
                    _from.Text = rangePart.Substring(0, d);
                    _to.Text = rangePart.Substring(d + 1);
                }
                else
                {
   // a/n 即 a 到上限 / n（如 5/10 等价于 5-59/10）。此前终点也填成 a，
   // 往返一次就把「每 10 分钟」变成了只匹配第 5 分钟的 5-5/10。
                    _from.Text = rangePart;
                    _to.Text = InputMax.ToString();
                }
                _step.Text = step > 0 ? step.ToString() : string.Empty;
                if (ExpandToken(token, _min, InputMax, Normalize).Count == 0) _invalidToken = token;
                return;
            }

            if (int.TryParse(token, out int single) && single >= _min && single <= InputMax)
            {
                _rbSpecific.IsChecked = true;
                foreach (var cb in _checkBoxes) cb.IsChecked = (int)cb.Tag! == Normalize(single);
                return;
            }

   // 表示不了的记号：原样保留，由预览报“表达式无效”
            _invalidToken = token;
        }

   /// <summary>周几字段支持 7=周日 归一化为 0。</summary>
        private int Normalize(int v) => (_label != null && v == 7) ? 0 : v;

        private static int ParseInt(string s, int def) => int.TryParse(s, out int v) ? v : def;
    }
}
