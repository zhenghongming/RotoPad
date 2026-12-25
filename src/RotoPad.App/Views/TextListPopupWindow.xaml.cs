using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using RotoPad.Core.Text;

// WPF 与 WinForms 同名类型冲突，显式别名
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfSize = System.Windows.Size;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace RotoPad.App.Views;

/// <summary>文本列表浮层中的一行。</summary>
public sealed class TextListRow
{
   /// <summary>在原列表中的下标（回传给执行器，保证顺序与去重）。</summary>
    public int Index { get; init; }

   /// <summary>单行预览（过长已截断）。</summary>
    public string Preview { get; init; } = string.Empty;

   /// <summary>完整文本（ToolTip 用）。</summary>
    public string FullText { get; init; } = string.Empty;

   /// <summary>右侧详情（字符数 / 行数）。</summary>
    public string Detail { get; init; } = string.Empty;
}

/// <summary>
/// 文本列表选择浮层。
/// 非模态、置顶、SizeToContent；显示期间由宿主 await <see cref="Result"/>。
/// 交互：单击直接输入该项、Shift/Ctrl+单击多选、Enter 输入选中项、右上「全部输入」、Esc/失焦取消。
/// </summary>
public partial class TextListPopupWindow : Window
{
    private readonly TaskCompletionSource<TextListPickResult> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly List<TextListRow> _rows = new();
    private readonly IntPtr _previousForeground;
    private bool _completed;
    private OutsideClickWatcher? _outsideClickWatcher;

    public Task<TextListPickResult> Result => _tcs.Task;

    public TextListPopupWindow()
    {
        InitializeComponent();
        Icon = AppIcon.WpfIcon;
        ItemList.ItemsSource = _rows;
        _previousForeground = NativeMethods.GetForegroundWindow();
    }

   /// <summary>填充列表数据（必须在 ShowAt 之前调用）。</summary>
    public void Load(TextListRequest request)
    {
        TitleText.Text = string.IsNullOrWhiteSpace(request.ActionName) ? "选择文本" : request.ActionName;

        _rows.Clear();
        for (int i = 0; i < request.Items.Count; i++)
        {
            var item = request.Items[i];
            _rows.Add(new TextListRow
            {
                Index = i,
                Preview = TextListResolver.Preview(item),
                FullText = item.Text ?? string.Empty,
                Detail = TextListResolver.Detail(item)
            });
        }

        SendAllButton.IsEnabled = _rows.Count > 0;
        ItemList.ItemsSource = null;
        ItemList.ItemsSource = _rows;
    }

   /// <summary>按面板风格着色（与文件夹列表浮层共用同一套画笔键）。</summary>
    public void ApplyTheme(PanelStyleProfile style)
    {
        var c = style.Colors;
        SetBrush("PopupBgBrush", c.PanelBackground, c.PanelBackgroundEnd);
        SetBrush("PopupBorderBrush", c.PanelBorder);
        SetBrush("PopupTextBrush", c.TextPrimary);
        SetBrush("PopupSubTextBrush", c.TextMuted);
        SetBrush("PopupHoverBrush", c.SlotHoverBackground);
   // 选中底色改用「强调色 + 半透明」——原先与悬停同色（都取 SlotHoverBackground），
   // 浅色主题下几乎分不出哪一行是选中的。配合行首圆点与强调色描边一起用。
        SetBrush("PopupSelectedBrush", ColorHex.WithAlpha(c.Accent, 0x40));
        SetBrush("PopupSelectedBorderBrush", c.Accent);
        SetBrush("PopupAccentBrush", c.Accent);
        SetBrush("PopupSeparatorBrush", c.PanelBorder);
    }

    private void SetBrush(string key, string hex, string? hexEnd = null)
    {
        try
        {
   // ★ 判 Brush 而非 SolidColorBrush：背景可能是渐变画刷，判具体类型会让后续切换被静默跳过
            if (TryFindResource(key) is not System.Windows.Media.Brush) return;
            Resources[key] = PanelBackgroundBrush.Create(hex, hexEnd);
        }
        catch
        {
   // 颜色解析失败保留默认值
        }
    }

