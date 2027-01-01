using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using RotoPad.App.Infrastructure;

// WinForms + WPF 共存（全局 using 含 System.Windows.Forms）导致同名类型歧义，显式指向 WPF 类型
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;
using RepeatButton = System.Windows.Controls.Primitives.RepeatButton;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseWheelEventArgs = System.Windows.Input.MouseWheelEventArgs;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;

namespace RotoPad.App.Controls;

/// <summary>
/// 数字步进输入框（NumericUpDown）：文本框 + 「− / +」步进按钮。
/// 参考 MaterialDesignInXamlToolkit 的交互形态自行实现（未引用其程序集，也未复用其代码）：
/// <list type="bullet">
/// <item>范围限制：<see cref="Minimum"/> / <see cref="Maximum"/>（NaN = 不限制）；越界输入/粘贴拦截，失焦/回车钳制，值本身也被强制约束在范围内。</item>
/// <item>数值类型：<see cref="Kind"/>（正整数 / 非负整数 / 整数 / 正小数 / 小数），复用 <see cref="NumericInput"/> 的字符过滤与粘贴拦截逻辑。</item>
/// <item>步进幅度：<see cref="Step"/>（默认 1，如轮盘尺寸 20、超时取消 500、中键呼出延迟 50）。</item>
/// <item>交互：点击或按住「− / +」连续步进、↑/↓ 方向键步进、获得焦点时滚轮步进；
/// 非法字符无法输入、无法粘贴，输入法被禁用（防止全角数字混入）。</item>
/// </list>
/// 模板约定：PART_TextBox（内部 TextBox）、PART_UpButton / PART_DownButton（RepeatButton）。
/// </summary>
public class NumericUpDown : Control
{
    private const double Epsilon = 1e-9;

