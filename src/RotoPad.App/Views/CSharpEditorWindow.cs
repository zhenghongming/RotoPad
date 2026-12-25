using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Text;
using Border = System.Windows.Controls.Border;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using RichTextBox = System.Windows.Controls.RichTextBox;

namespace RotoPad.App.Views;

/// <summary>
/// C# 代码编辑对话框：带行号 + 语法高亮的多行编辑器，用于编辑组合动作里的
/// 「运行 C# 脚本 / C# 表达式」参数（以及任何 <see cref="RotoPad.Core.Engine.ParamSpec.Language"/> = csharp 的参数）。
///
/// 为什么不用 AvalonEdit：本项目坚持零外部依赖、离线可跑；而组合动作的脚本通常几十行，
/// 只需要「关键字/类型/字符串/数字/注释」五类着色，Core 里的 <see cref="CSharpHighlighter"/>
/// 单遍扫描就够，着色交给 <see cref="TextRange.ApplyPropertyValue"/>（WPF 会自动拆 Run，不破坏光标与选区）。
///
/// 关键实现约束：
/// - 只做**着色**，不做语法校验（编译错误由 Roslyn 执行时报出）。
/// - 中文输入法组字期间（TextInputStart ~ TextInput）跳过重着色，否则重写格式会打断组字。
/// - 粘贴一律转成纯文本，避免把外部富文本样式带进文档（否则行号与段落结构会乱）。
/// - 关闭自动换行时用 <see cref="FlowDocument.PageWidth"/> 撑宽实现横向滚动（RichTextBox 唯一可行做法）。
/// </summary>
public sealed class CSharpEditorWindow : Window
{
   // ---- 配色（对照 Visual Studio 浅色主题）----
   // 语法高亮配色随界面深浅色调切换（浅色沿用原 VS 风格；深色使用暗色代码配色）
    private static bool IsDarkTheme => string.Equals(UiTheme.Current, UiTheme.Dark, StringComparison.OrdinalIgnoreCase);
    private static Brush DefaultBrush => IsDarkTheme ? Freeze(Color.FromRgb(0xE6, 0xED, 0xF3)) : Freeze(Color.FromRgb(0x1E, 0x1E, 0x1E));
    private static Brush KeywordBrush => IsDarkTheme ? Freeze(Color.FromRgb(0x79, 0xC0, 0xFF)) : Freeze(Color.FromRgb(0x00, 0x00, 0xFF));
    private static Brush TypeBrush => IsDarkTheme ? Freeze(Color.FromRgb(0x56, 0xD4, 0xDD)) : Freeze(Color.FromRgb(0x2B, 0x91, 0xAF));
    private static Brush StringBrush => IsDarkTheme ? Freeze(Color.FromRgb(0xFF, 0xA1, 0x98)) : Freeze(Color.FromRgb(0xA3, 0x15, 0x15));
    private static Brush NumberBrush => IsDarkTheme ? Freeze(Color.FromRgb(0xF2, 0xCC, 0x60)) : Freeze(Color.FromRgb(0x09, 0x86, 0x58));
    private static Brush CommentBrush => IsDarkTheme ? Freeze(Color.FromRgb(0x8B, 0x94, 0x9E)) : Freeze(Color.FromRgb(0x00, 0x80, 0x00));
    private static Brush PreprocessorBrush => IsDarkTheme ? Freeze(Color.FromRgb(0xA5, 0xD6, 0xFF)) : Freeze(Color.FromRgb(0x80, 0x80, 0x80));

    private const double EditorFontSize = 13;

    private readonly RichTextBox _rtb;
    private readonly TextBlock _gutter;
    private readonly Canvas _gutterCanvas;
    private readonly CheckBox _wrapBox;
    private readonly DispatcherTimer _timer;

    private bool _composing;
    private bool _highlighting;
    private string _lastText = string.Empty;
    private double _lineHeight = 19.5;

