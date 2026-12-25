using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;

// WPF 与 WinForms 同名类型冲突，显式别名
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using Point = System.Windows.Point;
using WpfImage = System.Windows.Controls.Image;
using WpfSize = System.Windows.Size;
using WpfColor = System.Windows.Media.Color;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace RotoPad.App.Views;

/// <summary>浮层中的一行。</summary>
public sealed class PathListRow
{
    public string Path { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;

   /// <summary>行内路径文本（悬停时展开；失效项一直显示）。</summary>
    public string PathText { get; init; } = string.Empty;

    public ImageSource? Icon { get; init; }
    public bool IsSeparator { get; init; }
    public bool IsMissing { get; init; }
    public bool IsDirectory { get; init; }

   /// <summary>是否允许悬停展开路径（对应动作里的「显示完整路径」，关掉则保持极简）。</summary>
    public bool ShowPathOnHover { get; init; }
}

/// <summary>
/// 路径列表选择浮层。
/// 非模态、置顶、SizeToContent；显示期间由宿主 await <see cref="Result"/>。
/// 交互：单击打开、Shift+单击在文件管理器中定位、↑↓ 选择、Enter 确认、Esc/失焦取消。
/// </summary>
public partial class PathListPopupWindow : Window
{
    private readonly TaskCompletionSource<FolderListPickResult> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly List<PathListRow> _rows = new();
    private readonly ObservableCollection<PathListRow> _view = new();
    private readonly IntPtr _previousForeground;
    private bool _completed;
    private bool _showFullPath = true;
    private OutsideClickWatcher? _outsideClickWatcher;

   /// <summary>标准宽度（勾选「悬停显示完整路径」时固定用它，避免悬停时窗口改变尺寸）。</summary>
    private const double DefaultWidth = 480;

   /// <summary>紧凑模式的最小宽度：仍要容得下标题行的两个小图标 + Esc。</summary>
    private const double MinCompactWidth = 240;

    public Task<FolderListPickResult> Result => _tcs.Task;

    public PathListPopupWindow()
    {
        InitializeComponent();
        Icon = AppIcon.WpfIcon;
        ItemList.ItemsSource = _view;
        _previousForeground = NativeMethods.GetForegroundWindow();

        OpenAllFoldersButton.Content = BuildTitleIcon("builtin:folder");
        OpenAllFilesButton.Content = BuildTitleIcon("builtin:file");
    }

    private static WpfImage BuildTitleIcon(string icon)
    {
        var image = new WpfImage
        {
            Source = IconLoader.Load(icon),
            Width = 15,
            Height = 15
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

   /// <summary>填充列表数据（必须在 ShowAt 之前调用）。</summary>
    public void Load(FolderListRequest request, IReadOnlyList<ResolvedPathItem> items)
    {
        TitleText.Text = string.IsNullOrWhiteSpace(request.ActionName) ? "选择文件夹" : request.ActionName;
        _showFullPath = request.Definition.ShowFullPath;

        _rows.Clear();
        int selectable = 0;

        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                _rows.Add(new PathListRow { IsSeparator = true });
                continue;
            }

            selectable++;
            _rows.Add(BuildRow(item));
        }

        bool showSearch = request.Definition.ShowSearch && selectable > 12;
        SearchBox.Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed;

   // 路径不在行内常显时，底部提示也不必再提「悬停」
        HintText.Text = _showFullPath
            ? "单击打开 · 悬停看路径 · Shift+单击在文件管理器中定位 · Esc 取消"
            : "单击打开 · Shift+单击在文件管理器中定位 · Esc 取消";

        ApplyWidth();
        UpdateBulkButtons();
        ApplyFilter();
    }