    /// <summary>当前数值（默认双向绑定）。范围由 <see cref="Minimum"/> / <see cref="Maximum"/> 强制约束。</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(
            0d,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnValueChanged,
            CoerceValueCallback));

    /// <summary>允许的最小值；NaN（默认）表示不限制下限。</summary>
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum),
        typeof(double),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(double.NaN, OnRangeChanged));

    /// <summary>允许的最大值；NaN（默认）表示不限制上限。</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum),
        typeof(double),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(double.NaN, OnRangeChanged));

    /// <summary>步进调整幅度（每次点击按钮 / 方向键 / 滚轮变化的量）；默认 1，必须大于 0。</summary>
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step),
        typeof(double),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(1d, null, CoerceStepCallback));

    /// <summary>数值类型（正整数 / 非负整数 / 整数 / 正小数 / 小数）。默认整数（可负）。</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(NumericInputKind),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(NumericInputKind.Integer, OnKindChanged));

    /// <summary>小数显示格式（如 "0.##"）；留空时整数按整数显示、小数按最多 4 位小数显示。</summary>
    public static readonly DependencyProperty FormatStringProperty = DependencyProperty.Register(
        nameof(FormatString),
        typeof(string),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(string.Empty, OnFormatChanged));

    /// <summary>获得键盘焦点时是否允许鼠标滚轮调整数值（默认允许）。</summary>
    public static readonly DependencyProperty AllowChangeOnScrollProperty = DependencyProperty.Register(
        nameof(AllowChangeOnScroll),
        typeof(bool),
        typeof(NumericUpDown),
        new FrameworkPropertyMetadata(true));

    private TextBox? _textBox;
    private RepeatButton? _upButton;
    private RepeatButton? _downButton;

    /// <summary>正在由代码写入文本框，忽略 TextChanged 回写。</summary>
    private bool _syncingText;

    /// <summary>正在由用户输入回写 Value，避免 Value 回调改写用户正在编辑的文本（如 "2."）。</summary>
    private bool _syncingFromEditor;

    /// <summary>文本框内容自上次由 Value 刷新后是否被用户改过；步进前只解析用户改过的文本，避免把格式化后的舍入文本写回 Value。</summary>
    private bool _editorModified;

    /// <summary>Value 变化（含用户输入、按钮步进、绑定来源更新）。</summary>
    public event EventHandler? ValueChanged;

    static NumericUpDown()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NumericUpDown),
            new FrameworkPropertyMetadata(typeof(NumericUpDown)));
    }

    public NumericUpDown()
    {
        // 焦点交给模板内的文本框；控件本身不参与 Tab 停靠，避免「焦点停在按钮上而不是输入框」
        Focusable = false;
        IsTabStop = false;
    }

    /// <summary>当前数值。</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>允许的最小值；NaN 表示不限制。</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>允许的最大值；NaN 表示不限制。</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>步进调整幅度（必须大于 0）。</summary>
    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    /// <summary>数值类型。</summary>
    public NumericInputKind Kind
    {
        get => (NumericInputKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>小数显示格式（如 "0.##"）；留空用内置格式。</summary>
    public string FormatString
    {
        get => (string)GetValue(FormatStringProperty);
        set => SetValue(FormatStringProperty, value);
    }

    /// <summary>获得焦点时是否允许滚轮调整（默认允许）。</summary>
    public bool AllowChangeOnScroll
    {
        get => (bool)GetValue(AllowChangeOnScrollProperty);
        set => SetValue(AllowChangeOnScrollProperty, value);
    }

    /// <summary>是否已到下限（当前值不大于 Minimum）。</summary>
    public bool IsAtMinimum => !double.IsNaN(Minimum) && Value <= Minimum + Epsilon;

    /// <summary>是否已到上限（当前值不小于 Maximum）。</summary>
    public bool IsAtMaximum => !double.IsNaN(Maximum) && Value >= Maximum - Epsilon;

    /// <summary>数值加一个步进（不超过 Maximum）。</summary>
    public void Increase() => ApplyStep(1);

    /// <summary>数值减一个步进（不低于 Minimum）。</summary>
    public void Decrease() => ApplyStep(-1);

    /// <summary>把数值钳制到 [minimum, maximum]；NaN 表示该侧不限制。</summary>
    public static double ClampToRange(double value, double minimum, double maximum)
    {
        if (!double.IsNaN(minimum) && value < minimum)
        {
            value = minimum;
        }

        if (!double.IsNaN(maximum) && value > maximum)
        {
            value = maximum;
        }

        return value;
    }

    /// <summary>是否为整数类型（需要取整显示/运算）。</summary>
    public static bool IsIntegerKind(NumericInputKind kind)
        => kind is NumericInputKind.PositiveInteger or NumericInputKind.NonNegativeInteger or NumericInputKind.Integer;

    /// <summary>按数值类型与格式把数值格式化为文本（不含千分位，固定 InvariantCulture）。</summary>
    public static string FormatValue(double value, NumericInputKind kind, string? formatString = null)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            value = 0;
        }

        if (IsIntegerKind(kind))
        {
            // 直接按 "0" 格式化 double，避免强转 long 时超大值饱和成 long.MaxValue（如 1e20）。
            return Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        }

        string fmt = string.IsNullOrWhiteSpace(formatString) ? "0.####" : formatString!;
        return value.ToString(fmt, CultureInfo.InvariantCulture);
    }

    /// <summary>解析文本为数值，并按 <see cref="NumericInputKind"/> 校验字符规则（空串、非法字符返回 false）。</summary>
    public static bool TryParseValue(string? text, NumericInputKind kind, out double value)
    {
        value = 0;
        string s = (text ?? string.Empty).Trim();
        if (s.Length == 0 || !NumericInput.IsValidText(s, kind))
        {
            return false;
        }

        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!double.TryParse(s, style, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>
    /// 在当前值上加 <paramref name="delta"/> 并取整到边界范围内。
    /// 小数按步进/当前值的小数位数对齐，避免 0.1 + 0.05 变成 0.15000000000000002。
    /// </summary>
    public static double StepValue(double current, double delta, double minimum, double maximum, NumericInputKind kind)
    {
        double next = current + delta;
        if (IsIntegerKind(kind))
        {
            next = Math.Round(next, MidpointRounding.AwayFromZero);
        }
        else
        {
            int decimals = Math.Clamp(Math.Max(DecimalPlaces(delta), DecimalPlaces(current)), 0, 6);
            if (decimals > 0)
            {
                next = Math.Round(next, decimals, MidpointRounding.AwayFromZero);
            }
        }

        return ClampToRange(next, minimum, maximum);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        DetachEditor();
        DetachButtons();

        _textBox = GetTemplateChild("PART_TextBox") as TextBox;
        _upButton = GetTemplateChild("PART_UpButton") as RepeatButton;
        _downButton = GetTemplateChild("PART_DownButton") as RepeatButton;

        if (_textBox is not null)
        {
            // 先挂 NumericInput（字符过滤/粘贴拦截/输入法禁用/失焦归一化），再挂本控件的提交处理器
            NumericInput.SetMin(_textBox, Minimum);
            NumericInput.SetMax(_textBox, Maximum);
            NumericInput.SetKind(_textBox, Kind);
            HookEditor(_textBox);
            UpdateTextFromValue(force: true);
        }

        if (_upButton is not null)
        {
            _upButton.Click += OnIncreaseClick;
        }

        if (_downButton is not null)
        {
            _downButton.Click += OnDecreaseClick;
        }

        UpdateButtonStates();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled || !AllowChangeOnScroll || _textBox is null || !_textBox.IsKeyboardFocused || e.Delta == 0)
        {
            return;
        }

        if (e.Delta > 0)
        {
            Increase();
        }
        else
        {
            Decrease();
        }

        e.Handled = true;
    }

    private static object CoerceValueCallback(DependencyObject d, object baseValue)
        => ((NumericUpDown)d).NormalizeValue((double)baseValue);

    private static object CoerceStepCallback(DependencyObject d, object baseValue)
    {
        double step = (double)baseValue;
        return double.IsNaN(step) || double.IsInfinity(step) || step <= 0 ? 1d : step;
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (NumericUpDown)d;
        if (!control._syncingFromEditor && control._textBox is not null)
        {
            control.UpdateTextFromValue(force: false);
        }

        control.UpdateButtonStates();
        control.ValueChanged?.Invoke(control, EventArgs.Empty);
    }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (NumericUpDown)d;
        // 范围变化后把当前值拉回范围内（可能触发 Value 变化与文本刷新）
        control.CoerceValue(ValueProperty);

        if (control._textBox is not null)
        {
            NumericInput.SetMin(control._textBox, control.Minimum);
            NumericInput.SetMax(control._textBox, control.Maximum);
        }

        control.UpdateButtonStates();
    }

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (NumericUpDown)d;
        control.CoerceValue(ValueProperty);

        if (control._textBox is not null)
        {
            TextBox tb = control._textBox;
            // NumericInput.SetKind 会重挂它的处理器；本控件处理器先摘再挂，保证提交逻辑始终排在归一化之后
            control.UnhookEditor(tb);
            NumericInput.SetKind(tb, NumericInputKind.None);
            NumericInput.SetMin(tb, control.Minimum);
            NumericInput.SetMax(tb, control.Maximum);
            NumericInput.SetKind(tb, control.Kind);
            control.HookEditor(tb);
            control.UpdateTextFromValue(force: true);
        }

        control.UpdateButtonStates();
    }

    private static void OnFormatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (NumericUpDown)d;
        if (control._textBox is not null && !control._textBox.IsKeyboardFocused)
        {
            control.UpdateTextFromValue(force: true);
        }
    }

    private double NormalizeValue(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            value = 0;
        }

        if (IsIntegerKind(Kind))
        {
            value = Math.Round(value, MidpointRounding.AwayFromZero);
        }

        return ClampToRange(value, Minimum, Maximum);
    }

    private double EffectiveStep
    {
        get
        {
            double step = Step;
            return double.IsNaN(step) || double.IsInfinity(step) || step <= 0 ? 1d : step;
        }
    }

    private void ApplyStep(int direction)
    {
        if (_editorModified)
        {
            CommitTextFromEditor(restoreOnEmpty: false);
        }

        double next = StepValue(Value, EffectiveStep * direction, Minimum, Maximum, Kind);
        if (Math.Abs(next - Value) > Epsilon)
        {
            SetCurrentValue(ValueProperty, next);
        }

        // 到达边界导致值未变化时，也要把文本刷成规范格式（例如把半截/越界输入纠正过来）
        UpdateTextFromValue(force: true);
        UpdateButtonStates();
    }

    private void OnIncreaseClick(object sender, RoutedEventArgs e) => Increase();

    private void OnDecreaseClick(object sender, RoutedEventArgs e) => Decrease();

    private void OnEditorTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingText || _textBox is null)
        {
            return;
        }

        _editorModified = true;
        TextBox tb = _textBox;
        string text = (tb.Text ?? string.Empty).Trim();
        if (TryParseValue(text, Kind, out double parsed) && IsWithinRange(parsed))
        {
            _syncingFromEditor = true;
            try
            {
                SetCurrentValue(ValueProperty, parsed);
            }
            finally
            {
                _syncingFromEditor = false;
            }
        }

        UpdateButtonStates();
    }

    private void OnEditorLostFocus(object sender, RoutedEventArgs e)
    {
        // NumericInput 的失焦归一化先执行（越界钳制 / 非法恢复 / 整数去前导 0），这里提交最终值并格式化
        CommitTextFromEditor(restoreOnEmpty: true);
        UpdateButtonStates();
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up:
                Increase();
                e.Handled = true;
                break;
            case Key.Down:
                Decrease();
                e.Handled = true;
                break;
            case Key.Enter:
                CommitTextFromEditor(restoreOnEmpty: true);
                break;
        }
    }

    /// <summary>把文本框当前内容解析、钳制后写回 Value（用于失焦/回车/步进前同步）。</summary>
    private void CommitTextFromEditor(bool restoreOnEmpty)
    {
        if (_textBox is null)
        {
            return;
        }

        string text = (_textBox.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            if (restoreOnEmpty)
            {
                UpdateTextFromValue(force: true);
            }

            return;
        }

        if (TryParseValue(text, Kind, out double parsed))
        {
            double normalized = NormalizeValue(parsed);
            if (Math.Abs(normalized - Value) > Epsilon)
            {
                SetCurrentValue(ValueProperty, normalized);
            }
        }

        UpdateTextFromValue(force: true);
    }

    private bool IsWithinRange(double value)
        => (double.IsNaN(Minimum) || value >= Minimum - Epsilon)
           && (double.IsNaN(Maximum) || value <= Maximum + Epsilon);

    /// <summary>
    /// 用 Value 刷新文本框显示。<paramref name="force"/> 为 false 时，若用户正在编辑且文本与 Value 等值
    /// （例如输入到 "2." 中间态），不打断输入。
    /// </summary>
    private void UpdateTextFromValue(bool force)
    {
        if (_textBox is null)
        {
            return;
        }

        string formatted = FormatValue(Value, Kind, FormatString);
        if (!force
            && _textBox.IsKeyboardFocused
            && TryParseValue(_textBox.Text, Kind, out double typed)
            && Math.Abs(typed - Value) <= Epsilon)
        {
            return;
        }

        if (string.Equals(_textBox.Text, formatted, StringComparison.Ordinal))
        {
            _editorModified = false;
            return;
        }

        _syncingText = true;
        try
        {
            _textBox.Text = formatted;
            _editorModified = false;
            if (_textBox.IsKeyboardFocused)
            {
                _textBox.CaretIndex = formatted.Length;
            }
        }
        finally
        {
            _syncingText = false;
        }
    }

    private void UpdateButtonStates()
    {
        if (_upButton is not null)
        {
            _upButton.IsEnabled = !IsAtMaximum;
        }

        if (_downButton is not null)
        {
            _downButton.IsEnabled = !IsAtMinimum;
        }
    }

    private void HookEditor(TextBox tb)
    {
        tb.TextChanged += OnEditorTextChanged;
        tb.LostFocus += OnEditorLostFocus;
        tb.PreviewKeyDown += OnEditorPreviewKeyDown;
    }

    private void UnhookEditor(TextBox tb)
    {
        tb.TextChanged -= OnEditorTextChanged;
        tb.LostFocus -= OnEditorLostFocus;
        tb.PreviewKeyDown -= OnEditorPreviewKeyDown;
    }

    private void DetachEditor()
    {
        if (_textBox is null)
        {
            return;
        }

        UnhookEditor(_textBox);
        NumericInput.SetKind(_textBox, NumericInputKind.None);
        _textBox = null;
        _editorModified = false;
    }

    private void DetachButtons()
    {
        if (_upButton is not null)
        {
            _upButton.Click -= OnIncreaseClick;
            _upButton = null;
        }

        if (_downButton is not null)
        {
            _downButton.Click -= OnDecreaseClick;
            _downButton = null;
        }
    }

    private static int DecimalPlaces(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        string s = Math.Abs(value).ToString("0.######", CultureInfo.InvariantCulture);
        int dot = s.IndexOf('.');
        return dot < 0 ? 0 : s.Length - dot - 1;
    }
}