   /// <summary>确定时写入的文本（ShowDialog 返回 true 才有意义）。</summary>
    public string ResultText { get; private set; } = string.Empty;

    public CSharpEditorWindow(string title, string initial)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "编辑 C# 代码" : $"编辑 C# 代码：{title}";
        Width = 1080;
        Height = 780;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Icon = AppIcon.WpfIcon;
        ShowInTaskbar = false;
        UiTheme.Enable(this);

        var grid = new Grid { Margin = new Thickness(10) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

   // ---------- 工具条 ----------
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
        var hint = new TextBlock
        {
            Text = "C# 语法高亮（仅着色，不校验语法）· Tab 缩进 · 粘贴自动转纯文本",
            VerticalAlignment = VerticalAlignment.Center
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        DockPanel.SetDock(hint, Dock.Left);
        bar.Children.Add(hint);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        _wrapBox = new CheckBox
        {
            Content = "自动换行",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            ToolTip = "关闭时超长行横向滚动（推荐，代码更整齐）"
        };
        _wrapBox.Checked += (_, _) => ApplyWrapMode();
        _wrapBox.Unchecked += (_, _) => ApplyWrapMode();
        right.Children.Add(_wrapBox);

        var small = new Button { Content = "A−", Width = 34, Padding = new Thickness(0), ToolTip = "缩小字号" };
        var big = new Button { Content = "A＋", Width = 34, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), ToolTip = "放大字号" };
        small.Click += (_, _) => ChangeFontSize(-1);
        big.Click += (_, _) => ChangeFontSize(+1);
        right.Children.Add(small);
        right.Children.Add(big);

        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        Grid.SetRow(bar, 0);
        grid.Children.Add(bar);

   // ---------- 编辑区：行号 + RichTextBox ----------
        var editorGrid = new Grid();
        editorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        editorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _gutterCanvas = new Canvas();
        _gutter = new TextBlock
        {
            FontFamily = new FontFamily("Consolas, Menlo, Monaco, monospace"),
            FontSize = EditorFontSize,
            TextAlignment = TextAlignment.Right,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = _lineHeight
        };
        _gutter.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        _gutterCanvas.Children.Add(_gutter);

        var gutterBorder = new Border
        {
            BorderThickness = new Thickness(1, 1, 1, 1),
            Padding = new Thickness(0, 4, 6, 0),
            MinWidth = 46,
            ClipToBounds = true,
            Child = _gutterCanvas
        };
        gutterBorder.SetResourceReference(Border.BackgroundProperty, "BgSubtleBrush");
        gutterBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");
        Grid.SetColumn(gutterBorder, 0);
        editorGrid.Children.Add(gutterBorder);

        _rtb = new RichTextBox
        {
            FontFamily = new FontFamily("Consolas, Menlo, Monaco, monospace"),
            FontSize = EditorFontSize,
            AcceptsReturn = true,
            AcceptsTab = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            Foreground = DefaultBrush,
            IsDocumentEnabled = false,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _rtb.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "ThemeBorderBrush");
        _rtb.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "BgSurfaceBrush");
        System.Windows.Controls.SpellCheck.SetIsEnabled(_rtb, false);
        _rtb.Document.PagePadding = new Thickness(0);
        _rtb.Document.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _rtb.Document.LineHeight = _lineHeight;
        _rtb.Document.Blocks.Clear();
        _rtb.Document.Blocks.Add(new Paragraph(new Run(initial ?? string.Empty)) { Margin = new Thickness(0) });
        Grid.SetColumn(_rtb, 1);
        editorGrid.Children.Add(_rtb);

        Grid.SetRow(editorGrid, 1);
        grid.Children.Add(editorGrid);

   // ---------- 按钮 ----------
        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var ok = new Button { Content = "确定", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "取消", Width = 80, IsCancel = true };
        ok.Click += (_, _) =>
        {
            ResultText = PlainText();
            DialogResult = true;
        };
        cancel.Click += (_, _) => DialogResult = false;
        btnPanel.Children.Add(ok);
        btnPanel.Children.Add(cancel);
        Grid.SetRow(btnPanel, 2);
        grid.Children.Add(btnPanel);

