using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using Rect = System.Windows.Rect;

// 本工程启用 Windows Forms（UseWindowsForms），SDK 会全局导入 System.Windows.Forms，
// 导致 Button/Point/MouseEventArgs/DragEventArgs 与 WPF 同名类型冲突；这里显式别名指向 WPF。
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using Brush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfSize = System.Windows.Size;

namespace RotoPad.App.Views;

/// <summary>
/// 快捷面板窗口：固定网格布局。
/// 无边框、置顶、跟随光标弹出。显示 Rows × Columns 固定网格，
/// 每格可为空（点击新建动作）或含一个动作（点击执行、右键编辑/删除/移动、拖拽排序）。
/// </summary>
public partial class QuickPanelWindow : Window
{
   // ---- 动作相关事件 ----
    public event EventHandler<ActionBase>? ActionInvoked;
    public event EventHandler<ComboAction>? EditRequested;
    public event EventHandler<SimpleAction>? EditSimpleRequested;
    public event EventHandler<TextAction>? EditTextRequested;
    public event EventHandler? NewRequested;
    public event EventHandler? NewSimpleRequested;
    public event EventHandler? NewTextRequested;
    public event EventHandler<ActionBase>? SetHotkeyRequested;
    public event EventHandler<ActionBase>? SetPositionKeyRequested;
    public event EventHandler<ActionBase>? DeleteRequested;

   // ---- 排序事件 ----
    public event EventHandler<(string SourceId, int TargetRow, int TargetCol)>? ReorderRequested;
    public event EventHandler? UndoRequested;
    public event EventHandler? RedoRequested;

   // ---- 分组事件 ----
    public event EventHandler<string?>? GroupSelectRequested;

   // ---- 钉住与拖放建动作 ----
   /// <summary>文件/程序被拖放到空格上请求直接创建简单动作。参数为 (SlotModel, string[] filePaths)。</summary>
    public event EventHandler<(SlotModel Slot, string[] Files)>? FileDroppedOnSlot;

   /// <summary>钉住状态依赖属性：True 时面板不因点击外部/失焦而关闭，且允许拖放文件到空格创建动作。</summary>
    public static readonly DependencyProperty IsPinnedProperty =
        DependencyProperty.Register(nameof(IsPinned), typeof(bool), typeof(QuickPanelWindow),
            new PropertyMetadata(false, OnIsPinnedChanged));