   /// <summary>按锚点（物理像素）定位并显示。</summary>
    public void ShowAt(PathAnchor anchor)
    {
        PositionAt(anchor);
        Show();
        Activate();
   // 即使窗口因前台锁未能激活，点击外部也立即关闭（不吞点击）
        _outsideClickWatcher = OutsideClickWatcher.Attach(this, () => Cancel(restoreForeground: false));

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            EnsureActive();
            ItemList.Focus();
            if (_rows.Count > 0)
            {
                ItemList.SelectedIndex = 0;
            }
        }));
    }

   /// <summary>
   /// 同 PathListPopupWindow —— 被 Windows 前台锁拦截时窗口可见但未激活，
   /// 点击外部不会触发 Deactivated；用 FocusHelper 可靠置前，并配合外部点击监听兜底。
   /// </summary>
    private void EnsureActive()
    {
        try
        {
            if (IsActive)
            {
                return;
            }

            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                FocusHelper.TrySetForeground(hwnd, 120);
            }
        }
        catch
        {
   // 置前失败时仍保留外部点击监听与 Deactivated 两条关闭兜底
        }
    }

    private void PositionAt(PathAnchor anchor)
    {
   // 先测量，拿到真实内容尺寸（SizeToContent 在 Show 前需手动 Measure/Arrange）
        UpdateLayout();
        Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        Arrange(new Rect(DesiredSize));

        double wDip = DesiredSize.Width > 0 ? DesiredSize.Width : Width;
        double hDip = DesiredSize.Height > 0 ? DesiredSize.Height : EstimateHeight();

        var pt = new NativeMethods.POINT { x = (int)anchor.X, y = (int)anchor.Y };
        var (sx, sy) = NativeMethods.GetScaleForPoint(pt);
        if (sx <= 0) sx = 1;
        if (sy <= 0) sy = 1;

        double w = wDip * sx;
        double h = hDip * sy;

        var screen = WinFormsScreen.FromPoint(new System.Drawing.Point((int)anchor.X, (int)anchor.Y));
        var wa = screen.WorkingArea;

   // 首选右侧；放不下翻到左侧；仍放不下则夹紧
        double left = anchor.Width > 0 ? anchor.X + anchor.Width + 8 : anchor.X + 12;
        if (!anchor.PreferRight)
        {
            left = anchor.X - w - 8;
        }

        if (left + w > wa.Right)
        {
            left = anchor.X - w - 8;
        }

        if (left < wa.Left)
        {
            left = wa.Left;
        }

        double top = anchor.Height > 0 ? anchor.Y : anchor.Y - 8;
        if (top + h > wa.Bottom)
        {
            top = wa.Bottom - h;
        }

        if (top < wa.Top)
        {
            top = wa.Top;
        }

        Left = left / sx;
        Top = top / sy;
    }

    private double EstimateHeight()
    {
        int lines = Math.Min(Math.Max(_rows.Count, 1), 18);
        return 46 + lines * 26 + 28;
    }

   // ==================== 交互 ====================

   /// <summary>
   /// **单击**某行直接输入该项（原来是双击，改为单击更顺手）。
   /// ★ 必须用**隧道**事件：<c>ListBoxItem</c> 的类处理器会把 <c>MouseLeftButtonDown</c>
   /// 标记为 Handled，挂在 ItemContainerStyle 上的 EventSetter（冒泡、非 handledEventsToo）
   /// 永远收不到 —— 这正是当年「双击无效」的原因。
   /// 按住 Ctrl / Shift 时**不**直接输入，交给 ListBox 做多选（再配合「全部输入」或 Enter）。
   /// </summary>
    private void ItemList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        int? index = ResolvePickRowIndex(e.OriginalSource as DependencyObject, e.ClickCount, modifiers);
        if (index is null)
        {
            return;
        }

        Complete(new[] { index.Value });
        e.Handled = true;
    }

   /// <summary>
   /// 把「这次点击是否要直接输入、落在哪一行」解析成行下标（null = 不是单击 / 带多选修饰键 / 没命中行）。
   /// public 是为了让离屏冒烟工具（独立程序集）能在无鼠标环境验证这段逻辑
   /// —— 真实 MouseButtonEventArgs 的 ClickCount 无法从外部构造。
   /// </summary>
    public int? ResolvePickRowIndex(DependencyObject? source, int clickCount, ModifierKeys modifiers)
    {
        if (clickCount != 1 || source is null)
        {
            return null;
        }

   // Ctrl / Shift 用于多选，不能顺手就把当前行发出去
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            return null;
        }

        return ItemsControl.ContainerFromElement(ItemList, source) is ListBoxItem { DataContext: TextListRow row }
            ? row.Index
            : null;
    }

   /// <summary>供离屏冒烟取控件（x:Name 字段本身是 internal）。</summary>
    public System.Windows.Controls.ListBox ItemListControl => ItemList;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Cancel();
                e.Handled = true;
                break;

            case Key.Enter:
                PickSelected();
                e.Handled = true;
                break;

            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;

            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
        }
    }

   /// <summary>回车：输入当前选中项（多选时按列表顺序全部输入）；未选中则取第一项。</summary>
    private void PickSelected()
    {
        var picked = ItemList.SelectedItems.OfType<TextListRow>().Select(r => r.Index).Distinct().ToList();
        if (picked.Count == 0 && _rows.Count > 0)
        {
            picked.Add(_rows[0].Index);
        }

        if (picked.Count > 0)
        {
            Complete(picked);
        }
    }

    private void MoveSelection(int delta)
    {
        if (_rows.Count == 0)
        {
            return;
        }

        int index = ItemList.SelectedIndex;
        if (index < 0)
        {
            index = 0;
        }

        index = (index + delta + _rows.Count) % _rows.Count;
        ItemList.SelectedIndex = index;
        ItemList.ScrollIntoView(_rows[index]);
    }

    private void SendAll_Click(object sender, RoutedEventArgs e)
    {
        if (_completed || _rows.Count == 0)
        {
            return;
        }

        _completed = true;
        _tcs.TrySetResult(new TextListPickResult { All = true });
        Close();
        RestoreForeground();
    }

    private void Complete(IReadOnlyList<int> indices)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _tcs.TrySetResult(new TextListPickResult { Indices = indices });
        Close();
        RestoreForeground();
    }

   /// <summary>
   /// 关闭浮层后把前台还给「弹出前的窗口」（通常是用户正在编辑的程序），
   /// 让随后的键入有落点。只在它不是本进程窗口时才恢复 ——
   /// 否则可能把前台切回悬浮按钮自己（那才是「没输入 / 只输入后面几个字符」的根源）。
   /// </summary>
    private void RestoreForeground()
    {
        if (_previousForeground == IntPtr.Zero || !NativeMethods.IsWindow(_previousForeground))
        {
            return;
        }

        try
        {
            NativeMethods.GetWindowThreadProcessId(_previousForeground, out uint pid);
            if (pid == (uint)Environment.ProcessId)
            {
                return;
            }
        }
        catch
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            FocusHelper.TrySetForeground(_previousForeground)));
    }

    public void Cancel() => Cancel(restoreForeground: true);

   /// <summary>
   /// 取消浮层。<paramref name="restoreForeground"/> 仅在 Esc / 外部主动取消时为 true（把焦点还给呼出前的窗口）；
   /// 失焦 / 点击外部关闭时为 false——用户已经点到了别的窗口，不能再把前台抢回来。
   /// </summary>
    private void Cancel(bool restoreForeground)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _tcs.TrySetResult(TextListPickResult.Cancelled);
        Close();

        if (restoreForeground && _previousForeground != IntPtr.Zero)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                FocusHelper.TrySetForeground(_previousForeground)));
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
   // 点击其它程序即取消（选择完成后 _completed 已置位，不会误取消）
        Cancel(restoreForeground: false);
    }

    protected override void OnClosed(EventArgs e)
    {
        _outsideClickWatcher?.Dispose();
        _outsideClickWatcher = null;

        if (!_completed)
        {
            _completed = true;
            _tcs.TrySetResult(TextListPickResult.Cancelled);
        }

        base.OnClosed(e);
    }
}