        Content = grid;

   // ---------- 事件接线 ----------
   // 中文输入法：组字期间不要重写格式（会打断组字 / 丢候选字）
        TextCompositionManager.AddPreviewTextInputStartHandler(_rtb, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(_rtb, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(_rtb, (_, _) =>
        {
            _composing = false;
            ScheduleHighlight();
        });

   // 粘贴一律纯文本：否则外部富文本会带进 Span/字体，破坏「段落 > Run」的扁平结构
        DataObject.AddPastingHandler(_rtb, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
            {
                e.DataObject = new DataObject(DataFormats.UnicodeText,
                    (string)e.DataObject.GetData(DataFormats.UnicodeText));
            }
        });

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            ApplyHighlight();
        };

        _rtb.TextChanged += (_, _) =>
        {
            UpdateGutter();
            if (!_composing)
            {
                ScheduleHighlight();
            }
        };

   // 构造期就把行号与着色算好：窗口未 Loaded 时（离屏渲染 / 单测）也是最终效果
        UpdateGutter();
        ApplyHighlight();

        Loaded += (_, _) =>
        {
            UpdateGutter();
            ApplyHighlight();
            ApplyWrapMode();   // 此时才有真实视口宽度
            HookScroll();
            _rtb.Focus();
            _rtb.CaretPosition = _rtb.Document.ContentEnd;
        };
    }

   // ==================== 着色 ====================

    private void ScheduleHighlight()
    {
        _timer.Stop();
        _timer.Start();
    }

   /// <summary>取文档纯文本（与 TextRange.Text 同口径，末尾段落分隔符去掉）。</summary>
    private string PlainText()
    {
        string text = new TextRange(_rtb.Document.ContentStart, _rtb.Document.ContentEnd).Text;
        return text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2] : text;
    }

    private void ApplyHighlight()
    {
        if (_highlighting) return;

        var doc = _rtb.Document;
        string text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        if (text == _lastText) return;
        _lastText = text;

        var spans = CSharpHighlighter.Tokenize(text);
        var paragraphs = doc.Blocks.OfType<Paragraph>().ToList();

   // 段落起点的「字符下标」：用 TextRange.Text 实测，避免猜测段落分隔符是 1 个还是 2 个字符
        var bases = new int[paragraphs.Count];
        for (int i = 0; i < paragraphs.Count; i++)
        {
            bases[i] = new TextRange(doc.ContentStart, paragraphs[i].ContentStart).Text.Length;
        }

        _highlighting = true;
        _rtb.BeginChange();
        try
        {
   // 先整体恢复默认色，再逐 span 上色（ApplyPropertyValue 会自动拆分 Run，
   // 不会移动光标 / 破坏选区，比手工重建 Inlines 安全得多）
            new TextRange(doc.ContentStart, doc.ContentEnd)
                .ApplyPropertyValue(TextElement.ForegroundProperty, DefaultBrush);

            foreach (var span in spans)
            {
                var start = PointerAt(paragraphs, bases, span.Start);
                var end = PointerAt(paragraphs, bases, span.End);
                if (start is null || end is null) continue;

                try
                {
                    new TextRange(start, end).ApplyPropertyValue(TextElement.ForegroundProperty, BrushFor(span.Kind));
                }
                catch
                {
   // 个别边界（文档正被编辑）取不到范围就跳过，不影响其它 token
                }
            }
        }
        finally
        {
            _rtb.EndChange();
            _highlighting = false;
        }

        if (!_wrapBox.IsChecked.GetValueOrDefault())
        {
            ApplyWrapMode();
        }
    }

    private static Brush BrushFor(CodeTokenKind kind) => kind switch
    {
        CodeTokenKind.Keyword => KeywordBrush,
        CodeTokenKind.Type => TypeBrush,
        CodeTokenKind.String or CodeTokenKind.Char => StringBrush,
        CodeTokenKind.Number => NumberBrush,
        CodeTokenKind.Comment => CommentBrush,
        CodeTokenKind.Preprocessor => PreprocessorBrush,
        _ => DefaultBrush
    };

   /// <summary>
   /// 字符下标 → TextPointer。按「段落起点下标 + 段内 Run 累加」定位，
   /// 段内偏移直接落在 Run 内，不受段落分隔符长度影响。
   /// </summary>
    private static TextPointer? PointerAt(List<Paragraph> paragraphs, int[] bases, int charIndex)
    {
        if (paragraphs.Count == 0) return null;
        if (charIndex <= 0) return paragraphs[0].ContentStart;

   // 二分找到 charIndex 所属段落（bases 升序）
        int lo = 0, hi = paragraphs.Count - 1, idx = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (bases[mid] <= charIndex)
            {
                idx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        var para = paragraphs[idx];
        int acc = bases[idx];
        foreach (var inline in para.Inlines)
        {
            if (inline is Run run)
            {
                int len = run.Text.Length;
                if (charIndex <= acc + len)
                {
                    return run.ContentStart.GetPositionAtOffset(charIndex - acc);
                }

                acc += len;
            }
            else if (inline is LineBreak)
            {
                if (charIndex <= acc + 1)
                {
                    return inline.ElementStart;
                }

                acc += 1;
            }
        }

   // 落在段落分隔符上（或超出）：交给段落末尾，跨行注释/字符串的着色范围略作对齐即可
        return para.ContentEnd;
    }

   // ==================== 行号 / 换行 / 字号 ====================

    private void UpdateGutter()
    {
        int lines = Math.Max(1, _rtb.Document.Blocks.Count == 0
            ? 1
            : PlainText().Count(c => c == '\n') + 1);

        var sb = new System.Text.StringBuilder(lines * 4);
        for (int i = 1; i <= lines; i++)
        {
            if (i > 1) sb.Append('\n');
            sb.Append(i);
        }

        _gutter.Text = sb.ToString();
        _gutter.LineHeight = _lineHeight;
    }

    private void ApplyWrapMode()
    {
        bool wrap = _wrapBox.IsChecked.GetValueOrDefault();
        if (wrap)
        {
            _rtb.Document.PageWidth = double.NaN;   // NaN = 按视口宽度自动换行
            return;
        }

   // 关闭换行：把 PageWidth 撑到最长行宽度 → 出现横向滚动条而不是折行
        var typeface = new Typeface(_rtb.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double max = 0;
        foreach (var line in PlainText().Split('\n'))
        {
            var ft = new FormattedText(line.TrimEnd('\r'),
                System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, typeface, _rtb.FontSize, Brushes.Black, 1.0);
            max = Math.Max(max, ft.WidthIncludingTrailingWhitespace);
        }

        double viewport = Math.Max(200, _rtb.ActualWidth - 24);
        _rtb.Document.PageWidth = Math.Max(viewport, max + 32);
    }

    private void ChangeFontSize(int delta)
    {
        double size = Math.Clamp(_rtb.FontSize + delta, 10, 28);
        _rtb.FontSize = size;
        _gutter.FontSize = size;
        _lineHeight = Math.Round(size * 1.5, 1);
        _rtb.Document.LineHeight = _lineHeight;
        _gutter.LineHeight = _lineHeight;
        ApplyWrapMode();
    }

   /// <summary>行号随内容垂直滚动：把行号画布整体上移同样的偏移量。</summary>
    private void HookScroll()
    {
        if (_rtb.Template.FindName("PART_ContentHost", _rtb) is not ScrollViewer sv) return;

        sv.ScrollChanged += (_, e) =>
        {
            Canvas.SetTop(_gutter, -e.VerticalOffset);
        };
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