   /// <summary>
   /// 关闭「悬停显示完整路径」时按最长名称收紧窗口宽度（紧凑模式）；
   /// 开启时保持固定宽度——悬停展开路径不该改变窗口尺寸。
   /// </summary>
    private void ApplyWidth()
    {
        if (_showFullPath)
        {
            Width = DefaultWidth;
            return;
        }

   // 标题最多按 200px 计入（再长就靠省略号），其余由名称决定
        double widest = Math.Min(MeasureText(TitleText.Text, 13, FontWeights.SemiBold), 200);
        foreach (var row in _rows)
        {
            if (row.IsSeparator)
            {
                continue;
            }

            widest = Math.Max(widest, MeasureText(row.DisplayName, 12.5, FontWeights.Normal));
        }

   // 固定开销：图标列 24 + 行内边距 16 + 窗口/列表内边距 20 ≈ 60；
   // 标题行右侧还要容下「两个小图标 + Esc」约 82，合起来留 144。
        Width = Math.Clamp(widest + 144, MinCompactWidth, DefaultWidth);
    }

   /// <summary>用真实 WPF 文本排版测量宽度（DIP），比按字数估算可靠。</summary>
    private static double MeasureText(string? text, double fontSize, FontWeight weight)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var probe = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = weight,
            TextWrapping = TextWrapping.NoWrap
        };

        probe.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

   /// <summary>没有可打开的目标时把对应按钮置灰，避免点了没反应。</summary>
    private void UpdateBulkButtons()
    {
        OpenAllFoldersButton.IsEnabled =
            _rows.Any(r => !r.IsSeparator && !r.IsMissing && r.IsDirectory);
        OpenAllFilesButton.IsEnabled =
            _rows.Any(r => !r.IsSeparator && !r.IsMissing && !r.IsDirectory);
    }

    private PathListRow BuildRow(ResolvedPathItem item)
    {
   // 图标三级回退：动作里配置的图标 → 系统 Shell 真实图标（目录自动拿文件夹图标、
   // 文件按扩展名拿关联图标）→ 内置矢量图标（路径已失效时用，避免通用白页图标）
        ImageSource? icon = null;
        if (!string.IsNullOrWhiteSpace(item.Icon))
        {
            icon = IconLoader.Load(item.Icon);
        }

        if (icon is null && item.Exists)
        {
            icon = IconLoader.Load(item.Path);
        }

        icon ??= IconLoader.Load(item.IsDirectory ? "builtin:folder" : "builtin:file");

        return new PathListRow
        {
            Path = item.Path,
            DisplayName = item.DisplayName,
            PathText = item.Exists ? item.Path : item.Path + "  ·  路径不存在",
            Icon = icon,
            IsMissing = !item.Exists,
            IsDirectory = item.IsDirectory,
            ShowPathOnHover = _showFullPath
        };
    }

