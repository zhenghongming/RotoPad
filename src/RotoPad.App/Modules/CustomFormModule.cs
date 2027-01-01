using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;

// WinForms + WPF 共存导致同名类型歧义，此处把常用 WPF 类型显式别名到 WPF 命名空间。
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using DatePicker = System.Windows.Controls.DatePicker;
using Orientation = System.Windows.Controls.Orientation;
using Window = System.Windows.Window;
using WpfControl = System.Windows.Controls.Control;
using WpfButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace RotoPad.App.Modules;

/// <summary>自定义表单的一个字段定义（由 fields 参数的 JSON 解析得到）。</summary>
internal sealed class FormField
{
    public string Name { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

   /// <summary>控件类型：text/number/password/multiline/checkbox/dropdown/list/date/file/folder/slider/color</summary>
    public string Type { get; set; } = "text";

    public string Default { get; set; } = string.Empty;

    public List<string> Options { get; set; } = new();

   /// <summary>是否必填（文本/数字/列表/日期/文件/文件夹/颜色 非空；checkbox 需勾选）。</summary>
    public bool Required { get; set; }

   /// <summary>数字范围下限（number/slider 类型）。</summary>
    public string Min { get; set; } = string.Empty;

   /// <summary>数字范围上限（number/slider 类型）。</summary>
    public string Max { get; set; } = string.Empty;

   /// <summary>步进（slider 类型可选；小于等于 0 视为 1）。</summary>
    public string Step { get; set; } = string.Empty;

   /// <summary>小数位数（slider 类型可选）：返回值的保留小数位；可解析失败时默认 4（向后兼容）。</summary>
    public string Precision { get; set; } = string.Empty;

   /// <summary>是否支持透明度（color 类型可选）：为真时增加不透明度滑块，返回 #RRGGBBAA。</summary>
    public bool Alpha { get; set; }
}

/// <summary>
/// 自定义窗口/多字段表单：根据 fields 动态生成输入控件，点「确定」把各字段值写入输出变量。
/// 支持类型：text/number/password/multiline/checkbox/dropdown/list/date/file/folder/slider/color。
/// 必填(required)与数字范围(min/max)校验失败时红框提示且不会关闭窗口。
/// </summary>
internal sealed class CustomFormWindow : Window
{
    private sealed record Entry(FormField Field, Func<string> Getter, FrameworkElement Control, TextBlock ErrorTb, Action ClearError);

    private readonly List<Entry> _entries = new();

    public Dictionary<string, string> Values { get; } = new();

    public bool Confirmed { get; private set; }

    public CustomFormWindow(string title, IReadOnlyList<FormField> fields, string submitText, string cancelText)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        MinHeight = 120;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Icon = AppIcon.WpfIcon;