    public bool IsPinned
    {
        get => (bool)GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    private static void OnIsPinnedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is QuickPanelWindow self)
        {
            // 钉住只控制「是否自动关闭 / 允许拖放文件」，不改变置顶。
            // 面板任何状态都应始终置顶（XAML Topmost="True"）：旧代码在这里写 Topmost = e.NewValue，
            // 取消钉住（再点一次钉住按钮，或钉住时按 Escape）会把 Topmost 设为 false，
            // 且 ShowPanel 从不恢复，导致本次运行后续呼出的面板都落到其它应用窗口后面。
            self.UpdatePinAppearance();
        }
    }

   // ---- 新增：空格新建事件 ----
   /// <summary>用户点击空白格子请求新建简单动作。参数为 (Row, Col)。</summary>
    public event EventHandler<(int Row, int Col)>? SlotNewSimpleRequested;
   /// <summary>用户点击空白格子请求新建组合动作。参数为 (Row, Col)。</summary>
    public event EventHandler<(int Row, int Col)>? SlotNewComboRequested;
    public event EventHandler<(int Row, int Col)>? SlotNewTextRequested;

   // ---- 设置/搜索事件 ----
   /// <summary>点击设置按钮，请求打开设置菜单或窗口。</summary>
    public event EventHandler? SettingsRequested;
   /// <summary>请求打开分组与动作管理界面（独立于常规设置）。</summary>
    public event EventHandler? GroupManageRequested;

   /// <summary>请求把某动作导出为 .rpaction 分享文件。</summary>
    public event EventHandler<ActionBase>? ExportActionRequested;

   /// <summary>请求从 .rpaction 文件导入动作（打开文件对话框）。</summary>
    public event EventHandler? ImportActionRequested;

   /// <summary>请求打开轮盘菜单。</summary>
    public event EventHandler? RadialMenuRequested;

   /// <summary>请求把某动作悬浮钉到桌面（“悬浮到桌面” / Alt+拖出）。
   /// SlotRectDip 为右键菜单来源动作格的屏幕矩形（DIP，用于同一行右侧/左侧对齐）；Alt 拖出时为 null（按鼠标释放点定位）。</summary>
    public event EventHandler<(ActionBase Action, Rect? SlotRectDip)>? FloatRequested;

   // ---- 公开状态属性 ----
    public bool IsDragging { get; private set; }
    public bool IsMenuOpen { get; private set; }

   /// <summary>
   /// 路径列表浮层是否由本面板展开。
   /// 浮层期间点击它属于「面板内交互」，不能按“点击面板外”把面板关掉。
   /// </summary>
    public bool IsPopupOpen { get; set; }

   /// <summary>True 表示正在“拖出导出 .rpaction”的 WPF 拖放过程中（面板外点击不关闭面板）。</summary>
    public bool IsExporting => _exporting;

   // ---- 拖拽排序状态 ----
    private Button? _dragSource;
    private Point _dragStart;
    private Button? _dropTarget;
    private bool _suppressClick;
   /// <summary>本次拖拽是否意图“悬浮到桌面”（按住 Alt 拖出）。</summary>
    private bool _floatDrag;
   /// <summary>Alt 拖出时半透明跟随图标已累计移动的 DIP 偏移。</summary>
    private Vector _floatGhostMoved;

   // ---- 拖出导出状态 ----
   /// <summary>True 表示当前正处于“拖出导出 .rpaction”的 WPF 拖放过程中（防重入）。</summary>
    private bool _exporting;

   /// <summary>指针需超出面板窗口边界这么多 DIP 才触发拖出导出，避免擦边误触发（与手动排序拖拽区分）。</summary>
    private const double ExportMargin = 10;

    private static readonly Brush _accentBorder = new SolidColorBrush(WpfColor.FromRgb(0x4C, 0x8B, 0xF5));

   // ==================== 外观自定义 ====================

   /// <summary>
   /// 按风格档案切换面板画笔（8 款与轮盘风格一一对应，背景支持双色渐变）。
   /// 直接替换 Window.Resources 中的主题画笔，所有引用 DynamicResource 的元素会即时刷新。
   /// </summary>
    public void ApplyTheme(PanelStyleProfile style)
    {
        var c = style.Colors;
        SetBrush("PanelBgBrush", c.PanelBackground, c.PanelBackgroundEnd);
        SetBrush("PanelBorderBrush", c.PanelBorder);
        SetBrush("SlotBgBrush", c.SlotBackground);
        SetBrush("SlotBorderBrush", c.SlotBorder);
        SetBrush("SlotHoverBgBrush", c.SlotHoverBackground);
        SetBrush("SlotHoverBorderBrush", c.SlotHoverBorder);
        SetBrush("AccentBrush", c.Accent);
        SetBrush("TextPrimaryBrush", c.TextPrimary);
        SetBrush("TextSecondaryBrush", c.TextSecondary);
        SetBrush("TextMutedBrush", c.TextMuted);
        SetBrush("TextFaintBrush", c.TextFaint);
        SetBrush("ToolHoverBrush", c.ToolHoverBackground);
        SetBrush("CurrentTabBgBrush", c.CurrentTabBackground);
        SetBrush("TextOnAccentBrush", c.TextOnAccent);
        SetBrush("SlotEmptyBgBrush", c.PanelBorder); // 空格占位块用边框色，深浅主题下均协调
    }

   /// <summary>
   /// 写入主题画笔：<paramref name="hexEnd"/> 非空且与起始色不同时生成**径向渐变**
   /// （中心亮 → 外缘暗，与轮盘辉光系的整盘径向渐变一致），否则为纯色。
   /// </summary>
    private void SetBrush(string key, string hex, string? hexEnd = null)
    {
        try
        {
            Resources[key] = PanelBackgroundBrush.Create(hex, hexEnd);
        }
        catch
        {
   // 颜色解析失败则保留默认画笔
        }
    }

    public QuickPanelWindow()
    {
        InitializeComponent();
        Icon = AppIcon.WpfIcon;
        ShowActivated = false;

        PreviewKeyDown += (_, e) =>
        {
            if (HandleOverlayKey(e.Key)) e.Handled = true;
        };

   // 滚轮切换分组。
   // 用 PreviewMouseWheel：标签栏现在是横向 ScrollViewer，若不先拦截，滚轮会先被它吃掉去滚标签。
        PreviewMouseWheel += Panel_MouseWheel;

   // 分组标签栏：宽度限制在网格宽度内（长名字/多分组不撑开面板），并自动把当前标签滚入视野
        DataContextChanged += OnPanelDataContextChanged;
        Loaded += (_, _) =>
        {
            UpdateTabsScrollMaxWidth();
            ScheduleBringCurrentTabIntoView();
        };

   // 记录“什么时候变成可见”的，滚轮切换分组要用它做防误触判定。
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _visibleSinceTick = System.Diagnostics.Stopwatch.GetTimestamp();
        };

        UpdatePinAppearance();
    }

    /// <summary>
    /// 供窗口自身（激活时）和非激活浮层的全局键盘路由共用。
    /// </summary>
    public bool HandleOverlayKey(Key key)
    {
        if (key != Key.Escape) return false;

        if (IsPinned)
        {
            IsPinned = false;
            Logger.Info("QuickPanel：Escape 取消钉住");
        }
        else
        {
            Hide();
        }

        return true;
    }

   /// <summary>面板最近一次变为可见的时间戳（Stopwatch tick），用于忽略“刚弹出时”的滚轮。</summary>
    private long _visibleSinceTick = System.Diagnostics.Stopwatch.GetTimestamp();

   /// <summary>虚拟键：鼠标中键（判断“中键是否仍按住”，见 Panel_MouseWheel）。</summary>
    private const int VK_MBUTTON = 0x04;

   // ==================== 钉住按钮 ====================

   /// <summary>切换钉住状态。</summary>
    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        IsPinned = !IsPinned;
        Logger.Info($"QuickPanel：钉住状态切换为 {IsPinned}");
    }

   // ==================== 顶栏拖拽移动 ====================

   /// <summary>顶栏空白区域鼠标按下：若未点在按钮等交互控件上，则开始拖拽移动窗口。</summary>
    private void TopBar_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
   // 仅左键 + 排除按钮/交互控件（按钮自己处理 Click，不应被 DragMove 抢走）
        if (e.ChangedButton != System.Windows.Input.MouseButton.Left) return;
        if (e.Source is System.Windows.Controls.Button) return;
        if (e.Source is System.Windows.Controls.TextBox) return;

        DragMove();
    }

   /// <summary>根据 IsPinned 更新钉住按钮外观（颜色/提示文字）。</summary>
    private void UpdatePinAppearance()
    {
        if (PinIcon is null) return; // XAML 尚未加载
        if (IsPinned)
        {
            PinIcon.Text = "📍";
            PinIcon.Foreground = System.Windows.Media.Brushes.DodgerBlue;
            PinBtn.ToolTip = "取消钉住（面板将恢复自动关闭）";
        }
        else
        {
            PinIcon.Text = "📌";
            PinIcon.ClearValue(TextBlock.ForegroundProperty); // 清除蓝色高亮，回退到样式默认灰
            PinBtn.ToolTip = "钉住面板（不关闭，可拖放文件到空格创建动作）";
        }
    }

   /// <summary>面板在屏幕坐标系下的矩形。</summary>
    public Rect ScreenBounds
    {
        get
        {
            double w = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
            double h = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
            return new Rect(Left, Top, w, h);
        }
    }

   /// <summary>
   /// 将面板以光标指针为中心定位；越出屏幕工作区时夹紧（完整显示优先）。
   /// 全程物理像素计算（光标/工作区/窗口物理尺寸），最后经 DPI 换算为 DIP 赋 Left/Top，
   /// 修复高 DPI 下 DIP 与物理像素混用导致的偏移与边缘显示不全。
   /// </summary>
    public void PositionNearCursor()
    {
   // 强制完成布局，确保 DesiredSize 反映实际内容
        UpdateLayout();
        Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        Arrange(new Rect(DesiredSize));

        var wDip = DesiredSize.Width;
        var hDip = DesiredSize.Height;

   // 防御：若测量结果无效（首次数据未就绪），使用基于行列的估算值
        if (wDip < 100 || hDip < 100 || double.IsInfinity(wDip) || double.IsInfinity(hDip))
        {
            var vm = DataContext as QuickPanelViewModel;
            int cols = vm?.Columns ?? 6;
            int rows = vm?.Rows ?? 5;
            wDip = cols * 72 + 24;   // 按钮宽+间距+边距
            hDip = rows * 74 + 50;   // 按钮高+间距+顶栏+边距
        }

        var p = System.Windows.Forms.Cursor.Position; // 物理像素

        var screen = System.Windows.Forms.Screen.FromPoint(p);
        var wa = screen.WorkingArea; // 物理像素

   // 窗口定位时通常尚未 Show（无 HWND），用光标所在显示器的 DPI 换算
        var (sx, sy) = NativeMethods.GetScaleForPoint(new NativeMethods.POINT { x = p.X, y = p.Y });

   // DIP 尺寸 → 物理像素
        double w = wDip * sx;
        double h = hDip * sy;

   // 以指针为中心（物理像素）
        double left = p.X - w / 2;
        double top = p.Y - h / 2;

   // 夹紧到工作区：完整显示优先
        if (left + w > wa.Right) left = wa.Right - w;
        if (top + h > wa.Bottom) top = wa.Bottom - h;
        if (left < wa.Left) left = wa.Left;
        if (top < wa.Top) top = wa.Top;

   // 物理像素 → DIP
        Left = left / sx;
        Top = top / sy;
    }

   // ==================== 格子点击 ====================

    private void Slot_Click(object sender, RoutedEventArgs e)
    {
   // 拖拽结束后吞掉 Click
        if (_suppressClick) { _suppressClick = false; return; }

        if (sender is Button btn && btn.Tag is SlotModel slot)
        {
            if (slot.HasAction)
            {
   // 有动作 → 执行
                ActionInvoked?.Invoke(this, slot.Action!);
            }
            else
            {
   // 空格 → 弹出新建动作菜单（与右键一致）
                var cm = BuildEmptySlotContextMenu(slot);
                cm.PlacementTarget = btn;
                cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
                cm.IsOpen = true;
            }
        }
    }

   // ==================== 右键菜单 ====================

    private void Slot_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SlotModel slot)
        {
            e.Handled = true;
            if (slot.HasAction)
            {
   // 已有动作：编辑/删除/移动等
                var cm = BuildItemContextMenu(slot.Action!);
                cm.PlacementTarget = btn;
                cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                cm.IsOpen = true;
            }
            else
            {
   // 空白格：新建动作选项
                var cm = BuildEmptySlotContextMenu(slot);
                cm.PlacementTarget = btn;
                cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                cm.IsOpen = true;
            }
        }
        else
        {
            e.Handled = true;
        }
    }

    private ContextMenu BuildEmptySlotContextMenu(SlotModel slot)
    {
        var cm = new ContextMenu();
        WireMenuState(cm);
   // Tag 携带格子位置，供点击处理器使用
        cm.Tag = slot;
        cm.Items.Add(MakeItem("新建简单动作", NewEmptySimple_Click));
        cm.Items.Add(MakeItem("新建组合动作", NewEmptyCombo_Click));
        cm.Items.Add(MakeItem("新建文本动作", NewEmptyText_Click));
        return cm;
    }

    private void Border_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var cm = BuildRootContextMenu();
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        cm.IsOpen = true;
    }

   // ==================== 菜单项处理 ====================

    private void EditCombo_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：EditCombo_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ComboAction action)
            EditRequested?.Invoke(this, action);
    }

    private void EditSimple_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：EditSimple_Click 触发");
        if (sender is MenuItem mi && mi.Tag is SimpleAction action)
            EditSimpleRequested?.Invoke(this, action);
    }

   /// <summary>动作菜单 → 编辑文本动作。</summary>
    private void EditText_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：EditText_Click 触发");
        if (sender is MenuItem mi && mi.Tag is TextAction action)
            EditTextRequested?.Invoke(this, action);
    }

    private void NewCombo_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewCombo_Click 触发");
        NewRequested?.Invoke(this, EventArgs.Empty);
    }

   /// <summary>空白格菜单 → 新建简单动作（携带格子位置）。</summary>
    private void NewEmptySimple_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewEmptySimple_Click 触发（空格菜单）");
        if (sender is MenuItem mi && mi.Parent is ContextMenu cm && cm.Tag is SlotModel slot)
            SlotNewSimpleRequested?.Invoke(this, (slot.Row, slot.Col));
        else
            NewSimpleRequested?.Invoke(this, EventArgs.Empty); // 回退
    }

   /// <summary>空白格菜单 → 新建组合动作（携带格子位置）。</summary>
    private void NewEmptyCombo_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewEmptyCombo_Click 触发（空格菜单）");
        if (sender is MenuItem mi && mi.Parent is ContextMenu cm && cm.Tag is SlotModel slot)
            SlotNewComboRequested?.Invoke(this, (slot.Row, slot.Col));
        else
            NewRequested?.Invoke(this, EventArgs.Empty); // 回退
    }

   /// <summary>空白格菜单 → 新建文本动作（携带格子位置）。</summary>
    private void NewEmptyText_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewEmptyText_Click 触发（空格菜单）");
        if (sender is MenuItem mi && mi.Parent is ContextMenu cm && cm.Tag is SlotModel slot)
            SlotNewTextRequested?.Invoke(this, (slot.Row, slot.Col));
        else
            NewTextRequested?.Invoke(this, EventArgs.Empty); // 回退
    }

    private void NewSimple_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewSimple_Click 触发");
        NewSimpleRequested?.Invoke(this, EventArgs.Empty);
    }

   /// <summary>根菜单 → 新建文本动作。</summary>
    private void NewText_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：NewText_Click 触发");
        NewTextRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SetHotkey_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：SetHotkey_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ActionBase action)
            SetHotkeyRequested?.Invoke(this, action);
    }

    private void SetPositionKey_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：SetPositionKey_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ActionBase action)
            SetPositionKeyRequested?.Invoke(this, action);
    }

    private void DeleteAction_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：DeleteAction_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ActionBase action)
            DeleteRequested?.Invoke(this, action);
    }

   /// <summary>动作菜单 → 导出为 .rpaction 分享文件。</summary>
    private void ExportAction_Click(object sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：ExportAction_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ActionBase action)
            ExportActionRequested?.Invoke(this, action);
    }

   /// <summary>右键“悬浮到桌面” → 请求把该动作钉到桌面（按动作格所在行右侧/左侧定位）。</summary>
    private void FloatAction_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：FloatAction_Click 触发");
        if (sender is MenuItem mi && mi.Tag is ActionBase action)
            FloatRequested?.Invoke(this, (action, GetSlotScreenRectDip(action)));
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => UndoRequested?.Invoke(this, EventArgs.Empty);
    private void Redo_Click(object sender, RoutedEventArgs e) => RedoRequested?.Invoke(this, EventArgs.Empty);

   // ==================== 分组操作 ====================

   // ==================== 分组标签栏约束 ====================
   // 问题：面板窗口是 SizeToContent=WidthAndHeight，标签栏在顶栏第 0 列（*），
   // 分组名过长或分组很多时会把整个面板横向撑开。这里把标签栏宽度限制为「网格宽度 - 右侧工具按钮宽度」，
   // 超出部分在标签栏内部横向滚动（隐藏滚动条，滚轮仍用于切换分组）。

    private QuickPanelViewModel? _tabsSubscribedVm;
    private INotifyCollectionChanged? _tabsSubscribedCollection;

    private void OnPanelDataContextChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        if (_tabsSubscribedVm is not null)
        {
            _tabsSubscribedVm.PropertyChanged -= OnPanelVmPropertyChanged;
        }

        if (_tabsSubscribedCollection is not null)
        {
            _tabsSubscribedCollection.CollectionChanged -= OnGroupTabsCollectionChanged;
        }

        if (DataContext is QuickPanelViewModel vm)
        {
            _tabsSubscribedVm = vm;
            vm.PropertyChanged += OnPanelVmPropertyChanged;
            _tabsSubscribedCollection = vm.GroupTabs;
            vm.GroupTabs.CollectionChanged += OnGroupTabsCollectionChanged;
        }
        else
        {
            _tabsSubscribedVm = null;
            _tabsSubscribedCollection = null;
        }

        UpdateTabsScrollMaxWidth();
        ScheduleBringCurrentTabIntoView();
    }

    private void OnPanelVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QuickPanelViewModel.CurrentGroup)
            or nameof(QuickPanelViewModel.IsSearching)
            or nameof(QuickPanelViewModel.DisplayColumns))
        {
            UpdateTabsScrollMaxWidth();
            ScheduleBringCurrentTabIntoView();
        }
    }

    private void OnGroupTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateTabsScrollMaxWidth();
        ScheduleBringCurrentTabIntoView();
    }

   /// <summary>标签栏最大宽度 = 网格内容宽度（列数 × 72） − 右侧工具按钮区（约 84），至少 48。</summary>
    private void UpdateTabsScrollMaxWidth()
    {
        if (GroupTabsScroll is null)
        {
            return;
        }

        int cols = (DataContext as QuickPanelViewModel)?.DisplayColumns ?? 0;
        if (cols <= 0)
        {
            GroupTabsScroll.ClearValue(MaxWidthProperty);
            return;
        }

   // 每个格子：按钮 Width=68 + 左右 Margin 2+2 = 72；工具栏：3 个按钮约 80 + 少量余量
        GroupTabsScroll.MaxWidth = Math.Max(48, cols * 72 - 84);
    }

    private void ScheduleBringCurrentTabIntoView()
    {
        Dispatcher.BeginInvoke(new Action(BringCurrentTabIntoView),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

   /// <summary>把当前分组标签滚动到可见范围（分组多到超出标签栏宽度时有用）。</summary>
    private void BringCurrentTabIntoView()
    {
        if (DataContext is not QuickPanelViewModel vm || GroupTabsControl is null || GroupTabsScroll is null)
        {
            return;
        }

        var tab = vm.GroupTabs.FirstOrDefault(t => t.IsCurrent);
        if (tab is null)
        {
            return;
        }

        if (GroupTabsControl.ItemContainerGenerator.ContainerFromItem(tab) is not FrameworkElement fe || !fe.IsLoaded)
        {
            return;
        }

        double x = fe.TransformToAncestor(GroupTabsScroll).Transform(new Point(0, 0)).X;
        double viewport = GroupTabsScroll.ViewportWidth;
        if (viewport <= 0)
        {
            return;
        }

        if (x < 0)
        {
            GroupTabsScroll.ScrollToHorizontalOffset(GroupTabsScroll.HorizontalOffset + x);
        }
        else if (x + fe.ActualWidth > viewport)
        {
            GroupTabsScroll.ScrollToHorizontalOffset(
                GroupTabsScroll.HorizontalOffset + (x + fe.ActualWidth - viewport));
        }
    }

    private void GroupTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is GroupTab tab)
        {
            Logger.Info($"QuickPanel：切换到分组 {tab.Display}");
            GroupSelectRequested?.Invoke(this, tab.Name);
        }
    }

    private void Panel_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is not QuickPanelViewModel vm || vm.GroupTabs.Count <= 1) return;

   // 刚弹出时的滚轮不切分组（多为呼出手势/鼠标驱动顺带发出的滚轮，不是用户想翻页）。
   // 另外「中键仍按住」时也不可能是在翻页 → 同样忽略（中键与滚轮一体的鼠标最容易这样误切）。
        double sinceMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _visibleSinceTick)
                         * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        bool middleHeld = (NativeMethods.GetAsyncKeyState(VK_MBUTTON) & 0x8000) != 0;
        if (WheelGroupSwitchPolicy.ShouldIgnore(sinceMs, middleHeld))
        {
            Logger.Info($"QuickPanel：忽略滚轮（弹出后 {sinceMs:F0}ms，中键按住={middleHeld}）——防误切分组");
            e.Handled = true;
            return;
        }

        int currentIdx = vm.GroupTabs.ToList().FindIndex(t => t.IsCurrent);
        if (currentIdx < 0) currentIdx = 0;
        int nextIdx = e.Delta > 0
            ? (currentIdx - 1 + vm.GroupTabs.Count) % vm.GroupTabs.Count
            : (currentIdx + 1) % vm.GroupTabs.Count;
        var nextTab = vm.GroupTabs[nextIdx];
        Logger.Info($"QuickPanel：滚轮切换分组 {vm.GroupTabs[currentIdx].Display} → {nextTab.Display}");
        GroupSelectRequested?.Invoke(this, nextTab.Name);
        e.Handled = true;
    }

   // ==================== 菜单构建 ====================
   // ==================== 菜单构建 ====================

    private ContextMenu BuildRootContextMenu()
    {
        var cm = new ContextMenu();
        WireMenuState(cm);
        cm.Items.Add(MakeItem("撤销排序", Undo_Click));
        cm.Items.Add(MakeItem("重做排序", Redo_Click));
        cm.Items.Add(new Separator());
        cm.Items.Add(MakeItem("新建组合动作", NewCombo_Click));
        cm.Items.Add(MakeItem("新建简单动作", NewSimple_Click));
        cm.Items.Add(MakeItem("新建文本动作", NewText_Click));
        return cm;
    }

    private ContextMenu BuildItemContextMenu(ActionBase action)
    {
        var cm = new ContextMenu();
        WireMenuState(cm);
        if (action is ComboAction)
            cm.Items.Add(MakeItem("编辑组合动作", EditCombo_Click, action));
        else if (action is SimpleAction)
            cm.Items.Add(MakeItem("编辑动作", EditSimple_Click, action));
        else if (action is TextAction ta)
            cm.Items.Add(MakeItem("编辑文本动作", EditText_Click, ta));

        cm.Items.Add(MakeItem("设置快捷键…", SetHotkey_Click, action));
        cm.Items.Add(MakeItem("设置位置键…", SetPositionKey_Click, action));
        cm.Items.Add(MakeItem("导出动作…", ExportAction_Click, action));
        cm.Items.Add(MakeItem("悬浮到桌面", FloatAction_Click, action));
        cm.Items.Add(new Separator());
        cm.Items.Add(MakeItem("删除动作", DeleteAction_Click, action));
        return cm;
    }

   // ==================== 顶部按钮 ====================

   /// <summary>设置按钮：弹出下拉菜单：弹出下拉菜单。</summary>
    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            var cm = BuildSettingsMenu();
            cm.PlacementTarget = btn;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            cm.IsOpen = true;
        }
    }

    private ContextMenu BuildSettingsMenu()
    {
        var cm = new ContextMenu();
        WireMenuState(cm);

        cm.Items.Add(MakeItem("分组与动作管理…", SettingsGroupManage_Click));
        cm.Items.Add(MakeItem("导入动作…", ImportAction_Click));
        cm.Items.Add(new Separator());
        cm.Items.Add(MakeItem("打开设置窗口", SettingsWindow_Click));

        return cm;
    }

    private void RadialMenu_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：请求打开轮盘菜单");
        RadialMenuRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsGrid_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：SettingsGrid_Click 触发");
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsGroupManage_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：SettingsGroupManage_Click 触发");
        GroupManageRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsWindow_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：SettingsWindow_Click 触发");
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

   /// <summary>设置菜单 → 导入 .rpaction 动作。</summary>
    private void ImportAction_Click(object? sender, RoutedEventArgs e)
    {
        Logger.Info("QuickPanel：ImportAction_Click 触发");
        ImportActionRequested?.Invoke(this, EventArgs.Empty);
    }

   // ==================== 搜索框（点击图标展开） ====================

   /// <summary>点击搜索图标：展开/收起搜索框；展开时聚焦输入。</summary>
    private void SearchBtn_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not QuickPanelViewModel vm) return;
        bool opening = !vm.IsSearchOpen;
        vm.IsSearchOpen = opening;
        if (opening)
        {
   // 等待搜索框可见后再聚焦
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() => { SearchBox.Focus(); SearchBox.CaretIndex = 0; }));
        }
    }

   /// <summary>搜索框内按 Esc：有内容则清空搜索，已空则收起搜索框。</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (DataContext is QuickPanelViewModel vm)
            {
                if (!string.IsNullOrEmpty(SearchBox.Text))
                    vm.SearchText = string.Empty;   // 先清空关键字
                else
                    vm.IsSearchOpen = false;   // 已空 → 收起搜索框
            }
            e.Handled = true;
        }
    }

   // ==================== 菜单通用 ====================

    private static MenuItem MakeItem(string header, RoutedEventHandler handler, object? tag = null)
    {
        var mi = new MenuItem { Header = header };
        if (tag is not null) mi.Tag = tag;
        mi.Click += handler;
        return mi;
    }

    private void WireMenuState(ContextMenu cm)
    {
        cm.Opened += (_, _) => IsMenuOpen = true;
        cm.Closed += (_, _) =>
        {
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ContextIdle,
                new Action(() => IsMenuOpen = false));
        };
    }

   // ==================== 文件拖放创建动作（钉住模式） ====================

   /// <summary>拖拽悬停：仅钉住状态下允许放到空格上，否则忽略。</summary>
    private void Slot_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (!IsPinned)
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

   // 仅接受文件拖放
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

   /// <summary>拖放落地：从文件路径直接创建简单动作（跳过编辑器）。</summary>
    private void Slot_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!IsPinned) return;
        if (sender is not Button btn || btn.Tag is not SlotModel slot) return;

        var data = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        if (data is null || data.Length == 0) return;

        Logger.Info($"QuickPanel：拖放 {data.Length} 个文件到格子 ({slot.Row},{slot.Col})");
        FileDroppedOnSlot?.Invoke(this, (slot, data));
        e.Handled = true;
    }

   // ==================== 拖拽排序（手动实现） ====================

    private void Slot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _suppressClick = false;
        _floatDrag = false;
        SetDropTarget(null);   // 清掉上一次拖拽可能残留的目标高亮
        if (sender is Button btn && btn.Tag is SlotModel slot && slot.HasAction)
        {
            _dragSource = btn;
            _dragStart = e.GetPosition(this);
        }
    }

    private void Slot_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSource is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }

        Point pos = e.GetPosition(this);
        Vector diff = pos - _dragStart;
        if (!IsDragging && (Math.Abs(diff.X) > 4 || Math.Abs(diff.Y) > 4))
        {
            IsDragging = true;
   // 按住 Alt 拖出 → 标记为“悬浮到桌面”，仅显示半透明跟随图标，松开时才创建悬浮按钮。
            _floatDrag = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            if (_floatDrag && _dragSource?.Tag is SlotModel ghostSlot && ghostSlot.HasAction)
            {
                _floatGhostMoved = new Vector(0, 0);
                // 幽灵必须与按下点同一坐标基准：旧实现以格子中心初始化，却按
                // “当前鼠标 - 按下点”累加位移，不在格子正中按下时预览会偏移；
                // 而松手创建按钮又以当前光标为中心，最终落点与预览不一致。
                var dpi = VisualTreeHelper.GetDpi(this);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                var startScr = PointToScreen(_dragStart);
                var ghostRect = new Rect(startScr.X / sx - 24, startScr.Y / sy - 24, 48, 48);
                DragGhostWindow.ShowGhost(ghostSlot.Action!, ghostRect);
            }
            try { Mouse.Capture(_dragSource); } catch { /* 捕获失败不阻断 */ }
        }

        if (IsDragging)
        {
   // Alt 拖出模式下不参与排序 / 导出，仅移动半透明跟随图标直至松开。
            if (_floatDrag)
            {
                var step = diff - _floatGhostMoved;
                _floatGhostMoved = diff;
                DragGhostWindow.MoveGhostBy(step.X, step.Y);
                return;
            }

   // 指针拖出面板窗口外（带边距缓冲）→ 转为“拖出导出 .rpaction 文件”
   // PointToScreen 与窗口实际屏幕矩形同为物理像素（原 ScreenBounds 是 DIP，
   // 缩放≠100% 时边界判定整体错位）；窗口自身角点换算也自动跟随运行时 DPI 变化。
            var screenPos = PointToScreen(pos);
            var b0 = PointToScreen(new Point(0, 0));
            var b1 = PointToScreen(new Point(ActualWidth, ActualHeight));
            bool outsideMargin = screenPos.X < b0.X - ExportMargin
                              || screenPos.X > b1.X + ExportMargin
                              || screenPos.Y < b0.Y - ExportMargin
                              || screenPos.Y > b1.Y + ExportMargin;
            if (outsideMargin && _dragSource?.Tag is SlotModel srcSlot && srcSlot.HasAction)
            {
                BeginExportDrag(srcSlot.Action!);
                return;
            }

            Button? target = HitTestButton(pos);
   // 允许拖到任意格子（包括空格），但不能拖到自己
            SetDropTarget(target == _dragSource ? null : target);
        }
    }

    private void Slot_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (IsDragging)
        {
   // Alt 拖出 → 在松开位置把动作悬浮到桌面（原面板动作保留）。
            if (_floatDrag && _dragSource?.Tag is SlotModel srcSlot && srcSlot.HasAction)
            {
                DragGhostWindow.HideGhost();
                SetDropTarget(null);
                IsDragging = false;
                _floatDrag = false;
                _suppressClick = true;
                Mouse.Capture(null);
                _dragSource = null;
                e.Handled = true;
                FloatRequested?.Invoke(this, (srcSlot.Action!, null));
                return;
            }

            Point pos = e.GetPosition(this);
            Button? target = HitTestButton(pos);
            if (target is not null && target != _dragSource)
            {
   // 目标格子信息
                if (_dragSource?.Tag is SlotModel src && src.HasAction &&
                    target.Tag is SlotModel tgtSlot)
                {
                    ReorderRequested?.Invoke(this, (src.Action!.Id, tgtSlot.Row, tgtSlot.Col));
                }
            }

            SetDropTarget(null);
            IsDragging = false;
            _suppressClick = true;
            Mouse.Capture(null);
            _dragSource = null;
            e.Handled = true;
        }
        else
        {
            _dragSource = null;
        }
    }

    private void CancelDrag()
    {
        if (IsDragging)
        {
            DragGhostWindow.HideGhost();
            SetDropTarget(null);
            IsDragging = false;
            Mouse.Capture(null);
        }
        _floatDrag = false;
        _dragSource = null;
    }

   // ==================== 拖出导出 .rpaction ====================

   /// <summary>
   /// 把当前手动排序拖拽转为“拖出导出”：退出排序状态、释放鼠标捕获，
   /// 用 WPF 拖放把临时生成的 .rpaction 文件投递给桌面/资源管理器（落点即文件副本）。
   /// 导出不受钉住限制（导入才需钉住）；准备失败则静默放弃，用户仍可走右键“导出动作…”。
   /// </summary>
    private void BeginExportDrag(ActionBase action)
    {
   // 先退出手动排序拖拽，避免与 WPF 拖放抢鼠标
        SetDropTarget(null);
        IsDragging = false;
        Mouse.Capture(null);
        _dragSource = null;
        _exporting = true;

        try
        {
            var tempPath = ActionPackageService.PrepareDragExportFile(action);
            if (tempPath is null)
            {
                return;
            }

            var data = new System.Windows.DataObject();
            data.SetData(System.Windows.DataFormats.FileDrop, new[] { tempPath });
            System.Windows.DragDrop.DoDragDrop(this, data, System.Windows.DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Logger.Warn($"QuickPanel：拖出导出 .rpaction 失败：{ex.Message}");
        }
        finally
        {
            _exporting = false;
        }
    }

    private void SetDropTarget(Button? btn)
    {
        if (ReferenceEquals(_dropTarget, btn)) return;
        if (_dropTarget is not null)
        {
            // 必须清除本地值，让按钮样式里的主题画刷（SlotBorderBrush）重新生效。
            // 旧实现写死 _defaultBorder（浅灰 #DADADA），在深色卡片上就是一圈白边；
            // 拖拽经过多个格子后每格都残留白边，看起来像多选。
            _dropTarget.ClearValue(Button.BorderBrushProperty);
            _dropTarget.ClearValue(Button.BorderThicknessProperty);
        }
        _dropTarget = btn;
        if (_dropTarget is not null)
        {
            _dropTarget.BorderBrush = _accentBorder;
            _dropTarget.BorderThickness = new Thickness(2.5);
        }
    }

    /// <summary>拖拽中鼠标捕获意外丢失（Alt+Tab / 窗口失活等）时清掉目标高亮，避免残留边框。</summary>
    private void Slot_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (IsDragging)
        {
            // 必须走完整取消：只隐藏幽灵/清 _floatDrag 会留下 IsDragging=true 和旧 _dragSource，
            // 下一次点击（尤其点空格）会继续走拖拽分支，旧动作被当成刚拖入而重排。
            CancelDrag();
        }
    }

    private Button? HitTestButton(Point p)
    {
   // 使用 Filter 跳过拖拽源按钮（z-order 上层遮挡问题：
   // 后绘制的按钮在前面按钮之上，从前向后拖时 HitTest 会命中源而非目标）
        Button? result = null;
        VisualTreeHelper.HitTest(this, GetHitTestFilter, hitResult =>
        {
            if (FindButton(hitResult.VisualHit) is Button btn)
            {
                result = btn;
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return result;
    }

   // ==================== 文件夹列表浮层锚点 ====================

   /// <summary>
   /// 取某个动作所在格子的屏幕矩形（物理像素），供路径列表浮层定位。
   /// 找不到格子（搜索过滤/分组切换后）时回退到当前光标位置。
   /// </summary>
    public PathAnchor GetSlotAnchor(ActionBase action)
    {
        Button? btn = FindSlotButton(this, action.Id);
        if (btn is null || btn.ActualWidth <= 0)
        {
            var p = System.Windows.Forms.Cursor.Position;
            return new PathAnchor(p.X, p.Y, 0, 0, PreferRight: true);
        }

        var topLeft = btn.PointToScreen(new Point(0, 0));
        var bottomRight = btn.PointToScreen(new Point(btn.ActualWidth, btn.ActualHeight));

        return new PathAnchor(
            topLeft.X,
            topLeft.Y,
            Math.Abs(bottomRight.X - topLeft.X),
            Math.Abs(bottomRight.Y - topLeft.Y),
            PreferRight: true);
    }

   /// <summary>取某个动作所在格子的屏幕矩形（WPF DIP，与窗口 Left/Top 同坐标系）；找不到返回 null。</summary>
    public Rect? GetSlotScreenRectDip(ActionBase action)
    {
        Button? btn = FindSlotButton(this, action.Id);
        if (btn is null || btn.ActualWidth <= 0 || btn.ActualHeight <= 0)
        {
            return null;
        }

        var topLeft = btn.PointToScreen(new Point(0, 0));
        var bottomRight = btn.PointToScreen(new Point(btn.ActualWidth, btn.ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(btn);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        return new Rect(
            topLeft.X / sx,
            topLeft.Y / sy,
            Math.Abs(bottomRight.X - topLeft.X) / sx,
            Math.Abs(bottomRight.Y - topLeft.Y) / sy);
    }

    private static Button? FindSlotButton(DependencyObject root, string actionId)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b && b.Tag is SlotModel slot && slot.Action?.Id == actionId)
            {
                return b;
            }

            Button? nested = FindSlotButton(child, actionId);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private HitTestFilterBehavior GetHitTestFilter(DependencyObject o)
    {
   // 跳过拖拽源按钮及其子元素
        if (ReferenceEquals(o, _dragSource))
            return HitTestFilterBehavior.ContinueSkipSelfAndChildren;
        return HitTestFilterBehavior.Continue;
    }

    private static Button? FindButton(DependencyObject? o)
    {
        while (o is not null)
        {
            if (o is Button b) return b;
            o = VisualTreeHelper.GetParent(o);
        }
        return null;
    }
}