   /// <summary>按面板风格着色（与轮盘风格对应，背景支持渐变）。</summary>
    public void ApplyTheme(PanelStyleProfile style)
    {
        var c = style.Colors;
        SetBrush("PopupBgBrush", c.PanelBackground, c.PanelBackgroundEnd);
        SetBrush("PopupBorderBrush", c.PanelBorder);
        SetBrush("PopupTextBrush", c.TextPrimary);
        SetBrush("PopupSubTextBrush", c.TextMuted);
        SetBrush("PopupHoverBrush", c.SlotHoverBackground);
   // 选中底色改用「强调色 + 半透明」（原先与悬停同色，看不出选中）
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

            if (SearchBox.Visibility == Visibility.Visible)
            {
                SearchBox.Focus();
            }
            else
            {
                ItemList.Focus();
            }

            SelectFirstSelectable();
        }));
    }

   /// <summary>
   /// Show()+Activate() 可能被 Windows 前台锁拦截（典型：从非激活的轮盘/面板通过全局钩子触发动作，
   /// 程序刚启动尚未取得前台权限时），窗口可见却未激活：键盘焦点拿不到，点击外部也不会产生 Deactivated。
   /// 这里用 FocusHelper 把本窗口可靠设为前台；已在前台时其内部直接返回，无额外开销。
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
   // 单行紧凑布局：每行约 21px；仅在 DesiredSize 不可用时兜底
        int selectable = _rows.Count(r => !r.IsSeparator);
        int lines = Math.Min(Math.Max(selectable, 1), 20);
        double search = SearchBox.Visibility == Visibility.Visible ? 32 : 0;
        return 46 + search + lines * 21 + 28;
    }

   // ==================== 过滤与选择 ====================

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        string q = (SearchBox.Text ?? string.Empty).Trim();
        var previous = ItemList.SelectedItem as PathListRow;

        _view.Clear();
        foreach (var row in _rows)
        {
            if (row.IsSeparator)
            {
                if (q.Length == 0)
                {
                    _view.Add(row);
                }
                continue;
            }

            if (q.Length == 0
                || row.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || row.Path.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _view.Add(row);
            }
        }

   // 尽量保持原选中项；否则选第一个可选行
        if (previous is not null && _view.Contains(previous))
        {
            ItemList.SelectedItem = previous;
        }
        else
        {
            SelectFirstSelectable();
        }
    }

    private void SelectFirstSelectable()
    {
        var first = _view.FirstOrDefault(r => !r.IsSeparator);
        if (first is not null)
        {
            ItemList.SelectedItem = first;
            ItemList.ScrollIntoView(first);
        }
    }

    private void MoveSelection(int delta)
    {
        if (_view.Count == 0)
        {
            return;
        }

        int index = ItemList.SelectedIndex;
        if (index < 0)
        {
            index = 0;
        }

        for (int i = 0; i < _view.Count; i++)
        {
            index += delta;
            if (index < 0)
            {
                index = _view.Count - 1;
            }
            else if (index >= _view.Count)
            {
                index = 0;
            }

            if (!_view[index].IsSeparator)
            {
                ItemList.SelectedIndex = index;
                ItemList.ScrollIntoView(_view[index]);
                return;
            }
        }
    }

   // ==================== 交互 ====================

    private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is PathListRow row && !row.IsSeparator)
        {
            Complete(row, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        }
    }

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

    private void PickSelected()
    {
        var row = ItemList.SelectedItem as PathListRow;
        if (row is null || row.IsSeparator)
        {
            row = _view.FirstOrDefault(r => !r.IsSeparator);
        }

        if (row is not null)
        {
            Complete(row, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
    }

    private void OpenAllFolders_Click(object sender, RoutedEventArgs e) => CompleteBulk(BulkOpenKind.Folders);

    private void OpenAllFiles_Click(object sender, RoutedEventArgs e) => CompleteBulk(BulkOpenKind.Files);

   /// <summary>
   /// 一键打开全部：浮层只负责把「批量意图」交出去，真正的启动由执行器
   /// （<c>ActionLauncher</c> → <see cref="FileManagerLauncher"/>) 完成，避免视图层做文件操作。
   /// </summary>
    private void CompleteBulk(BulkOpenKind kind)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _tcs.TrySetResult(new FolderListPickResult { Bulk = kind });
        Close();
    }

    private void Complete(PathListRow row, bool reveal)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _tcs.TrySetResult(new FolderListPickResult { Path = row.Path, Reveal = reveal });
        Close();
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
        _tcs.TrySetResult(FolderListPickResult.Cancelled);
        Close();

        if (restoreForeground && _previousForeground != IntPtr.Zero)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                FocusHelper.TrySetForeground(_previousForeground)));
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
   // 点击其它程序 / 搜索框以外的区域即取消（选择完成后 _completed 已置位，不会误取消）
        Cancel(restoreForeground: false);
    }

    protected override void OnClosed(EventArgs e)
    {
        _outsideClickWatcher?.Dispose();
        _outsideClickWatcher = null;

        if (!_completed)
        {
            _completed = true;
            _tcs.TrySetResult(FolderListPickResult.Cancelled);
        }

        base.OnClosed(e);
    }
}
