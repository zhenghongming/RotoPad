using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

// WinForms + WPF 共存导致同名类型歧义，显式指向 WPF 类型
using TextBox = System.Windows.Controls.TextBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using DataObject = System.Windows.DataObject;
using DataFormats = System.Windows.DataFormats;

namespace RotoPad.App.Infrastructure;

/// <summary>数字输入框允许的字符规则。</summary>
public enum NumericInputKind
{
    /// <summary>不限制（默认）。</summary>
    None = 0,

    /// <summary>正整数：只能输入 1-9 开头、后续 0-9 的数字（不接受 0、负号、小数点、前导 0）。</summary>
    PositiveInteger,

    /// <summary>非负整数：只能输入 0-9（允许 0）。</summary>
    NonNegativeInteger,

    /// <summary>整数：允许可选的负号 + 数字（如 -1）。</summary>
    Integer,

    /// <summary>正小数：无符号数字，最多一个小数点（允许输入 0.05；具体下限由 Min 约束）。</summary>
    PositiveDecimal,

    /// <summary>一般小数：可选负号 + 数字 + 最多一个小数点（如自定义表单的数字字段）。</summary>
    Decimal
}

/// <summary>
/// 数字输入框行为：在按键输入、粘贴、拖放阶段就拦截非法字符，
/// 避免设置页的数字输入框能敲进 "5a6C" / "200ab0" / "3a0" 这类内容（保存时 TryParse 失败被静默忽略，
/// 用户以为改了实际没生效）。同时禁用输入法，防止中文全角字符混入。
///
/// 用法：在 TextBox 上加 <c>inf:NumericInput.Kind="PositiveInteger"</c>，
/// 有范围限制的再配 <c>inf:NumericInput.Min="1" Max="44"</c>（默认 NaN = 不限制）。
/// 范围约束分两层：
/// <list type="bullet">
/// <item>输入阶段：超过 Max 的输入（含粘贴）直接拦截，如容差 1–44 无法敲出 45/440124；
/// 下限为正数时允许逐位输入前缀（输入 300 需先敲 "3"），下限为负数时（如 -1）越界直接拦截。</item>
/// <item>失焦/回车提交阶段（<see cref="Normalize"/>）：低于 Min 或高于 Max 的值钳制到边界，
/// 半截内容（如孤立的 "-"）恢复为上一次合法值；整数类型顺带去掉前导 0（"05" → "5"）。</item>
/// </list>
/// 空串始终允许（编辑过程中可清空；可选项如 Cron 步长也允许留空）。
/// </summary>
public static class NumericInput
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind",
        typeof(NumericInputKind),
        typeof(NumericInput),
        new PropertyMetadata(NumericInputKind.None, OnKindChanged));

    /// <summary>允许的最小值；NaN 表示不限制下限。</summary>
    public static readonly DependencyProperty MinProperty = DependencyProperty.RegisterAttached(
        "Min",
        typeof(double),
        typeof(NumericInput),
        new PropertyMetadata(double.NaN, OnBoundsChanged));

    /// <summary>允许的最大值；NaN 表示不限制上限。</summary>
    public static readonly DependencyProperty MaxProperty = DependencyProperty.RegisterAttached(
        "Max",
        typeof(double),
        typeof(NumericInput),
        new PropertyMetadata(double.NaN, OnBoundsChanged));

    /// <summary>最近一次合法的完整数值文本，用于失焦时恢复半截/非法内容。</summary>
    private static readonly DependencyProperty LastValidTextProperty = DependencyProperty.RegisterAttached(
        "LastValidText",
        typeof(string),
        typeof(NumericInput),
        new PropertyMetadata(string.Empty));

    public static void SetKind(DependencyObject element, NumericInputKind value)
        => element.SetValue(KindProperty, value);

    public static NumericInputKind GetKind(DependencyObject element)
        => (NumericInputKind)element.GetValue(KindProperty);

    public static void SetMin(DependencyObject element, double value)
        => element.SetValue(MinProperty, value);

    public static double GetMin(DependencyObject element)
        => (double)element.GetValue(MinProperty);

    public static void SetMax(DependencyObject element, double value)
        => element.SetValue(MaxProperty, value);

    public static double GetMax(DependencyObject element)
        => (double)element.GetValue(MaxProperty);

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb)
        {
            return;
        }

        // 先移除旧订阅，避免属性重复赋值时处理器叠加
        tb.PreviewTextInput -= OnPreviewTextInput;
        tb.PreviewKeyDown -= OnPreviewKeyDown;
        tb.TextChanged -= OnTextChanged;
        tb.LostFocus -= OnLostFocus;
        DataObject.RemovePastingHandler(tb, OnPasting);

        if ((NumericInputKind)e.NewValue == NumericInputKind.None)
        {
            tb.SetValue(LastValidTextProperty, string.Empty);
            return;
        }

        tb.PreviewTextInput += OnPreviewTextInput;
        tb.PreviewKeyDown += OnPreviewKeyDown;
        tb.TextChanged += OnTextChanged;
        tb.LostFocus += OnLostFocus;
        DataObject.AddPastingHandler(tb, OnPasting);

        // 禁用输入法（中文输入法/全角数字会绕过普通字符校验）并禁止拖入任意文本
        InputMethod.SetIsInputMethodEnabled(tb, false);
        tb.AllowDrop = false;

        RecordIfValid(tb);
    }

    private static void OnBoundsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox tb && GetKind(tb) != NumericInputKind.None)
        {
            RecordIfValid(tb);
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb)
        {
            return;
        }

        if (e.Key == Key.Space)
        {
            e.Handled = true;
            return;
        }

        // 回车提交前先归一化（失焦前就按回车触发默认按钮时也能拿到钳制后的值）
        if (e.Key == Key.Enter)
        {
            Normalize(tb);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not TextBox tb)
        {
            return;
        }

        NumericInputKind kind = GetKind(tb);
        if (kind == NumericInputKind.None)
        {
            return;
        }

        if (!IsValidAfterInput(tb, e.Text, kind))
        {
            e.Handled = true;
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            RecordIfValid(tb);
        }
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            Normalize(tb);
        }
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox tb)
        {
            return;
        }

        NumericInputKind kind = GetKind(tb);
        if (kind == NumericInputKind.None)
        {
            return;
        }

        string? pasted = null;
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            pasted = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        }
        else if (e.DataObject.GetDataPresent(DataFormats.Text))
        {
            pasted = e.DataObject.GetData(DataFormats.Text) as string;
        }

        string trimmed = (pasted ?? string.Empty).Trim();
        if (trimmed.Length == 0 || !IsValidText(trimmed, kind) || !IsValidAfterInput(tb, trimmed, kind))
        {
            e.CancelCommand();
            return;
        }

        // 去掉首尾空白后再粘入
        e.DataObject = new DataObject(DataFormats.UnicodeText, trimmed);
    }

    /// <summary>
    /// 失焦/回车时归一化文本框：越界钳制到 Min/Max，半截内容恢复为上一次合法值，
    /// 整数去前导 0；空串保持为空（可选项允许留空）。
    /// </summary>
    public static void Normalize(TextBox tb)
    {
        NumericInputKind kind = GetKind(tb);
        if (kind == NumericInputKind.None)
        {
            return;
        }

        double min = GetMin(tb);
        double max = GetMax(tb);
        string text = (tb.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (!IsValidText(text, kind) || !TryParseValue(text, out double value))
        {
            string last = (string)tb.GetValue(LastValidTextProperty) ?? string.Empty;
            if (last.Length > 0)
            {
                tb.Text = last;
            }

            return;
        }

        if (!double.IsNaN(min) && value < min)
        {
            tb.Text = FormatBound(min, kind);
            return;
        }

        if (!double.IsNaN(max) && value > max)
        {
            tb.Text = FormatBound(max, kind);
            return;
        }

        // 整数类型归一化（如 "05" → "5"）；小数保留用户输入形式
        if (kind is NumericInputKind.PositiveInteger or NumericInputKind.NonNegativeInteger or NumericInputKind.Integer)
        {
            string canonical = Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
            if (!string.Equals(text, canonical, StringComparison.Ordinal))
            {
                tb.Text = canonical;
            }
        }
    }

    private static void RecordIfValid(TextBox tb)
    {
        NumericInputKind kind = GetKind(tb);
        if (kind == NumericInputKind.None)
        {
            return;
        }

        string text = (tb.Text ?? string.Empty).Trim();
        if (text.Length == 0 || !IsValidText(text, kind) || !TryParseValue(text, out double value))
        {
            return;
        }

        double min = GetMin(tb);
        double max = GetMax(tb);
        if ((!double.IsNaN(min) && value < min) || (!double.IsNaN(max) && value > max))
        {
            return;
        }

        tb.SetValue(LastValidTextProperty, text);
    }

    private static string FormatBound(double value, NumericInputKind kind)
        => kind is NumericInputKind.PositiveInteger or NumericInputKind.NonNegativeInteger or NumericInputKind.Integer
            ? Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>把 <paramref name="input"/> 插入文本框当前选区后，结果是否仍符合规则与范围。</summary>
    public static bool IsValidAfterInput(TextBox tb, string? input, NumericInputKind kind)
        => IsValidAfterInput(tb.Text ?? string.Empty, tb.SelectionStart, tb.SelectionLength, input, kind, GetMin(tb), GetMax(tb));

    /// <summary>无范围约束的选区插入校验（纯逻辑，便于离线测试）。</summary>
    public static bool IsValidAfterInput(
        string current, int selectionStart, int selectionLength, string? input, NumericInputKind kind)
        => IsValidAfterInput(current, selectionStart, selectionLength, input, kind, double.NaN, double.NaN);

    /// <summary>带范围约束的选区插入校验（纯逻辑，便于离线测试）。</summary>
    public static bool IsValidAfterInput(
        string current, int selectionStart, int selectionLength, string? input, NumericInputKind kind, double min, double max)
    {
        current ??= string.Empty;
        string insert = input ?? string.Empty;
        if (insert.Length == 0)
        {
            return true;
        }

        int start = Math.Clamp(selectionStart, 0, current.Length);
        int length = Math.Clamp(selectionLength, 0, current.Length - start);
        string candidate = current[..start] + insert + current[(start + length)..];
        if (!IsValidText(candidate, kind))
        {
            return false;
        }

        return IsWithinInputBounds(candidate, min, max);
    }

    private static bool IsWithinInputBounds(string candidate, double min, double max)
    {
        if (double.IsNaN(min) && double.IsNaN(max))
        {
            return true;
        }

        // 中间态（如单独 "-"）无法解析为数值，先放行，失焦/回车时由 Normalize 处理
        if (!TryParseValue(candidate, out double value))
        {
            return true;
        }

        if (!double.IsNaN(max) && value > max)
        {
            return false;
        }

        // 下限为负时（如整数 -1），继续追加数字只会更小，越界可直接拦截；
        // 下限为正时需允许逐位输入前缀（输入 300 必须先能敲 "3"），失焦时再钳制到 Min。
        if (!double.IsNaN(min) && min < 0 && value < min)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 文本是否满足对应数字规则（纯逻辑，便于离线测试）。
    /// 空串视为允许（编辑过程中可暂时清空；保存时由调用方校验/回退）。
    /// </summary>
    public static bool IsValidText(string? text, NumericInputKind kind)
    {
        string s = text ?? string.Empty;
        if (s.Length == 0)
        {
            return true;
        }

        return kind switch
        {
            NumericInputKind.PositiveInteger => IsPositiveInteger(s),
            NumericInputKind.NonNegativeInteger => IsDigits(s),
            NumericInputKind.Integer => IsInteger(s),
            NumericInputKind.PositiveDecimal => IsDecimal(s, allowSign: false),
            NumericInputKind.Decimal => IsDecimal(s, allowSign: true),
            _ => true
        };
    }

    private static bool TryParseValue(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        return double.TryParse(text, style, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsDigits(string s)
    {
        foreach (char c in s)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPositiveInteger(string s)
    {
        if (s.Length == 0 || s[0] < '1' || s[0] > '9')
        {
            return false;
        }

        return IsDigits(s);
    }

    private static bool IsInteger(string s)
    {
        // 允许单独输入 "-" 作为中间态，等待后续数字
        if (s == "-")
        {
            return true;
        }

        int start = s[0] == '-' ? 1 : 0;
        return start < s.Length && IsDigits(s[start..]);
    }

    private static bool IsDecimal(string s, bool allowSign)
    {
        if (allowSign && s == "-")
        {
            return true;
        }

        int i = allowSign && s[0] == '-' ? 1 : 0;
        bool seenDigit = false;
        bool seenDot = false;
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (c >= '0' && c <= '9')
            {
                seenDigit = true;
            }
            else if (c == '.' && !seenDot)
            {
                seenDot = true;
            }
            else
            {
                return false;
            }
        }

        // 必须至少有一位数字（"." / "-." 不算合法）
        return seenDigit;
    }
}