   // 统一无边框圆角弹框 + 全局主题控件样式（去掉本地硬编码浅色 Fluent 样式，
   // 原本地 ComboBox 样式覆盖全局模板导致深色下下拉列表白底浅字看不清）。
        var content = RoundedDialogChrome.Attach(this, title, out _);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 560
        };
        var stack = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };

        foreach (var f in fields)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var label = new TextBlock
            {
                Text = f.Label + (f.Required ? " *" : string.Empty),
                Margin = new Thickness(0, 0, 0, 5),
                FontWeight = FontWeights.SemiBold
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            row.Children.Add(label);

            var (control, getter) = BuildControl(f);
            row.Children.Add(control);

            var errTb = new TextBlock
            {
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0),
                Visibility = Visibility.Collapsed
            };
            errTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            row.Children.Add(errTb);

            void ClearError()
            {
                errTb.Visibility = Visibility.Collapsed;
                control.ClearValue(Border.BorderBrushProperty);
                control.ClearValue(Border.BorderThicknessProperty);
            }

            _entries.Add(new Entry(f, getter, control, errTb, ClearError));
            stack.Children.Add(row);
        }

        scroll.Content = stack;

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(14, 10, 14, 12)
        };
        var ok = new Button { Content = submitText, Width = 84, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        var cancel = new Button { Content = cancelText, Width = 84, IsCancel = true };
        if (Application.Current?.TryFindResource("UiPrimaryButtonStyle") is Style primary)
        {
            ok.Style = primary;
        }
        ok.Click += (_, _) => TryConfirm();
        cancel.Click += (_, _) =>
        {
            Confirmed = false;
            DialogResult = false;
            Close();
        };
        btnPanel.Children.Add(ok);
        btnPanel.Children.Add(cancel);

        var sep = new Border
        {
            Height = 1,
            Margin = new Thickness(14, 0, 14, 0)
        };
        sep.SetResourceReference(Border.BackgroundProperty, "ThemeBorderBrush");

        var outer = new DockPanel();
        outer.Children.Add(btnPanel);
        DockPanel.SetDock(btnPanel, Dock.Bottom);
        outer.Children.Add(sep);
        DockPanel.SetDock(sep, Dock.Bottom);
        outer.Children.Add(scroll);
        content.Children.Add(outer);

   // 临时置顶：显示时可压住前台，抢到焦点/用户切走后释放。
        TransientTopmost.Apply(this);
    }

    private (FrameworkElement Control, Func<string> Getter) BuildControl(FormField f)
    {
        switch (f.Type)
        {
            case "checkbox":
            {
                var cb = new CheckBox { IsChecked = f.Default.Equals("true", StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 2, 0, 2) };
                return (cb, () => cb.IsChecked == true ? "true" : "false");
            }
            case "multiline":
            {
                var tb = new TextBox
                {
                    Text = f.Default,
                    Height = 70,
                    TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                return (tb, () => tb.Text);
            }
            case "number":
            {
                var nb = new TextBox { Text = f.Default };
                NumericInput.SetKind(nb, NumericInputKind.Decimal); // 数字字段：只允许数字（可带负号/小数点）
                return (nb, () => nb.Text);
            }
            case "password":
            {
                var pb = new PasswordBox { Password = f.Default };
                return (pb, () => pb.Password);
            }
            case "dropdown":
            {
                var dd = new ComboBox { IsEditable = false };
                foreach (var o in f.Options)
                {
                    dd.Items.Add(o);
                }

                if (f.Options.Count > 0)
                {
                    int idx = f.Options.IndexOf(f.Default);
                    dd.SelectedIndex = idx >= 0 ? idx : 0;
                }

                return (dd, () => dd.SelectedItem?.ToString() ?? string.Empty);
            }
            case "list":
            {
                var items = new System.Collections.ObjectModel.ObservableCollection<string>();
                if (!string.IsNullOrWhiteSpace(f.Default))
                {
                    try
                    {
                        var arr = JsonSerializer.Deserialize<List<string>>(f.Default);
                        if (arr is not null)
                        {
                            foreach (var it in arr)
                            {
                                items.Add(it);
                            }
                        }
                    }
                    catch
                    {
   // 默认值非法则忽略
                    }
                }

                var panel = new DockPanel();
                var listBox = new ListBox { ItemsSource = items, Height = 110, Margin = new Thickness(0, 0, 0, 6) };
                DockPanel.SetDock(listBox, Dock.Top);

                var addBox = new TextBox
                {
                    Margin = new Thickness(0, 0, 8, 0),
                    MinHeight = 30,
                    Height = 30,
                    Padding = new Thickness(6, 3, 6, 3),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var addBtn = new Button
                {
                    Content = "添加",
                    Width = 52,
                    Height = 30,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var delBtn = new Button
                {
                    Content = "删除选中",
                    Width = 72,
                    Height = 30,
                    VerticalAlignment = VerticalAlignment.Center
                };
                addBtn.Click += (_, _) =>
                {
                    if (addBox.Text.Length > 0)
                    {
                        items.Add(addBox.Text);
                        addBox.Text = string.Empty;
                    }
                };
                delBtn.Click += (_, _) =>
                {
                    if (listBox.SelectedItem is string sel)
                    {
                        items.Remove(sel);
                    }
                };

   // 用 Grid 让输入框占满剩余宽度，避免 StackPanel 把它压成内容宽度。
                var toolRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Grid.SetColumn(addBox, 0);
                Grid.SetColumn(addBtn, 1);
                Grid.SetColumn(delBtn, 2);
                toolRow.Children.Add(addBox);
                toolRow.Children.Add(addBtn);
                toolRow.Children.Add(delBtn);
                DockPanel.SetDock(toolRow, Dock.Top);

                panel.Children.Add(listBox);
                panel.Children.Add(toolRow);

                return (panel, () => JsonSerializer.Serialize(items));
            }
            case "date":
            {
                var dp = new DatePicker { SelectedDateFormat = DatePickerFormat.Short };
                if (!string.IsNullOrWhiteSpace(f.Default) &&
                    DateTime.TryParse(f.Default, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                {
                    dp.SelectedDate = dt;
                }

                return (dp, () => dp.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty);
            }
            case "folder":
            {
                var (panel, getter) = BuildFileControl(f, isFolder: true);
                return (panel, getter);
            }
            case "file":
            {
                var (panel, getter) = BuildFileControl(f, isFolder: false);
                return (panel, getter);
            }
            case "slider":
            {
                double.TryParse(f.Min, NumberStyles.Any, CultureInfo.InvariantCulture, out double min);
                double.TryParse(f.Max, NumberStyles.Any, CultureInfo.InvariantCulture, out double max);
                double.TryParse(f.Step, NumberStyles.Any, CultureInfo.InvariantCulture, out double step);
                double.TryParse(f.Default, NumberStyles.Any, CultureInfo.InvariantCulture, out double val);
                if (step <= 0) step = 1;
                if (max < min) max = min;
                val = Math.Max(min, Math.Min(max, val));

   // 小数位数：未提供或解析失败默认 4（保持与历史行为一致：整数滑块仍返回 "7" 而非 "7.0000"）；
   // 显式给出 precision 时按指定位数保留，满足“滑块精度”需求。
                int prec = 4;
                if (!string.IsNullOrWhiteSpace(f.Precision) &&
                    int.TryParse(f.Precision, NumberStyles.Any, CultureInfo.InvariantCulture, out int p) && p >= 0)
                {
                    prec = p;
                }

                var slider = new Slider
                {
                    Minimum = min,
                    Maximum = max,
                    Value = val,
                    TickFrequency = step,
                    IsSnapToTickEnabled = true,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                string Fmt(double v) => Math.Round(v, prec).ToString(CultureInfo.InvariantCulture);
                var label = new TextBlock
                {
                    Text = Fmt(val),
                    Margin = new Thickness(0, 0, 0, 2)
                };
                slider.ValueChanged += (_, e) => label.Text = Fmt(e.NewValue);

                var wrap = new StackPanel();
                wrap.Children.Add(label);
                wrap.Children.Add(slider);
                return (wrap, () => Fmt(slider.Value));
            }
            case "color":
            {
                var (panel, getter) = BuildColorControl(f);
                return (panel, getter);
            }
            default:
            {
                var txt = new TextBox { Text = f.Default };
                return (txt, () => txt.Text);
            }
        }
    }

    private static (FrameworkElement Control, Func<string> Getter) BuildFileControl(FormField f, bool isFolder)
    {
        var panel = new DockPanel();
        var pathBox = new TextBox
        {
            Text = f.Default,
            IsReadOnly = true,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var browse = new Button { Content = "浏览…", Width = 64 };
        browse.Click += (_, _) =>
        {
            if (isFolder)
            {
                using var dlg = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = f.Label,
                    SelectedPath = pathBox.Text
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    pathBox.Text = dlg.SelectedPath;
                }
            }
            else
            {
                using var dlg = new System.Windows.Forms.OpenFileDialog
                {
                    Title = f.Label,
                    FileName = pathBox.Text,
                    Multiselect = false
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    pathBox.Text = dlg.FileName;
                }
            }
        };

        DockPanel.SetDock(browse, Dock.Right);
        panel.Children.Add(browse);
        panel.Children.Add(pathBox);
        return (panel, () => pathBox.Text);
    }

    private static (FrameworkElement Control, Func<string> Getter) BuildColorControl(FormField f)
    {
        var preview = new Border
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 6, 0),
            BorderBrush = System.Windows.Media.Brushes.Gray,
            BorderThickness = new Thickness(1),
            Background = System.Windows.Media.Brushes.White
        };
        var text = new TextBox
        {
            Text = f.Default,
            Width = 92,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var btn = new Button { Content = "选择…", Width = 60 };

        bool alphaOn = f.Alpha;

   // 状态：RGB（来自文本框/选择对话框）与不透明度 alpha（0-255，仅 alphaOn 时生效）
        ParseColorAlpha(f.Default, out System.Windows.Media.Color rgb, out int alpha);

        Slider? opacitySlider = null;
        TextBlock? opacityLabel = null;
        if (alphaOn)
        {
            opacitySlider = new Slider
            {
                Minimum = 0,
                Maximum = 255,
                Value = alpha,
                Width = 110,
                Margin = new Thickness(6, 0, 0, 0),
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            opacityLabel = new TextBlock
            {
                Text = OpacityText(alpha),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            opacitySlider.ValueChanged += (_, e) =>
            {
                alpha = (int)Math.Round(e.NewValue);
                opacityLabel.Text = OpacityText(alpha);
                ApplyColor(preview, text, rgb, alphaOn ? alpha : 255);
            };
        }

        void ApplyState()
        {
            ApplyColor(preview, text, rgb, alphaOn ? alpha : 255);
        }

        btn.Click += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(rgb.R, rgb.G, rgb.B),
                AllowFullOpen = true
            };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                rgb = System.Windows.Media.Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
                ApplyState();
            }
        };

        ApplyState();

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(preview);
        row.Children.Add(text);
        row.Children.Add(btn);
        if (alphaOn && opacitySlider is not null && opacityLabel is not null)
        {
            row.Children.Add(opacitySlider);
            row.Children.Add(opacityLabel);
        }

        return (row, () =>
        {
            var c = ParseColor(text.Text);
            if (c.HasValue)
            {
                rgb = c.Value;
                byte a = alphaOn ? (byte)alpha : (byte)255;
                return "#" + c.Value.R.ToString("X2") + c.Value.G.ToString("X2") + c.Value.B.ToString("X2")
                    + (alphaOn ? a.ToString("X2") : string.Empty);
            }

            return text.Text.Trim();
        });
    }

    private static void ApplyColor(Border preview, TextBox text, System.Windows.Media.Color c, int alpha)
    {
        preview.Background = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromArgb((byte)alpha, c.R, c.G, c.B));
        text.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    }

    private static string OpacityText(int alpha) => $"不透明度 {Math.Round(alpha * 100.0 / 255)}%";

   /// <summary>
   /// 解析颜色支持：#RGB / #RRGGBB / #RRGGBBAA（alpha 忽略，仅校验 RGB 合法）/ 命名颜色。
   /// 返回 null 表示无法解析（非法颜色）。
   /// </summary>
    private static System.Windows.Media.Color? ParseColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        string t = s.Trim().TrimStart('#');
        if (t.Length == 3)
        {
            t = string.Concat(t[0], t[0], t[1], t[1], t[2], t[2]);
        }

        if (t.Length == 6 || t.Length == 8)
        {
            if (uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            {
   // 6 位：RRGGBB；8 位：按 RRGGBBAA 解析（与我们输出格式一致），alpha 忽略
                return t.Length == 6
                    ? System.Windows.Media.Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
                    : System.Windows.Media.Color.FromRgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
            }

            return null;
        }

        try
        {
            return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(s.Trim());
        }
        catch
        {
            return null;
        }
    }

   /// <summary>
   /// 解析默认颜色，并提取透明度（仅 #RRGGBBAA 形式才取 alpha，其余默认 255）。
   /// 解析失败则 rgb=Black、alpha=255（不阻断表单构建）。
   /// </summary>
    private static void ParseColorAlpha(string? s, out System.Windows.Media.Color rgb, out int alpha)
    {
        rgb = System.Windows.Media.Colors.Black;
        alpha = 255;
        if (string.IsNullOrWhiteSpace(s))
        {
            return;
        }

        string t = s.Trim().TrimStart('#');
        if (t.Length == 3)
        {
            t = string.Concat(t[0], t[0], t[1], t[1], t[2], t[2]);
        }

        if (t.Length == 8)
        {
            if (uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            {
                rgb = System.Windows.Media.Color.FromRgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
                alpha = (byte)v;
                return;
            }
        }
        else if (t.Length == 6)
        {
            if (uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            {
                rgb = System.Windows.Media.Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
                alpha = 255;
                return;
            }
        }

        try
        {
            rgb = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(s.Trim());
            alpha = 255;
        }
        catch
        {
   // 解析失败，保持默认
        }
    }

    private void TryConfirm()
    {
        bool allOk = true;
        foreach (var e in _entries)
        {
            e.ClearError();
            string value = e.Getter();
            string? err = Validate(e.Field, value);
            if (err is not null)
            {
                allOk = false;
                e.ErrorTb.Text = err;
                e.ErrorTb.Visibility = Visibility.Visible;
                if (e.Control is System.Windows.Controls.Control c)
                {
                    c.BorderBrush = System.Windows.Media.Brushes.Red;
                    c.BorderThickness = new Thickness(1);
                }
            }
        }

        if (!allOk)
        {
            return;
        }

        Confirmed = true;
        Values.Clear();
        foreach (var e in _entries)
        {
            Values[e.Field.Name] = e.Getter();
        }

        DialogResult = true;
        Close();
    }

    private static string? Validate(FormField f, string value)
    {
        bool empty = string.IsNullOrWhiteSpace(value);

        if (f.Type == "checkbox")
        {
            if (f.Required && value != "true")
            {
                return "请勾选此项";
            }

            return null;
        }

        if (empty)
        {
            if (f.Required)
            {
                return "此项为必填";
            }

   // 非必填且为空，跳过其余校验
            return null;
        }

        if (f.Type == "number")
        {
            if (!double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out double num))
            {
                return "请输入数字";
            }

            if (!string.IsNullOrWhiteSpace(f.Min) &&
                double.TryParse(f.Min, NumberStyles.Any, CultureInfo.InvariantCulture, out double min) &&
                num < min)
            {
                return $"不能小于 {f.Min}";
            }

            if (!string.IsNullOrWhiteSpace(f.Max) &&
                double.TryParse(f.Max, NumberStyles.Any, CultureInfo.InvariantCulture, out double max) &&
                num > max)
            {
                return $"不能大于 {f.Max}";
            }
        }

        if (f.Type == "color")
        {
   // 非空但需要是合法颜色（#RRGGBB / 颜色名）；为空由上面的必填逻辑处理。
            if (!string.IsNullOrWhiteSpace(value) && ParseColor(value) is null)
            {
                return "颜色格式无效（例如 #FF8800 或 Red）";
            }
        }

        return null;
    }

}

/// <summary>自定义窗口/表单模块：弹出一个多字段输入窗口，把各字段值输出到同名变量，并输出 ok（是否点了确定）。</summary>
internal sealed class CustomFormModule : IActionModule
{
    public string Type => "CustomForm";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        var fields = ParseFields(ctx.GetParam("fields"));
        if (fields.Count == 0)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = "fields 为空或解析失败";
            ctx.Notify?.Invoke("自定义窗口：未提供有效的 fields 定义（JSON 数组）");
            return Task.FromResult(r);
        }

        string title = ctx.GetParam("title", "输入");
        string submit = ctx.GetParam("submitText", "确定");
        string cancel = ctx.GetParam("cancelText", "取消");

        bool confirmed = false;
        var values = new Dictionary<string, string>();

        if (Application.Current is not null)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                var win = new CustomFormWindow(title, fields, submit, cancel);
                if (win.ShowDialog() == true)
                {
                    confirmed = win.Confirmed;
                    foreach (var kv in win.Values)
                    {
                        values[kv.Key] = kv.Value;
                    }
                }
            });
        }

        r.Outputs["ok"] = confirmed;
        foreach (var kv in values)
        {
            r.Outputs[kv.Key] = kv.Value;
        }

        return Task.FromResult(r);
    }

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static List<FormField> ParseFields(string raw)
    {
        var list = new List<FormField>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return list;
        }

        try
        {
            var fields = JsonSerializer.Deserialize<List<FormField>>(raw, _jsonOpts);
            if (fields is not null)
            {
                foreach (var f in fields)
                {
                    if (!string.IsNullOrEmpty(f.Name))
                    {
                        f.Type = (f.Type ?? "text").ToLowerInvariant();
                        list.Add(f);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"CustomForm 解析 fields 失败：{ex.Message}");
        }

        return list;
    }
}
