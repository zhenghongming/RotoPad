using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using Point = System.Windows.Point;
using Image = System.Windows.Controls.Image;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfCursors = System.Windows.Input.Cursors;
using WpfSize = System.Windows.Size;
using WpfColor = System.Windows.Media.Color;
using CornerRadius = System.Windows.CornerRadius;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using MessageBox = System.Windows.MessageBox;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using Panel = System.Windows.Controls.Panel;
using RotoPad.Core.ViewModels;
using RotoPad.Storage.Config;

namespace RotoPad.App.Views;

/// <summary>
/// 分组与动作管理窗口（横向多页网格布局）。
/// 每个分组横向展示为一个动作网格，支持新建/编辑/删除/拖拽移动（含跨组）。
/// 下方内嵌轮盘菜单编辑（扇形分区风格），支持从动作格拖拽到轮盘槽位。
/// </summary>
public partial class GroupManageWindow : Window
{
    private readonly ActionPage _page;
    private readonly AppConfig _config;
    private readonly Func<ActionPage, bool, Task<bool>> _onSaved;
    private readonly RecycleBinService _recycleBin;
   // 点「取消」时丢弃轮盘 / 手势草稿（不动运行配置）；动作页区域的编辑即时生效，不回滚
    private bool _cancelRequested;
   // 面板外观（透明度 / 主题）改动后即时应用到中键面板；图标管理由 App 打开
    private readonly Action? _onAppearanceChanged;
    private readonly Action? _openIconManager;
    private GroupManageViewModel _vm = null!;

   // ---- 轮盘编辑状态 ----
   // 窗口内修改的是「工作副本」（草稿）：左侧预览/扇区/子动作/设置都只写草稿，
   // 点「保存并关闭」才把草稿一次性写回 _liveRadialCfg（运行中的配置），点「取消」直接丢弃草稿。
    private readonly RadialMenuConfig? _liveRadialCfg;
    private readonly RadialMenuConfig? _radialCfg;
    private readonly MouseGestureConfig _gestureCfg = null!;
    private readonly Dictionary<string, ActionBase> _actionById = new();
    private const double RadialCanvasSize = 400;

   // ---- 动作页自适应缩放 / 轮盘预览缩放平移 ----
    private const double ActionPageNaturalRowHeight = 64;   // 动作格 62 + 上下 Margin 2
    private const double ActionPageChromeHeight = 40;       // 卡片边框 + 内边距 + 标题行
    private const double ActionPageMinScale = 0.6;          // 再小就交给纵向滚动条兜底
    private const double RadialPreviewMinZoom = 0.75;
    private const double RadialPreviewMaxZoom = 3.0;
    private readonly ScaleTransform _actionPageScale = new(1, 1);
    private bool _splitRatioInitialized;
    private double _radialPreviewFitScale = 1.0;
    private double _radialPreviewZoom = 1.0;
    private double _radialPreviewPanX, _radialPreviewPanY;
    private bool _radialPreviewPanning;
    private Point _radialPreviewPanStart;

   // 每个扇形区域的数据与可视化元素
    private class SectorData
    {
        public RadialRing Ring { get; set; }
        public int Index { get; set; }
        public double StartAngleDeg { get; set; }   // 起始角度（度，-90 为正上方）
        public double EndAngleDeg { get; set; }   // 结束角度（度）
        public double InnerRadius { get; set; }   // 内弧半径
        public double OuterRadius { get; set; }   // 外弧半径
        public double CenterY { get; set; } = RadialCanvasSize / 2;
        public Path? HitPath { get; set; }   // 点击/悬停命中区（透明）
        public FrameworkElement? IconElement { get; set; }   // 图标元素
        public TextBlock? LabelElement { get; set; }   // 标签文本
        public FrameworkElement? SubBadgeElement { get; set; } // 子动作数量提示徽章
    }

    private readonly List<SectorData> _sectors = new();

   // ---- 拖拽状态（动作网格 → 轮盘） ----
    private SlotModel? _dragSourceSlot;
    private GroupPageModel? _dragSourceGroup;
    private Button? _dragSourceBtn;
    private bool _isDragging;
    private bool _suppressClick;
    private Point _dragStartPos;
    private Button? _dropTargetBtn;
   // 从网格拖到轮盘时携带的动作
    private ActionBase? _draggedActionForRadial;

   // ---- 拖拽状态（轮盘扇区 → 轮盘扇区：拖到有动作的位置互换，拖到空位则移动） ----
   // 自定义剪贴板格式只在本窗口进程内传递，载荷是不可序列化的轻量记录
    private const string SectorMoveFormat = "RotoPad.RadialSectorMove";
    private SectorData? _sectorDragSource;
    private Point _sectorDragStartPos;

   /// <summary>扇区搬运拖拽的载荷（源圈层 + 源索引）。</summary>
    private sealed class SectorMovePayload
    {
        public SectorMovePayload(RadialRing ring, int index)
        {
            Ring = ring;
            Index = index;
        }

        public RadialRing Ring { get; }
        public int Index { get; }
    }

    private static readonly SolidColorBrush _accentBorder = new(WpfColor.FromRgb(0x4C, 0x8B, 0xF5));

   // 扇区视觉运行时持有者（由当前主题重建；见 ApplyThemeVisuals，无经典样式分支）
   // 填充类改为 Brush —— 辉光主题是整盘径向渐变，不再是纯色
    private Brush _sectorFillEmpty = new SolidColorBrush(WpfColor.FromRgb(0xFA, 0xFA, 0xFA));
    private Brush _sectorFillHover = new SolidColorBrush(WpfColor.FromRgb(0xFF, 0xF5, 0xF0));
    private SolidColorBrush _sectorStrokeDefault = new(WpfColor.FromRgb(0xAA, 0xAA, 0xAA));
    private SolidColorBrush _sectorStrokeHover = new(WpfColor.FromRgb(0xE5, 0x4B, 0x35));
    private Brush _sectorDragOverFill = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF0, 0xFF));
    private SolidColorBrush _sectorDragOverStroke = new(WpfColor.FromRgb(0x4C, 0x8B, 0xF5));
    private Brush _hubFillBrush = new SolidColorBrush(WpfColor.FromRgb(0xF0, 0xF2, 0xF5));
    private SolidColorBrush _hubStrokeBrush = new(WpfColor.FromRgb(0xAA, 0xAA, 0xAA));
    private Brush _extFillEmpty = new SolidColorBrush(WpfColor.FromRgb(0xF0, 0xF0, 0xF0));
    private SolidColorBrush _extStrokeDefault = new(WpfColor.FromRgb(0xAA, 0xAA, 0xAA));

   // 2D 视觉优化预览（与弹出轮盘同步）：动作扇区填充、空槽弱描边、徽章字色、图标底座
    private Brush _sectorFillNormal = new SolidColorBrush(WpfColor.FromRgb(0xFA, 0xFA, 0xFA));
    private Brush _emptyStrokeBrush = new SolidColorBrush(WpfColor.FromRgb(0xAA, 0xAA, 0xAA));
    private Brush _themedBadgeTextBrush = Brushes.White;
    private Brush _baseDiscFillBrush = new SolidColorBrush(WpfColor.FromRgb(0xFA, 0xFA, 0xFA));
    private System.Windows.Media.Effects.DropShadowEffect? _raisedShadowEffect;
    private Brush _iconTileFillBrush = Brushes.Transparent;
    private Brush _iconTileBorderBrush = Brushes.Transparent;

   // ★ 轮盘外观主题：主题统一驱动预览画布材质（经典样式已移除，恒为非空）
    private RadialWheelThemeProfile _wheelTheme = null!;
    private Radial3DRenderContext? _previewCtx3D;
    private HoloCamera _previewHoloBaseCam;
    private System.Windows.Threading.DispatcherTimer? _previewHoloParallaxTimer;
    private double _previewParallaxTargetNx, _previewParallaxTargetNy;
    private double _previewParallaxCurNx, _previewParallaxCurNy;
   // 全息预览每个扇区的 2D 叠层容器（Canvas）登记表：HoloOverlayShifts 里存的是 TranslateTransform，不能当 Visual 找父级
    private readonly Dictionary<(RadialRing, int), Canvas> _previewHoloSlotHosts = new();

    /// <summary>样式单选选项（顺序固定：经典平面（默认）→ 精密阶梯机械盘 → 实体键帽转盘 → 微倾透视全息转盘）。</summary>
    private sealed record Radial3DStyleOption(Radial3DStyle Style, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly Radial3DStyleOption[] _radial3DStyleOptions =
    [
        new(Radial3DStyle.Flat, "经典平面（关闭 3D）"),
        new(Radial3DStyle.MachinedDeck, "精密阶梯机械盘"),
        new(Radial3DStyle.TactileHardware, "实体键帽转盘"),
        new(Radial3DStyle.TiltedHolo, "微倾透视全息转盘")
    ];
    private Brush _themedBorderBrush = Brushes.Transparent;
    private Brush? _themedLabelBrush;
    private Brush? _themedBadgeBrush;
    private double _themedStrokeW = 1;
    private double _themedHoverStrokeW = 1.7;
    private DropShadowEffect? _sectorShadowEffect;
    private DropShadowEffect? _sectorHoverShadowEffect;
    private DropShadowEffect? _hubGlowEffect;   // 辉光主题的 hub 光环

   // 扩展圈默认通用操作名（顺时针从正上方开始）
   //   0=上:切换窗口  1=右上:显示面板  2=右:前进  3=右下:关闭文档
   //   4=下:末尾      5=左下:回车      6=左:后退  7=左上:关闭窗口
    private static readonly string[] _extensionDefaults =
    {
        "切换窗口", "显示面板", "前进", "关闭文档",
        "末尾", "回车", "后退", "关闭窗口"
    };

    public GroupManageWindow(ActionPage page, AppConfig config, Func<ActionPage, bool, Task<bool>> onSaved, RecycleBinService recycleBin,
                            RadialMenuConfig? radialCfg = null, IEnumerable<ActionBase>? availableActions = null,
                            Action? onAppearanceChanged = null, Action? openIconManager = null)
    {
        InitializeComponent();
        ApplyInitialWorkAreaSize();
        Icon = AppIcon.WpfIcon;
   // 启动不再强制最大化：按工作区（已排除任务栏）计算合适的普通窗口尺寸，仍可手动最大化/还原
        RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, GmMinBtn, GmMaxBtn, GmCloseBtn,
            allowMaximize: true, cornerRadius: 12, fitToWorkAreaOnLoad: true, maximizeOnLoad: false);
        _page = page;
        _config = config;
        _onSaved = onSaved;
        _recycleBin = recycleBin;
        _liveRadialCfg = radialCfg;
        _radialCfg = radialCfg?.Clone();
        _gestureCfg = _config.MouseGestures.Clone();
        _onAppearanceChanged = onAppearanceChanged;
        _openIconManager = openIconManager;

        _vm = new GroupManageViewModel(page, config);
        _vm.PageChanged += (_, _) => ActionPageChanged?.Invoke(this, EventArgs.Empty);
        DataContext = _vm;
        GroupGridsHost.LayoutTransform = _actionPageScale;

   // 构建动作 Id → ActionBase 索引（轮盘编辑用）
        if (availableActions is not null)
        {
            foreach (var a in availableActions)
                _actionById[a.Id] = a;
        }
   // 清理旧版本可能遗留的悬空引用（动作已不存在）：运行配置与草稿一并处理，避免打开后仍显示空槽位/无效手势
        PruneOrphanReferencesOnOpen();

   // 初始化面板外观控件（透明度 / 主题 / 图标管理）
        InitPanelAppearanceUI();

   // 初始化轮盘设置控件
        InitRadialSettingsUI();

   // 初始化鼠标手势设置控件
        InitGestureSettingsUI();

   // 有动作在所在分组里放不下、被分流到了别的分组 → 提示用户它去了哪里
        _vm.OverflowRelocated += OnOverflowRelocated;

   // 扩展模式入口热键已迁到「设置 → 常规」，此处不再初始化/写回该控件。

   // 若有轮盘配置，构建扇形画布
        if (_radialCfg is not null)
            BuildRadialSectors();

   // 关窗时落盘：动作页区域的改动即时生效，关窗时统一写盘。
   // 「保存并关闭」/ 右上角 ×：把界面值刷进草稿，再把草稿一次性提交到运行配置（轮盘/扇区/子动作/手势）并保存；
   // 「取消」：不提交草稿、不写配置落盘——运行中的轮盘/热键/手势保持打开窗口前的状态。
        Closing += (_, _) =>
        {
            if (_cancelRequested)
            {
                _ = _onSaved(_page, false);
                return;
            }

            CommitSettingsDraft();
            _ = _onSaved(_page, true);
        };

   // 界面深浅色调切换时刷新由代码构造的文字（布局提示里的数字颜色来自主题 Token）
        UiTheme.Changed += OnUiThemeChanged;
        RadialEditorCanvas.MouseMove += RadialEditorCanvas_ParallaxMouseMove;
        RadialEditorCanvas.MouseLeave += RadialEditorCanvas_ParallaxMouseLeave;
        ActionPagesScroll.SizeChanged += (_, _) => UpdateActionPageScale();
        Loaded += (_, _) =>
        {
   // 首次布局完成后再按行数分配上下高度比例并计算缩放/适应比例
            InitializeInitialSplitRatio();
            UpdateActionPageScale();
            UpdateRadialPreviewFit();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateActionPageScale();
                UpdateRadialPreviewFit();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        Closed += (_, _) =>
        {
            UiTheme.Changed -= OnUiThemeChanged;
            StopPreviewHoloParallax(resetMatrix: false);
        };
    }

   // ================================================================
   //  窗口初始尺寸 / 上下区域比例 / 动作页等比缩放 / 轮盘预览缩放平移
   // ================================================================

   /// <summary>
   /// 启动时的普通窗口尺寸：按主屏工作区（<see cref="SystemParameters.WorkArea"/> 已排除任务栏）计算，
   /// 高度取约 92%（上限 1000），宽度取约 82%（上限 1280）；工作区较小（高 DPI/小屏）时自动夹紧到工作区内。
   /// </summary>
    private void ApplyInitialWorkAreaSize()
    {
        var wa = SystemParameters.WorkArea;
        if (wa.Width <= 0 || wa.Height <= 0) return;

        MinWidth = Math.Min(MinWidth, wa.Width);
        MinHeight = Math.Min(MinHeight, wa.Height);

        double maxW = Math.Max(MinWidth, Math.Min(1280, wa.Width - 16));
        double targetW = Math.Max(Math.Min(1080, wa.Width), wa.Width * 0.82);
        Width = Math.Min(Math.Max(targetW, MinWidth), maxW);

        double maxH = Math.Max(MinHeight, Math.Min(1000, wa.Height - 16));
        double targetH = Math.Max(Math.Min(640, wa.Height), wa.Height * 0.92);
        Height = Math.Min(Math.Max(targetH, MinHeight), maxH);
    }

   /// <summary>
   /// 按当前行数分配上下两区的初始高度比例：行数多时上方最多占 52%（下方轮盘仍保留足够空间），
   /// 动作页再由 <see cref="UpdateActionPageScale"/> 等比缩小；之后用户可通过分隔条自由拖动。
   /// </summary>
    private void InitializeInitialSplitRatio()
    {
        if (_splitRatioInitialized) return;
        double total = ActionPagesRow.ActualHeight + RadialEditorRow.ActualHeight;
        if (total <= 0) return;

        int rows = _vm is not null && _vm.GroupPages.Count > 0 ? _vm.GroupPages[0].Rows : _config.PanelRows;
        if (rows <= 0) rows = 5;

   // 动作页自然高度（未缩放时刚好完整显示）+ 外层边框内边距(14) + 横向滚动条余量(10)
        double wantTop = rows * ActionPageNaturalRowHeight + ActionPageChromeHeight + 24;
        double ratio = Math.Clamp(wantTop / total, 0.28, 0.52);
        ActionPagesRow.Height = new GridLength(ratio, GridUnitType.Star);
        RadialEditorRow.Height = new GridLength(1 - ratio, GridUnitType.Star);
        _splitRatioInitialized = true;
    }

   /// <summary>
   /// 上方动作页等比缩放：可用高度分给纵向滚动条余量后，按「行数 × 单行高度 + 标题/边框」求比例，
   /// 只缩小不放大（默认 5 行通常 1.0），最多缩到 0.6；更小由外层 ScrollViewer 纵向滚动兜底。
   /// 使用 LayoutTransform，拖拽命中与落点坐标由 WPF 自动换算，原有扇区/网格拖拽逻辑无需改动。
   /// </summary>
    private void UpdateActionPageScale()
    {
        if (ActionPagesScroll is null) return;
        double avail = ActionPagesScroll.ActualHeight - 10; // 预留底部横向滚动条
        if (avail <= 0) return;

        int rows = _vm is not null && _vm.GroupPages.Count > 0 ? _vm.GroupPages[0].Rows : _config.PanelRows;
        if (rows <= 0) rows = 5;

        double natural = rows * ActionPageNaturalRowHeight + ActionPageChromeHeight;
        double scale = Math.Clamp(avail / natural, ActionPageMinScale, 1.0);
        scale = Math.Round(scale, 3);
        if (Math.Abs(_actionPageScale.ScaleX - scale) < 0.0005 && Math.Abs(_actionPageScale.ScaleY - scale) < 0.0005)
            return;

        _actionPageScale.ScaleX = scale;
        _actionPageScale.ScaleY = scale;
    }

   // ---- 轮盘预览：适应窗口缩放 + 用户缩放/平移（全鼠标操作） ----

    private void UpdateRadialPreviewFit()
    {
        if (RadialPreviewHost is null) return;
        double w = RadialPreviewHost.ActualWidth, h = RadialPreviewHost.ActualHeight;
        if (w <= 0 || h <= 0) return;
        _radialPreviewFitScale = Math.Min(w, h) / RadialCanvasSize;
        ClampRadialPreviewPan();
        ApplyRadialPreviewTransform();
    }

    private void ApplyRadialPreviewTransform()
    {
        if (RadialPreviewScale is null || RadialPreviewPan is null) return;
        double s = _radialPreviewFitScale * _radialPreviewZoom;
        RadialPreviewScale.ScaleX = s;
        RadialPreviewScale.ScaleY = s;
        RadialPreviewPan.X = _radialPreviewPanX;
        RadialPreviewPan.Y = _radialPreviewPanY;

        if (TxtRadialZoom is not null)
            TxtRadialZoom.Text = $"{Math.Round(_radialPreviewZoom * 100):0}%";
   // 放大后才允许拖空白处平移；扇区自身的光标（Hand/SizeAll）会覆盖此继承值
        RadialEditorCanvas.Cursor = _radialPreviewZoom > 1.001 ? WpfCursors.SizeAll : null;
    }

    private void ClampRadialPreviewPan()
    {
        if (_radialPreviewZoom <= 1.001)
        {
            _radialPreviewPanX = _radialPreviewPanY = 0;
            return;
        }
   // 至少保证轮盘中心仍在预览区内，拖不丢
        double maxX = Math.Max(0, RadialPreviewHost.ActualWidth * 0.5);
        double maxY = Math.Max(0, RadialPreviewHost.ActualHeight * 0.5);
        _radialPreviewPanX = Math.Clamp(_radialPreviewPanX, -maxX, maxX);
        _radialPreviewPanY = Math.Clamp(_radialPreviewPanY, -maxY, maxY);
    }

    /// <summary>设置轮盘预览的用户缩放倍数（1.0=适应窗口），可选以预览区内的某个点为锚点（滚轮缩放到光标处）。</summary>
    private void SetRadialPreviewZoom(double zoom, Point? anchor = null)
    {
        zoom = Math.Clamp(zoom, RadialPreviewMinZoom, RadialPreviewMaxZoom);
        if (Math.Abs(zoom - _radialPreviewZoom) < 0.0005) return;

        double w = RadialPreviewHost.ActualWidth, h = RadialPreviewHost.ActualHeight;
        if (w > 0 && h > 0)
        {
            var a = anchor ?? new Point(w / 2, h / 2);
            double mx = a.X - w / 2, my = a.Y - h / 2;
            double ratio = zoom / _radialPreviewZoom;
   // 保持锚点下的轮盘内容不动：pan' = m - (s'/s) * (m - pan)
            _radialPreviewPanX = mx - ratio * (mx - _radialPreviewPanX);
            _radialPreviewPanY = my - ratio * (my - _radialPreviewPanY);
        }

        _radialPreviewZoom = zoom;
        ClampRadialPreviewPan();
        ApplyRadialPreviewTransform();
    }

    private void ResetRadialPreviewView()
    {
        EndRadialPreviewPan();
        _radialPreviewZoom = 1.0;
        _radialPreviewPanX = _radialPreviewPanY = 0;
        ApplyRadialPreviewTransform();
    }

    private void RadialPreviewHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRadialPreviewFit();

    private void RadialPreviewHost_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        double factor = Math.Pow(1.12, e.Delta / 120.0);
        SetRadialPreviewZoom(_radialPreviewZoom * factor, e.GetPosition(RadialPreviewHost));
        e.Handled = true;
    }

    private void RadialPreviewHost_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && IsRadialPreviewInteractive(src)) return;

        if (e.ClickCount == 2)
        {
            ResetRadialPreviewView();
            e.Handled = true;
            return;
        }

        if (_radialPreviewZoom <= 1.001 || e.LeftButton != MouseButtonState.Pressed) return;
        _radialPreviewPanning = true;
        _radialPreviewPanStart = e.GetPosition(RadialPreviewHost);
        RadialPreviewHost.CaptureMouse();
        e.Handled = true;
    }

    private void RadialPreviewHost_PreviewMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_radialPreviewPanning) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndRadialPreviewPan();
            return;
        }

        var p = e.GetPosition(RadialPreviewHost);
        _radialPreviewPanX += p.X - _radialPreviewPanStart.X;
        _radialPreviewPanY += p.Y - _radialPreviewPanStart.Y;
        _radialPreviewPanStart = p;
        ClampRadialPreviewPan();
        ApplyRadialPreviewTransform();
        e.Handled = true;
    }

    private void RadialPreviewHost_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_radialPreviewPanning) return;
        EndRadialPreviewPan();
        e.Handled = true;
    }

    private void RadialPreviewHost_LostMouseCapture(object sender, WpfMouseEventArgs e) => _radialPreviewPanning = false;

    private void EndRadialPreviewPan()
    {
        _radialPreviewPanning = false;
        if (RadialPreviewHost.IsMouseCaptured) RadialPreviewHost.ReleaseMouseCapture();
    }

   /// <summary>预览区内的扇区、提示/缩放浮层与按钮：这些位置保留原有交互，不触发拖空白平移/双击复位。</summary>
    private bool IsRadialPreviewInteractive(DependencyObject src)
    {
        DependencyObject? cur = src;
        while (cur is not null && !ReferenceEquals(cur, RadialPreviewHost))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
            if (cur is System.Windows.Shapes.Path { Tag: SectorData }) return true;
            if (ReferenceEquals(cur, RadialPreviewHint) || ReferenceEquals(cur, RadialZoomBar)) return true;
            cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void RadialZoomIn_Click(object sender, RoutedEventArgs e) => SetRadialPreviewZoom(_radialPreviewZoom * 1.25);

    private void RadialZoomOut_Click(object sender, RoutedEventArgs e) => SetRadialPreviewZoom(_radialPreviewZoom / 1.25);

    private void RadialZoomReset_Click(object sender, RoutedEventArgs e) => ResetRadialPreviewView();

   // ================================================================
   //  面板外观（迁入 / 风格化）：动作页风格 / 透明度 / 图标管理
   //  风格候选与轮盘风格一一对应（8 款，含背景渐变）；切换后既写入 _config，
   //  也即时套用到**下方动作页预览**与中键面板（_onAppearanceChanged），落盘走关窗时的 _onSaved。
   // ================================================================

    private void InitPanelAppearanceUI()
    {
        if (PanelStyleCombo is null) return;

        InitPanelStyleCombo();

        double alpha = Math.Clamp(_config.PanelOpacity, 0.4, 1.0);
        SliderAppearanceOpacity.Value = alpha;
        TxtAppearanceOpacityPct.Text = $"{alpha:P0}";
        SliderAppearanceOpacity.ValueChanged += (_, _) =>
        {
            _config.PanelOpacity = SliderAppearanceOpacity.Value;
            TxtAppearanceOpacityPct.Text = $"{SliderAppearanceOpacity.Value:P0}";
            _onAppearanceChanged?.Invoke();
        };
    }

   /// <summary>
   /// （重）绑定动作页风格下拉。重新加载 styles.json 后再次调用即可刷新候选，
   /// 所以事件用命名方法 + 先解绑，避免重复挂。
   /// </summary>
    private void InitPanelStyleCombo()
    {
        if (PanelStyleCombo is null) return;

   // 风格下拉：匿名对象 + DisplayMemberPath/SelectedValuePath（Id 为字符串，与轮盘风格同源命名）
        PanelStyleCombo.ItemsSource = PanelStyles.All.Select(s => new { s.Id, s.Name }).ToArray();
        PanelStyleCombo.DisplayMemberPath = "Name";
        PanelStyleCombo.SelectedValuePath = "Id";

   // ★ 旧 Id 由 Resolve 映射成新 Id 并写回（默认柔纸微光 Paperglow，注意不是第一项）
        var current = PanelStyles.Resolve(_config.PanelStyle);
        _config.PanelStyle = current.Id;
        PanelStyleCombo.SelectedValue = current.Id;   // 先设值再接事件，避免初始化时误触发
        ApplyPanelStyle(current);   // 下方动作页立即按该风格预览

        PanelStyleCombo.SelectionChanged -= OnPanelStyleChanged;
        PanelStyleCombo.SelectionChanged += OnPanelStyleChanged;
    }

    private void OnPanelStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelStyleCombo.SelectedValue is not string id) return;
        var style = PanelStyles.Resolve(id);
        if (string.Equals(style.Id, _config.PanelStyle, StringComparison.OrdinalIgnoreCase)) return;
        _config.PanelStyle = style.Id;
        ApplyPanelStyle(style);
        _onAppearanceChanged?.Invoke();
        Logger.Info($"GroupManage: 动作页风格 → {style.Name}（{style.Id}）");
    }

   /// <summary>
   /// 把风格套到「下方的动作页」预览：**每张动作页卡片各自一块径向渐变背景**（中心亮 → 四角暗，
   /// 与轮盘、中键面板同一语言），外加卡片描边、动作格子、文字与强调色。
   /// 全部走 Window.Resources 里的 DynamicResource 画笔，替换资源即可即时刷新，无需重建控件。
   /// </summary>
    private void ApplyPanelStyle(PanelStyleProfile style)
    {
        var c = style.Colors;
   // ★ 渐变铺在单张动作页上（不是外层工作区）：卡片之间界限清楚，才看得出「中心亮、四周暗」
        SetPreviewBrush("ActionGroupBgBrush", c.PanelBackground, c.PanelBackgroundEnd);
        SetPreviewBrush("ActionGroupBorderBrush", c.PanelBorder);
        SetPreviewBrush("ActionSlotBgBrush", c.SlotBackground);
        SetPreviewBrush("ActionSlotBorderBrush", c.SlotBorder);
        SetPreviewBrush("ActionSlotHoverBgBrush", c.SlotHoverBackground);
        SetPreviewBrush("ActionTextPrimaryBrush", c.TextPrimary);
        SetPreviewBrush("ActionTextSecondaryBrush", c.TextSecondary);
        SetPreviewBrush("ActionTextMutedBrush", c.TextMuted);
        SetPreviewBrush("ActionTextFaintBrush", c.TextFaint);
        SetPreviewBrush("ActionAccentBrush", c.Accent);
        SetPreviewBrush("ActionOnAccentBrush", c.TextOnAccent);
    }

   /// <summary>
   /// 写预览画笔：外缘色非空且不同 → **径向渐变**（中心亮 → 外缘暗，与轮盘一致），否则纯色。
   /// </summary>
    private void SetPreviewBrush(string key, string hex, string? hexEnd = null)
    {
        try
        {
            Resources[key] = PanelBackgroundBrush.Create(hex, hexEnd);
        }
        catch
        {
   // 颜色解析失败保留 XAML 里的默认画笔
        }
    }

   /// <summary>头部「图标管理」按钮：交给 App 打开图标库（含面板隐藏/置顶等既有处理）。</summary>
    private void PanelIconManager_Click(object sender, RoutedEventArgs e) => _openIconManager?.Invoke();

   // ================================================================
   //  轮盘设置面板初始化与读写
   // ================================================================

    private void InitRadialSettingsUI()
    {
        if (_radialCfg is null) return;

   // ===== 只读取初始值到 UI 控件，不立即写入配置（保存时才 Flush） =====

   // ★ 轮盘风格主题：置于最前，先确定 _wheelTheme 再初始化颜色行/预览
   //   Resolve 会把旧 Id（paper/obsidian/…）映射成新 Id 并写回配置，
   //   避免"旧配置落到第一项（暗色深海辉光）"这种静默改色。
   //   候选来自 styles.json，重新加载后由 RefreshWheelStyleCombo 重建。
        WheelStyleCombo.SelectionChanged += (_, _) => UpdateWheelStyleDependentUI();
        RefreshWheelStyleCombo();

   // 启用轮盘菜单
        RadialEnabledCheck.IsChecked = _config.RadialMenuEnabled;

   // 触发键 ComboBox
        RadialTriggerCombo.ItemsSource = Enum.GetValues<RadialTriggerButton>();
        RadialTriggerCombo.SelectedItem = _radialCfg.TriggerButton;

   // 热键
        RadialHotkeyText.Text = _config.RadialMenuHotkey ?? string.Empty;

   // 尺寸（正整数 300–1200，步进 20；旧配置里的异常小数/越界值在此归一化显示）
        RadialSizeInput.Value = (int)RadialMenuConfig.ClampRingSize(_radialCfg.RingSize);

   // 超时（正整数毫秒，1–100000，步进 500；<=0 旧配置按默认 20000 显示）
        RadialTimeoutInput.Value = RadialMenuConfig.ClampTimeoutMs(_radialCfg.TimeoutMs);

   // CheckBoxes（外圈16格需要即时重建预览画布，但不写配置）
        RadialOuter16Check.IsChecked = _radialCfg.OuterRing16;
        RadialOuter16Check.Checked += (_, _) => RebuildIfReady();
        RadialOuter16Check.Unchecked += (_, _) => RebuildIfReady();

        RadialThirdRingCheck.IsChecked = _radialCfg.ThirdRingEnabled;
        RadialThirdRingCheck.Checked += (_, _) => RebuildIfReady();
        RadialThirdRingCheck.Unchecked += (_, _) => RebuildIfReady();

        UpdateRadialLayoutHint();   // 勾选状态文字：外圈显示更多动作（当前圈格布局，数字高亮）

        RadialOuterTextCheck.IsChecked = _radialCfg.OuterTextLayout;
        RadialOuterTextCheck.Checked += (_, _) => OnOuterTextLayoutChanged();
        RadialOuterTextCheck.Unchecked += (_, _) => OnOuterTextLayoutChanged();
        RadialHideLabelCheck.IsChecked = _radialCfg.HideLabelIfIcon;
        RadialHideLabelCheck.Checked += (_, _) => OnHideLabelIfIconChanged();
        RadialHideLabelCheck.Unchecked += (_, _) => OnHideLabelIfIconChanged();

   // 2D（经典平面）专属视觉选项：先设初值再挂事件，避免初始化触发多余重建
        WireFlatVisualCheck(RadialCleanVisualCheck, _radialCfg.CleanEmptySlots, v => _radialCfg.CleanEmptySlots = v);
        WireFlatVisualCheck(RadialIconTileCheck, _radialCfg.UniformIconTile, v => _radialCfg.UniformIconTile = v);
        WireFlatVisualCheck(RadialFullNameHintCheck, _radialCfg.ShowFullNameHint, v => _radialCfg.ShowFullNameHint = v);
        WireFlatVisualCheck(RadialAnimCheck, _radialCfg.WheelAnimationsEnabled, v => _radialCfg.WheelAnimationsEnabled = v);

   // 3D 专属视觉选项（同样先写初值再挂 Checked/Unchecked，避免初始化多触发一次重建）
        WireFlatVisualCheck(RadialCleanEmpty3DCheck, _radialCfg.CleanEmpty3D, v => _radialCfg.CleanEmpty3D = v);
        WireFlatVisualCheck(RadialFullName3DPillCheck, _radialCfg.FullName3DPill, v => _radialCfg.FullName3DPill = v);

        RadialConstrainCheck.IsChecked = _radialCfg.ConstrainToScreen;
        RadialAutoMoveCheck.IsChecked = _radialCfg.AutoMovePointer;

   // 轮盘透明度滑块（整窗语义；只更新百分比文字 + 预览，不写配置）
        SliderPanelOpacity.Value = _radialCfg.PanelOpacity;
        SliderPanelOpacity.ValueChanged += (_, _) =>
        {
            TxtPanelOpacityPct.Text = $"{SliderPanelOpacity.Value:P0}";
            BuildRadialSectors();
        };
        TxtPanelOpacityPct.Text = $"{_radialCfg.PanelOpacity:P0}";

   // 3D 立体样式单选下拉（A → C → B → 经典平面）+ 方向 B 视差微倾开关
        Wheel3DStyleCombo.ItemsSource = _radial3DStyleOptions;
        var cur3D = _radial3DStyleOptions.FirstOrDefault(o => o.Style == _radialCfg.Effective3DStyle)
                    ?? _radial3DStyleOptions[0];
        Wheel3DStyleCombo.SelectedItem = cur3D;
        Wheel3DStyleCombo.SelectionChanged += (_, _) => UpdateWheel3DStyleDependentUI();
        RadialHoloParallaxCheck.IsChecked = _radialCfg.HoloParallaxTilt;
        RadialHoloParallaxCheck.Checked += (_, _) => OnHoloParallaxCheckChanged();
        RadialHoloParallaxCheck.Unchecked += (_, _) => OnHoloParallaxCheckChanged();
        UpdateWheel3DStyleDependentUI(rebuildPreview: false);
    }

    private void WireFlatVisualCheck(System.Windows.Controls.CheckBox box, bool initial, Action<bool> setter)
    {
        box.IsChecked = initial;
        box.Checked += (_, _) => { setter(true); if (IsLoaded) BuildRadialSectors(); };
        box.Unchecked += (_, _) => { setter(false); if (IsLoaded) BuildRadialSectors(); };
    }

    private void OnOuterTextLayoutChanged()
    {
        if (_radialCfg is not null)
            _radialCfg.OuterTextLayout = RadialOuterTextCheck.IsChecked == true;
        if (IsLoaded)
            BuildRadialSectors();
    }

    private void OnHideLabelIfIconChanged()
    {
        if (_radialCfg is not null)
            _radialCfg.HideLabelIfIcon = RadialHideLabelCheck.IsChecked == true;
        if (IsLoaded)
            BuildRadialSectors();
    }

    private void OnHoloParallaxCheckChanged()
    {
        if (_radialCfg is not null)
            _radialCfg.HoloParallaxTilt = RadialHoloParallaxCheck.IsChecked == true;

        if (_previewCtx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: not null })
        {
            StopPreviewHoloParallax(resetMatrix: true);
            return;
        }

        if (_radialCfg?.HoloParallaxTilt == true)
        {
            if (RadialEditorCanvas.IsMouseOver)
            {
                var pos = Mouse.GetPosition(RadialEditorCanvas);
                UpdatePreviewHoloParallaxTarget(pos);
            }
        }
        else
        {
   // 取消勾选：立即平滑回正并停止视差跟随
            _previewParallaxTargetNx = 0;
            _previewParallaxTargetNy = 0;
            StartPreviewHoloParallaxTimer();
        }
    }

    private void UpdateWheel3DStyleDependentUI(bool rebuildPreview = true)
    {
        var style3D = (Wheel3DStyleCombo.SelectedItem as Radial3DStyleOption)?.Style
                      ?? Radial3DStyle.Flat;
   // 立即同步当前选中的 3D 样式到配置对象（与 OuterRing16/ThirdRingEnabled 一致），
   // 确保切换下拉后 BuildRadialSectors 即时按新样式重绘左侧预览画布。
        if (_radialCfg is not null)
        {
            _radialCfg.Wheel3DStyle = style3D;
            _radialCfg.HoloParallaxTilt = RadialHoloParallaxCheck.IsChecked == true;
        }
        RadialHoloParallaxCheck.Visibility = style3D == Radial3DStyle.TiltedHolo
            ? Visibility.Visible
            : Visibility.Collapsed;
        Flat2DVisualPanel.Visibility = style3D == Radial3DStyle.Flat
            ? Visibility.Visible
            : Visibility.Collapsed;
        Style3DVisualPanel.Visibility = style3D == Radial3DStyle.Flat
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (rebuildPreview && IsLoaded)
            BuildRadialSectors();
    }

   /// <summary>
   /// 把界面控件值刷进草稿，再把草稿一次性写回运行配置（仅「保存并关闭」/ 右上角关闭时调用）。
   /// 草稿通过深拷贝提交，之后窗口内对象与运行配置互不影响。
   /// </summary>
    private void CommitSettingsDraft()
    {
        FlushRadialSettings();
        FlushGestureSettings();
        if (_radialCfg is not null)
            _liveRadialCfg?.CopyFrom(_radialCfg);
        _config.MouseGestures.CopyFrom(_gestureCfg);
    }

   /// <summary>将所有 UI 控件的当前值写入草稿（仅在「保存并关闭」时调用）。</summary>
    private void FlushRadialSettings()
    {
        if (_radialCfg is null) return;

        _config.RadialMenuEnabled = RadialEnabledCheck.IsChecked == true;

        if (RadialTriggerCombo.SelectedItem is RadialTriggerButton btn)
            _radialCfg.TriggerButton = btn;

        _config.RadialMenuHotkey = RadialHotkeyText.Text;

   // 控件已按 300–1200 / 1–100000 步进与钳制，这里再兜底钳制后写入草稿
        _radialCfg.RingSize = RadialMenuConfig.ClampRingSize(RadialSizeInput.Value);
        _radialCfg.TimeoutMs = RadialMenuConfig.ClampTimeoutMs((int)Math.Round(RadialTimeoutInput.Value));

        _radialCfg.OuterRing16 = RadialOuter16Check.IsChecked == true;
        _radialCfg.ThirdRingEnabled = RadialThirdRingCheck.IsChecked == true;
        _radialCfg.OuterTextLayout = RadialOuterTextCheck.IsChecked == true;
        _radialCfg.HideLabelIfIcon = RadialHideLabelCheck.IsChecked == true;
        _radialCfg.ConstrainToScreen = RadialConstrainCheck.IsChecked == true;
        _radialCfg.AutoMovePointer = RadialAutoMoveCheck.IsChecked == true;

   // ★ 轮盘风格主题
        _radialCfg.WheelStyle = (WheelStyleCombo.SelectedItem as RadialWheelThemeProfile)?.Id
                                ?? RadialWheelTheme.DefaultId;

   // 轮盘 3D 立体展示样式与方向 B 视差微倾选项
        if (Wheel3DStyleCombo.SelectedItem is Radial3DStyleOption opt3D)
            _radialCfg.Wheel3DStyle = opt3D.Style;
        _radialCfg.HoloParallaxTilt = RadialHoloParallaxCheck.IsChecked == true;

   // 2D 视觉优化选项
        _radialCfg.CleanEmptySlots = RadialCleanVisualCheck.IsChecked == true;
        _radialCfg.UniformIconTile = RadialIconTileCheck.IsChecked == true;
        _radialCfg.ShowFullNameHint = RadialFullNameHintCheck.IsChecked == true;
        _radialCfg.WheelAnimationsEnabled = RadialAnimCheck.IsChecked == true;

   // 3D 视觉优化选项
        _radialCfg.CleanEmpty3D = RadialCleanEmpty3DCheck.IsChecked == true;
        _radialCfg.FullName3DPill = RadialFullName3DPillCheck.IsChecked == true;

   // 轮盘透明度（整窗语义）
        _radialCfg.PanelOpacity = SliderPanelOpacity.Value;
    }

   // ================================================================
   //  鼠标手势设置面板初始化与读写
   // ================================================================

   /// <summary>将手势草稿初值读入 UI 控件（不写回运行配置，保存时才 Flush）。</summary>
    private void InitGestureSettingsUI()
    {
        var g = _gestureCfg;
        GestureEnabledCheck.IsChecked = g.Enabled;
        GestureTriggerCombo.ItemsSource = System.Enum.GetValues<GestureTriggerButton>();
        GestureTriggerCombo.SelectedItem = g.TriggerButton;
        GestureToleranceInput.Value = Math.Clamp(g.ToleranceDeg, 1, 44);
        GestureMoveInput.Value = Math.Max(2, (int)Math.Round(g.MinMovement));
    }

   /// <summary>将 UI 控件当前值写入手势草稿（仅在「保存并关闭」时调用）。</summary>
    private void FlushGestureSettings()
    {
        var g = _gestureCfg;
        g.Enabled = GestureEnabledCheck.IsChecked == true;
        if (GestureTriggerCombo.SelectedItem is GestureTriggerButton btn)
        {
            g.TriggerButton = btn;
        }

   // 相邻两个方向相隔 45°：容差 ≥ 45 时任何方向都落在相邻方向的容差内（先右再右下会被并成一个“右”），
   // 控件已按 1–44 约束，这里兜底钳制到 1–44（与 EffectiveToleranceDeg 的运行时钳制一致）
        g.ToleranceDeg = Math.Clamp((int)Math.Round(GestureToleranceInput.Value), 1, 44);

        // 最小移动只接受正整数像素，下限 2
        g.MinMovement = Math.Max(2, (int)Math.Round(GestureMoveInput.Value));
    }

   /// <summary>打开手势绑定管理窗口（编辑草稿的绑定表；保存并关闭时才提交到运行配置）。</summary>
    private void ManageGestureBindings_Click(object sender, RoutedEventArgs e)
    {
        var w = new GestureBindingsWindow(_gestureCfg.Gestures, _actionById.Values)
        {
            Owner = this
        };
        w.ShowDialog();
    }

   // ================================================================
   //  外观主题：预览画布材质由当前轮盘主题统一驱动
    
   // ================================================================

   /// <summary>按当前主题刷新预览画布用的画刷与投影（预览用，不读写配置对象）。</summary>
    private void ApplyThemeVisuals()
    {
        double sizeScale = RadialCanvasSize / 420.0;
        double wheelAlpha = ClampPanel(_wheelTheme.WheelOpacity);
        double cx = RadialCanvasSize / 2, cy = RadialCanvasSize / 2;
        double drawR = PreviewDrawRadius;   // 与 BuildRadialSectors 的 dOuterOuterR 一致

   // 填充/悬停统一走 RadialWheelPaint（辉光主题为整盘径向渐变，旧主题仍是纯色）
        bool cleanEmpty = _radialCfg?.CleanEmptySlots ?? true;
        _sectorFillNormal = RadialWheelPaint.CreateSectorFill(_wheelTheme, cx, cy, drawR, wheelAlpha);
        _sectorFillEmpty = cleanEmpty
            ? (_wheelTheme.DiscBase
                ? RadialWheelPaint.CreateRecessedDiscFill(_wheelTheme, cx, cy, drawR, wheelAlpha)
                : RadialWheelPaint.CreateSectorFill(_wheelTheme, cx, cy, drawR, wheelAlpha * 0.22))
            : RadialWheelPaint.CreateSectorFill(_wheelTheme, cx, cy, drawR, wheelAlpha * 0.55);
        _extFillEmpty = RadialWheelPaint.CreateSectorFill(_wheelTheme, cx, cy, drawR, wheelAlpha * 0.35);
        _sectorFillHover = RadialWheelPaint.CreateHoverFill(_wheelTheme, cx, cy, drawR, wheelAlpha);
        _sectorDragOverFill = _sectorFillHover;
        _sectorStrokeDefault = RadialWheelPaint.CreateBorder(_wheelTheme);
        _sectorStrokeHover = RadialWheelDecorations.HexBrush(_wheelTheme.Accent);
        _sectorDragOverStroke = _sectorStrokeHover;
        _hubFillBrush = RadialWheelPaint.CreateSectorFill(_wheelTheme, cx, cy, drawR, wheelAlpha);
        _baseDiscFillBrush = _hubFillBrush;   // 底盘保持正常亮度，退底靠空槽自身的凹坑暗色填充实现
        _hubStrokeBrush = RadialWheelDecorations.HexBrush(_wheelTheme.WheelBorder);
        _extStrokeDefault = _sectorStrokeDefault;
        _themedBorderBrush = _sectorStrokeDefault;
        _emptyStrokeBrush = cleanEmpty
            ? RadialWheelDecorations.HexBrush(_wheelTheme.WheelBorder, 0.16)
            : _sectorStrokeDefault;
        _raisedShadowEffect = RadialWheelDecorations.CreateShadow(WpfColor.FromRgb(0, 0, 0), Math.Max(10, _wheelTheme.ShadowBlur * 0.8), 2.5,
            _wheelTheme.IsDark ? 0.42 : 0.18);
        _themedLabelBrush = RadialWheelDecorations.HexBrush(_wheelTheme.WheelText);
        _themedBadgeBrush = RadialWheelDecorations.HexBrush(_wheelTheme.Accent);
        _themedBadgeTextBrush = RadialWheelDecorations.HexBrush(_wheelTheme.WheelHighlightText);
        var labelColor = RadialWheelDecorations.HexColor(_wheelTheme.WheelText);
        var tileFill = new SolidColorBrush(WpfColor.FromArgb(20, labelColor.R, labelColor.G, labelColor.B));
        tileFill.Freeze();
        _iconTileFillBrush = tileFill;
        var tileBorder = new SolidColorBrush(WpfColor.FromArgb(52, labelColor.R, labelColor.G, labelColor.B));
        tileBorder.Freeze();
        _iconTileBorderBrush = tileBorder;
        _themedStrokeW = Math.Max(1.0, _wheelTheme.StrokeWidth * sizeScale);
        _themedHoverStrokeW = Math.Min(4.0, _wheelTheme.StrokeWidth + 0.7);
        var black = WpfColor.FromRgb(0, 0, 0);
        var accentColor = _sectorStrokeHover.Color;
        _sectorShadowEffect = RadialWheelDecorations.CreateShadow(black, _wheelTheme.ShadowBlur, _wheelTheme.ShadowDepth, _wheelTheme.ShadowOpacity);
   // 悬停：辉光主题用辉光代替投影（与弹出轮盘同源）
        _sectorHoverShadowEffect = RadialWheelPaint.CreateGlow(_wheelTheme, 1.0)
            ?? RadialWheelDecorations.CreateShadow(accentColor, _wheelTheme.ShadowBlur, _wheelTheme.ShadowDepth, _wheelTheme.ShadowOpacity);
        _hubGlowEffect = RadialWheelPaint.CreateGlow(_wheelTheme, 0.55);
    }

   /// <summary>预览画布上的实际绘制半径（= BuildRadialSectors 里的 dOuterOuterR），渐变扇区靠它对齐。</summary>
    private static double PreviewDrawRadius
    {
        get
        {
            double hubR = RadialCanvasSize * 0.07;
            double ringW = (RadialCanvasSize * 0.50 - hubR) / 3.0;
            return (hubR + ringW * 2.0) * 0.92;
        }
    }

    private static double ClampPanel(double v) => v < 0.3 ? 0.3 : (v > 1 ? 1 : v);

   /// <summary>轮盘风格切换：更新主题档案并刷新预览。</summary>
    private void UpdateWheelStyleDependentUI()
    {
        var selected = WheelStyleCombo.SelectedItem as RadialWheelThemeProfile;

   // 立即同步到工作副本（与 3D 样式一致）：切换下拉后左侧预览即时按新风格重绘；
   // 只有点「保存并关闭」才会写回运行配置，点「取消」丢弃。
        if (selected is not null && _radialCfg is not null)
        {
            _radialCfg.WheelStyle = selected.Id;
        }

        _wheelTheme = selected ?? RadialWheelTheme.Resolve(_radialCfg?.WheelStyle);
        ApplyThemeVisuals();
        if (IsLoaded)
            BuildRadialSectors();
    }

   /// <summary>
   /// （重）绑定轮盘风格下拉。styles.json 重新加载后候选列表会整体替换，
   /// 必须重建 ItemsSource 并重新 Resolve 当前 Id（配置里那款可能已被用户删掉）。
   /// </summary>
    private void RefreshWheelStyleCombo()
    {
        if (_radialCfg is null) return;

        WheelStyleCombo.ItemsSource = RadialWheelTheme.All;
        var current = RadialWheelTheme.Resolve(_radialCfg.WheelStyle);
        _radialCfg.WheelStyle = current.Id;
        WheelStyleCombo.SelectedItem = current;
        UpdateWheelStyleDependentUI();
    }

   /// <summary>重新加载 Data\styles.json（改完配置文件后不用重启程序）。</summary>
    private void ReloadStyles_Click(object sender, RoutedEventArgs e)
    {
        bool ok = StyleCatalogService.Reload();

        RefreshWheelStyleCombo();
        InitPanelStyleCombo();
        _onAppearanceChanged?.Invoke();   // 中键面板 / 文件夹列表浮层同步换风格

        ToastService.Show(
            ok ? $"已重新加载风格配置（{PanelStyles.All.Count} 款）"
               : "风格配置有误，已回退内置默认；坏文件已备份，详见日志",
            ok ? ToastType.Success : ToastType.Warning);
        Logger.Info($"GroupManage: 重新加载风格配置 → {(ok ? $"成功（{PanelStyles.All.Count} 款）" : "失败，已回退内置")}");
    }

   // ---- 预览扇形外观辅助 ----

   /// <summary>扇区常态外观（预览画布：MouseLeave / DragLeave / Drop 后恢复）。</summary>
    private void ApplySectorBaseStyle(Path p, bool isExt)
    {
        if (_previewCtx3D is not null && !isExt && p.Tag is SectorData sd3)
        {
            bool hasAct = TryResolveAction(GetSectorActionId(sd3)) is not null;
            Radial3DWheelRenderer.ApplySectorState(_previewCtx3D, sd3.Ring, sd3.Index, Sector3DState.Normal, animate: true, hasActionOverride: hasAct);
            return;
        }
        if (_radialCfg?.CleanEmptySlots == true && !isExt)
        {
            bool hasAct = p.Tag is SectorData sd && GetSectorActionId(sd) is not null;
            p.Fill = hasAct ? _sectorFillNormal : _sectorFillEmpty;
            p.Stroke = hasAct ? _sectorStrokeDefault : _emptyStrokeBrush;
            p.StrokeThickness = hasAct ? _themedStrokeW : Math.Max(0.5, _themedStrokeW * 0.65);
   // 与弹出轮盘一致：空槽无阴影；有动作槽带柔和抬升投影，浮出凹槽底
            p.Effect = hasAct ? _raisedShadowEffect : null;
            return;
        }

        p.Fill = isExt ? _extFillEmpty : _sectorFillEmpty;
        p.Stroke = isExt ? _extStrokeDefault : _sectorStrokeDefault;
        p.StrokeThickness = _themedStrokeW;
        p.Effect = _sectorShadowEffect;
    }

   /// <summary>扇区悬停外观。</summary>
    private void ApplySectorHoverStyle(Path p)
    {
        if (_previewCtx3D is not null && p.Tag is SectorData sd3 && sd3.Ring != RadialRing.Extension)
        {
            Radial3DWheelRenderer.ApplySectorState(_previewCtx3D, sd3.Ring, sd3.Index, Sector3DState.Hovered, animate: true);
            return;
        }
        p.Fill = _sectorFillHover;
        p.Stroke = _sectorStrokeHover;
        p.StrokeThickness = _themedHoverStrokeW;
        p.Effect = _sectorHoverShadowEffect;
    }

   /// <summary>扇区拖拽目标外观。</summary>
    private void ApplySectorDragOverStyle(Path p)
    {
        if (_previewCtx3D is not null && p.Tag is SectorData sd3 && sd3.Ring != RadialRing.Extension)
        {
            Radial3DWheelRenderer.ApplySectorState(_previewCtx3D, sd3.Ring, sd3.Index, Sector3DState.DragOver, animate: true);
            return;
        }
        p.Fill = _sectorDragOverFill;
        p.Stroke = _sectorDragOverStroke;
        p.StrokeThickness = _themedHoverStrokeW;
        p.Effect = _sectorHoverShadowEffect;
    }

   /// <summary>外圈格数变更后重建扇形。先同步勾选状态到配置对象（EffectiveOuterCount 依赖它），
   /// 否则预览重建仍用旧值，看起来“勾选后没有变化”。</summary>
    private void RebuildIfReady()
    {
        UpdateRadialLayoutHint();
        if (_radialCfg is null) return;
        _radialCfg.OuterRing16 = RadialOuter16Check.IsChecked == true;
        _radialCfg.ThirdRingEnabled = RadialThirdRingCheck.IsChecked == true;
        if (IsLoaded)
            BuildRadialSectors();
    }

   /// <summary>
   /// 轮盘「外圈显示更多动作」文案：括号内显示当前实际圈格布局（8+8+8 / 8+16+24，未开第三圈为 8+8 / 8+16），
   /// 数字使用强调色加粗 + 等宽字体与说明文字区分，随勾选即时更新。
   /// </summary>
    private void OnUiThemeChanged(string _)
    {
   // 主题切换后重建布局提示文字（其内部使用当前主题画刷）
        if (Dispatcher.CheckAccess()) UpdateRadialLayoutHint();
        else Dispatcher.BeginInvoke(new Action(UpdateRadialLayoutHint));
    }

    private static Brush ThemeBrush(string key, WpfColor fallback)
        => (Brush?)System.Windows.Application.Current?.TryFindResource(key) ?? new SolidColorBrush(fallback);

    private void UpdateRadialLayoutHint()
    {
        if (RadialOuter16Check is null || RadialThirdRingCheck is null) return;

        bool outer16 = RadialOuter16Check.IsChecked == true;
        bool third = RadialThirdRingCheck.IsChecked == true;
        string layout = RadialMenuConfig.DescribeRingLayout(outer16, third);

        var dim = ThemeBrush("TextSecondaryBrush", WpfColor.FromRgb(0x5B, 0x66, 0x78));
        var muted = ThemeBrush("TextMutedBrush", WpfColor.FromRgb(0x8C, 0x96, 0xA8));
        var accent = ThemeBrush("AccentBrush", WpfColor.FromRgb(0x3B, 0x6E, 0xF6));

        var tb = new TextBlock
        {
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Display);
        tb.Inlines.Add(new Run("外圈显示更多动作") { Foreground = dim, FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new Run(" （") { Foreground = muted });
        tb.Inlines.Add(new Run(layout)
        {
            Foreground = accent,
            FontWeight = FontWeights.Bold,
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI")
        });
        tb.Inlines.Add(new Run("）") { Foreground = muted });

        RadialOuter16Check.Content = tb;
        RadialOuter16Check.ToolTip =
            $"外圈显示更多动作：当前动作层布局 {layout}。" +
            "不勾选为 8+8+8（未开第三圈 8+8），勾选为 8+16+24（未开第三圈 8+16）；" +
            "最外扩展圈固定 8 方向、运行时不可见，不受影响。";
    }

   /// <summary>外部调用：滚动到轮盘区域（替代旧 Tab 切换）。</summary>
    public void ScrollToRadial()
    {
   // 垂直布局中轮盘在下方，让 ScrollViewer 或窗口自动显示即可
        var scroller = FindFirstVisualChild<ScrollViewer>(this);
        scroller?.ScrollToEnd();
    }

   // ================================================================
   //  扇形轮盘构建
   // ================================================================

    private void BuildRadialSectors()
    {
        if (_radialCfg is null) return;
        StopPreviewHoloParallax(resetMatrix: false);
        ApplyThemeVisuals();   // ★ 每次重绘前按当前主题刷新画刷/投影

        RadialEditorCanvas.Children.Clear();
        _sectors.Clear();
        _previewCtx3D = null;
        _previewHoloSlotHosts.Clear();

        double cx = RadialCanvasSize / 2, cy = RadialCanvasSize / 2;

   // ---- 1. 绘制底盘：中心 hub + 内圈/外圈(+可选第三圈) + 最外扩展圈（固定8方向淡色）等宽扇形 ----
   // 内三圈：8+8+8（未开第三圈时仅内/外两圈动作层）；8+16+24（开启第三圈+外圈16）
        bool third = _radialCfg.ThirdRingEnabled;
        int ringCount = third ? 4 : 3;
        double hubR = RadialCanvasSize * 0.07;
        double ringW = (RadialCanvasSize * 0.50 - hubR) / ringCount;
        double r1 = hubR + ringW;
        double r2 = r1 + ringW;
        double r3 = r2 + (third ? ringW : 0);   // 第三圈外缘（未开时=外圈外缘）
        double r4 = r3 + ringW;   // 最外扩展圈淡色（固定8方向）

   // ★ 绘制半径整体缩小 8%（留出外圈装饰环空间），与弹出轮盘一致
        const double DrawScale = 0.92;
        double dHubR = hubR * DrawScale;
        double dR1 = r1 * DrawScale;
        double dR2 = r2 * DrawScale;
        double dR3 = r3 * DrawScale;
        double dR4 = r4 * DrawScale;

   // ---- 3D 立体预览分支（方向 A 精密阶梯 / 方向 C 实体键帽 / 方向 B 微倾透视全息）----
        Radial3DStyle style3D = _radialCfg.Effective3DStyle;
        if (style3D != Radial3DStyle.Flat)
        {
            BuildRadial3DPreview(style3D, cx, cy, third, ringCount, dHubR, dR1, dR2, dR3, dR4, ringW);
            return;
        }

   // 辉光主题：实心圆盘打底（正常盘色；开启退底时上方空槽扇形自带凹坑暗色）
        if (_wheelTheme.DiscBase)
        {
            RadialEditorCanvas.Children.Add(new System.Windows.Shapes.Path
            {
                Fill = _baseDiscFillBrush,
                Data = new System.Windows.Media.EllipseGeometry(new System.Windows.Point(cx, cy), dR4, dR4),
                IsHitTestVisible = false,
                Effect = _sectorShadowEffect
            });
        }

   // Hub 圆
        var hub = new System.Windows.Shapes.Path
        {
            Fill = _hubFillBrush,
            Stroke = _hubStrokeBrush,
            StrokeThickness = Math.Max(0.8, _themedStrokeW),
            Data = new System.Windows.Media.EllipseGeometry(new System.Windows.Point(cx, cy), dHubR, dHubR),
            Effect = _hubGlowEffect ?? _sectorShadowEffect
        };
        RadialEditorCanvas.Children.Add(hub);

   // ---- 2. 构建各圈扇形 ----
        BuildSectorRing(RadialRing.Inner, RadialMenuConfig.InnerCount, dHubR, dR1, false);
        BuildSectorRing(RadialRing.Outer, _radialCfg.EffectiveOuterCount, dR1, dR2, false);
        if (third)
            BuildSectorRing(RadialRing.Third, _radialCfg.EffectiveThirdCount, dR2, dR3, false);
   // 最外扩展圈：固定 8 方向淡色（默认通用操作/可覆盖），不受外圈16/第三圈影响
        BuildSectorRing(RadialRing.Extension, RadialMenuConfig.ExtensionCount, dR3, dR4, true);

    // 圆角扇形自带描边即分隔线，叠加主题外圈装饰
        RadialWheelDecorations.Render(RadialEditorCanvas, cx, cy, dR4, _wheelTheme, RadialCanvasSize / 420.0);
    }

   /// <summary>
   /// 在左侧轮盘预览画布同步渲染 3D 立体样式（方向 A / C / B），同时保留完整的点击、拖拽互换、拖入绑定与右键配置子动作交互。
   /// </summary>
    private void BuildRadial3DPreview(
        Radial3DStyle style3D, double cx, double cy, bool third, int ringCount,
        double dHubR, double dR1, double dR2, double dR3, double dR4, double ringW)
    {
        if (_radialCfg is null) return;
        double sc = RadialCanvasSize / 420.0;
        var pal = Radial3DPalette.Create(_wheelTheme, style3D, sc);

   // 方向 B 在 400×400 预览画布里略下移中心 3px，兼顾上下留白与透视顶部空间
        double centerY = style3D == Radial3DStyle.TiltedHolo ? cy + 3.0 : cy;
        var holoCam = HoloCamera.CreateDefault(cx, centerY);
        _previewHoloBaseCam = holoCam;

   // 3D 预览中主动作圈采用紧凑比例（全息透视取 0.77 留足视差微倾余量，机械/实体取 0.80），
   // 让 3D 主轮盘及其底部实体厚壁与外侧 8 方向可编辑扩展圈 360° 零重叠
        double scale3D = style3D == Radial3DStyle.TiltedHolo ? 0.77 : 0.80;
        double k = scale3D / 0.92;
        double dHubR3 = dHubR * k;
        double dR1_3 = dR1 * k;
        double dR2_3 = dR2 * k;
        double dR3_3 = third ? dR3 * k : dR2_3;
        double ringW3 = ringW * k;
        double wheelR3 = dR3_3 + (style3D == Radial3DStyle.TactileHardware ? 10.0 * sc : 6.5 * sc);

        var ctx = new Radial3DRenderContext
        {
            Canvas = RadialEditorCanvas,
            Style = style3D,
            Theme = _wheelTheme,
            Palette = pal,
            CenterX = cx,
            CenterY = centerY,
            WheelRadius = wheelR3,
            DrawOuterR = dR3_3,
            HubR = dHubR3,
            RingW = ringW3,
            ActionRingCount = third ? 3 : 2,
            OuterCount = _radialCfg.EffectiveOuterCount,
            ThirdCount = third ? _radialCfg.EffectiveThirdCount : 0,
            IsPreview = true,
            ShowLabels = false, // 预览模式图标/标签/子动作徽标统一由 Render3DPreviewSlotContent 唯一挂接，支持局部热更新
            HideLabelIfIcon = _radialCfg.HideLabelIfIcon,
            OuterTextLayout = _radialCfg.OuterTextLayout,
            CanvasSize = RadialCanvasSize,
            CleanEmpty3D = _radialCfg.CleanEmpty3D,
            FullName3DPill = _radialCfg.FullName3DPill,
            Sectors = new Dictionary<(RadialRing, int), Sector3DVisual>(),
            HoloCamera = holoCam,
            InnerOuterR = dR1_3,
            OuterOuterR = dR2_3,
            ThirdOuterR = dR3_3,
            ExtOuterR = dR4
        };

        (bool HasAction, string Name, bool HasIcon, int SubActionCount) SlotInfo((RadialRing Ring, int Index) key)
        {
            var act = TryResolveAction(GetSectorActionId(new SectorData { Ring = key.Ring, Index = key.Index }));
            // 预览模式由 Render3DPreviewSlotContent 统一挂接可热更新的图标/文字/子动作角标
            return (act is not null, act?.Name ?? string.Empty, act is not null && ActionHasIconConverter.HasIconStatic(act), 0);
        }

        switch (style3D)
        {
            case Radial3DStyle.TactileHardware:
                Radial3DWheelRenderer.RenderTactileHardware(ctx, null, SlotInfo);
                break;
            case Radial3DStyle.TiltedHolo:
                Radial3DWheelRenderer.RenderTiltedHolo(ctx, null, SlotInfo);
                break;
            default:
                Radial3DWheelRenderer.RenderMachinedDeck(ctx, null, SlotInfo);
                break;
        }

        _previewCtx3D = ctx;

   // 把每个 3D 扇区包装为 SectorData，挂接全部预览编辑事件 + 可局部更新的图标/文字/子动作圆点标记
        foreach (var ((ring, idx), vis) in ctx.Sectors)
        {
            vis.TopFace.Cursor = GetSectorActionId(new SectorData { Ring = ring, Index = idx }) is not null
                ? WpfCursors.SizeAll
                : WpfCursors.Hand;

            var sec = new SectorData
            {
                Ring = ring,
                Index = idx,
                StartAngleDeg = vis.StartDeg,
                EndAngleDeg = vis.EndDeg,
                InnerRadius = vis.InnerRadius,
                OuterRadius = vis.OuterRadius,
                CenterY = centerY,
                HitPath = vis.TopFace
            };

            vis.TopFace.Tag = sec;
            vis.TopFace.MouseEnter += Sector_MouseEnter;
            vis.TopFace.MouseLeave += Sector_MouseLeave;
            vis.TopFace.MouseLeftButtonDown += Sector_MouseLeftButtonDown;
            vis.TopFace.MouseMove += Sector_MouseMove;
            vis.TopFace.MouseRightButtonUp += Sector_RightClick;
            vis.TopFace.AllowDrop = true;
            vis.TopFace.Drop += Sector_Drop;
            vis.TopFace.DragOver += Sector_DragOver;
            vis.TopFace.DragLeave += Sector_DragLeave;

            _sectors.Add(sec);
            Render3DPreviewSlotContent(sec, vis);
        }

   // 外侧 8 方向扩展圈（仅设置预览可见且可拖拽/右键配置，弹出轮盘运行时不可见）
   // 预留充足呼吸间隙以完整避开 3D 底盘下沿厚壁、投影与全息视差微倾，外缘收在 176px 内确保外圈装饰光环不裁切
        double extInR = style3D == Radial3DStyle.TiltedHolo
            ? Math.Max(wheelR3 + 14.5, 141.0)
            : wheelR3 + 12.5;
        double extOutR = Math.Min(RadialCanvasSize / 2.0 - 23.0, Math.Max(extInR + 32.0, 174.0));
        BuildSectorRing(RadialRing.Extension, RadialMenuConfig.ExtensionCount, extInR, extOutR, true, centerY);
        RadialWheelDecorations.Render(RadialEditorCanvas, cx, centerY, extOutR, _wheelTheme, sc);
    }

   // ---- 预览画布：方向 B 鼠标视差微倾实时跟随（零重建 GPU MatrixTransform） ----

    private void RadialEditorCanvas_ParallaxMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_previewCtx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: not null }
            || _radialCfg?.HoloParallaxTilt != true)
        {
            return;
        }

        var pos = e.GetPosition(RadialEditorCanvas);
        UpdatePreviewHoloParallaxTarget(pos);
    }

    private void RadialEditorCanvas_ParallaxMouseLeave(object sender, WpfMouseEventArgs e)
    {
        if (_previewCtx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: not null })
            return;

        _previewParallaxTargetNx = 0;
        _previewParallaxTargetNy = 0;
        StartPreviewHoloParallaxTimer();
    }

    private void UpdatePreviewHoloParallaxTarget(Point pos)
    {
        if (_previewCtx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: not null } ctx) return;
        double r = Math.Max(110.0, ctx.DrawOuterR);
        _previewParallaxTargetNx = Math.Clamp((pos.X - ctx.HoloStageCenterX) / r, -1.0, 1.0);
        _previewParallaxTargetNy = Math.Clamp((pos.Y - ctx.HoloStageCenterY) / r, -1.0, 1.0);
        StartPreviewHoloParallaxTimer();
    }

    private void StartPreviewHoloParallaxTimer()
    {
        if (_previewHoloParallaxTimer is null)
        {
            _previewHoloParallaxTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _previewHoloParallaxTimer.Tick += (_, _) => StepPreviewHoloParallax();
        }
        if (!_previewHoloParallaxTimer.IsEnabled)
            _previewHoloParallaxTimer.Start();
    }

    private void StepPreviewHoloParallax()
    {
        if (_previewCtx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: { } stageTf } ctx)
        {
            StopPreviewHoloParallax(resetMatrix: false);
            return;
        }

        const double lerp = 0.24;
        _previewParallaxCurNx += (_previewParallaxTargetNx - _previewParallaxCurNx) * lerp;
        _previewParallaxCurNy += (_previewParallaxTargetNy - _previewParallaxCurNy) * lerp;

        bool done = Math.Abs(_previewParallaxTargetNx - _previewParallaxCurNx) < 0.003
                 && Math.Abs(_previewParallaxTargetNy - _previewParallaxCurNy) < 0.003;
        if (done)
        {
            _previewParallaxCurNx = _previewParallaxTargetNx;
            _previewParallaxCurNy = _previewParallaxTargetNy;
        }

        stageTf.Matrix = Radial3DWheelRenderer.ComputeHoloParallaxMatrix(
            ctx.HoloStageCenterX, ctx.HoloStageCenterY,
            _previewHoloBaseCam.PitchDeg, _previewHoloBaseCam.YawDeg,
            _previewParallaxCurNx, _previewParallaxCurNy, ctx.Palette.SizeScale);

        if (done)
            _previewHoloParallaxTimer?.Stop();
    }

    private void StopPreviewHoloParallax(bool resetMatrix)
    {
        _previewHoloParallaxTimer?.Stop();
        _previewParallaxTargetNx = _previewParallaxTargetNy = 0;
        _previewParallaxCurNx = _previewParallaxCurNy = 0;
        if (resetMatrix && _previewCtx3D?.HoloStageTransform is { } tf)
            tf.Matrix = Matrix.Identity;
    }

   /// <summary>在 3D 预览扇区上放置可热更新的图标、标签文字与子动作数量角标（支持 OuterTextLayout 切换）。</summary>
    private void Render3DPreviewSlotContent(SectorData sector, Sector3DVisual vis)
    {
        if (_radialCfg is null || _previewCtx3D is null) return;

        Canvas targetLayer = _previewCtx3D.HoloOverlayLayer ?? RadialEditorCanvas;
        void RemoveOldElement(UIElement? el)
        {
            if (el is null) return;
            if (System.Windows.Media.VisualTreeHelper.GetParent(el) is Panel parentPanel)
                parentPanel.Children.Remove(el);
            else
            {
                targetLayer.Children.Remove(el);
                RadialEditorCanvas.Children.Remove(el);
            }
        }
        RemoveOldElement(sector.IconElement);
        RemoveOldElement(sector.LabelElement);
        RemoveOldElement(sector.SubBadgeElement);
        sector.IconElement = null;
        sector.LabelElement = null;
        sector.SubBadgeElement = null;

   // 清理旧的全息正向抬升容器（按容器 Canvas 移除；HoloOverlayShifts 里是 TranslateTransform，不能当 Visual 取父级）
        var slotKey = (sector.Ring, sector.Index);
        if (_previewHoloSlotHosts.TryGetValue(slotKey, out var oldSlotHost))
        {
            if (System.Windows.Media.VisualTreeHelper.GetParent(oldSlotHost) is Panel oldSlotHostPanel)
                oldSlotHostPanel.Children.Remove(oldSlotHost);
            else
            {
                targetLayer.Children.Remove(oldSlotHost);
                RadialEditorCanvas.Children.Remove(oldSlotHost);
            }
            _previewHoloSlotHosts.Remove(slotKey);
        }
        _previewCtx3D.HoloOverlayShifts.Remove(slotKey);

        var action = TryResolveAction(GetSectorActionId(sector));
        int subCount = _radialCfg.GetSubActionIds(sector.Ring, sector.Index).Count;
        vis.HasAction = action is not null;
        if (action is null)
        {
   // 清空动作后立即把 3D 扇区底色/描边/悬停状态复位为常态空槽，防止高亮或图标残留
            if (sector.HitPath is not null)
                ApplySectorBaseStyle(sector.HitPath, false);
            return;
        }

   // 为全息透视扇区挂接独立 2D 叠层容器，悬停法线拔高时图标/文字/子动作角标同步上抬
        Canvas slotContainer = targetLayer;
        if (_previewCtx3D.Style == Radial3DStyle.TiltedHolo)
        {
            slotContainer = new Canvas { IsHitTestVisible = false };
            var ovShift = new TranslateTransform(0, 0);
            slotContainer.RenderTransform = ovShift;
            _previewCtx3D.HoloOverlayShifts[(sector.Ring, sector.Index)] = ovShift;
            _previewHoloSlotHosts[(sector.Ring, sector.Index)] = slotContainer;
            targetLayer.Children.Add(slotContainer);
        }

        var pal = _previewCtx3D.Palette;
        double sc = pal.SizeScale;
        double midDeg = (sector.StartAngleDeg + sector.EndAngleDeg) * 0.5;
        double midRad = midDeg * Math.PI / 180.0;
        double ux = Math.Cos(midRad), uy = Math.Sin(midRad);
        double midR = (sector.InnerRadius + sector.OuterRadius) * 0.5;
        double ringW = Math.Max(12, sector.OuterRadius - sector.InnerRadius);
        double spanDeg = Math.Max(1.0, sector.EndAngleDeg - sector.StartAngleDeg);
        int slotCount = Math.Max(1, (int)Math.Round(360.0 / spanDeg));
        double spanRad = 2.0 * Math.PI / slotCount;
        bool isThird = sector.Ring == RadialRing.Third;
        // 与弹出 3D 渲染同步放大图标（约 +15%），预览与实盘比例一致
        double iconSize = Math.Clamp((isThird ? 14.2 : (sector.Ring == RadialRing.Inner ? 21.0 : 18.5)) * sc, 11.0, 28.0);
   // 预览与弹出一致：勾选「有图标时隐藏文字」且有图标时不显示扇区文字（密圈精简仍仅在呼出时生效）
        var iconSource = ActionIconConverter.ConvertStatic(action);
        bool showLabel = !(_radialCfg.HideLabelIfIcon && iconSource is not null);
        bool outerLayout = _radialCfg.OuterTextLayout;

        double ix, iy;
        if (_previewCtx3D.Style == Radial3DStyle.TiltedHolo)
        {
            double offV = outerLayout
                ? (isThird ? -5.5 * sc : -8.0 * sc)
                : (isThird ? -4.2 * sc : -5.5 * sc);
            var p = _previewCtx3D.HoloCamera.Project(ux * (midR + offV), uy * (midR + offV), vis.BaseElevationZ + 1.0);
            ix = p.X; iy = p.Y;
        }
        else
        {
            double elevY = _previewCtx3D.Style == Radial3DStyle.MachinedDeck
                ? -vis.BaseElevationZ
                : -Math.Clamp(3.4 * sc, 2.2, 4.5) * 0.55;
            if (outerLayout)
            {
                double stackH = showLabel ? (iconSize + 14) : iconSize;
                ix = _previewCtx3D.CenterX + ux * (midR + (-stackH / 2 + iconSize / 2));
                iy = _previewCtx3D.CenterY + elevY + uy * (midR + (-stackH / 2 + iconSize / 2));
            }
            else
            {
                double upShift = showLabel ? (isThird ? 4.0 * sc : 5.2 * sc) : 0.0;
                ix = _previewCtx3D.CenterX + ux * (midR - upShift);
                iy = _previewCtx3D.CenterY + elevY + uy * (midR - upShift);
            }
        }

        UIElement iconEl;
        if (iconSource is not null)
        {
            iconEl = new Image { Source = iconSource, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }
        else
        {
            iconEl = new Border
            {
                Background = pal.BadgeBg,
                CornerRadius = new CornerRadius(iconSize / 2),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = FirstCharConverter.GetFirstChar(action.Name),
                    Foreground = pal.BadgeText,
                    FontSize = Math.Max(9, iconSize * 0.5),
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                }
            };
        }
        if (iconEl is FrameworkElement fe) { fe.Width = iconSize; fe.Height = iconSize; }
        // 图标柔和暗色承托座（与弹出 3D 图标底座一致）
        double seatSize = iconSize * 1.18;
        var iconSeat = new System.Windows.Shapes.Ellipse
        {
            Width = seatSize,
            Height = seatSize,
            Fill = pal.IconSeat,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(iconSeat, ix - seatSize / 2);
        Canvas.SetTop(iconSeat, iy - seatSize / 2);
        Panel.SetZIndex(iconSeat, 29);
        slotContainer.Children.Add(iconSeat);
        Canvas.SetLeft(iconEl, ix - iconSize / 2);
        Canvas.SetTop(iconEl, iy - iconSize / 2);
        Panel.SetZIndex(iconEl, 30);
        slotContainer.Children.Add(iconEl);
        sector.IconElement = iconEl as FrameworkElement;

        if (showLabel)
        {
            double lx, ly, boxW, rot;
            double fontSz = Math.Clamp(ringW * (isThird ? 0.175 : 0.20), 8.2, 9.8);
            if (outerLayout)
            {
                double labelR;
                if (_previewCtx3D.Style == Radial3DStyle.TiltedHolo)
                {
                    double labelOff = isThird ? 9.0 * sc : 12.0 * sc;
                    labelR = midR + labelOff;
                    var lp = _previewCtx3D.HoloCamera.Project(ux * labelR, uy * labelR, vis.BaseElevationZ + 1.0);
                    lx = lp.X; ly = lp.Y;
                }
                else
                {
                    double elevY = _previewCtx3D.Style == Radial3DStyle.MachinedDeck
                        ? -vis.BaseElevationZ
                        : -Math.Clamp(3.4 * sc, 2.2, 4.5) * 0.55;
                    double stackH = iconSize + 14;
                    double labelShift = -stackH / 2 + iconSize + 9;
                    labelR = midR + labelShift;
                    lx = _previewCtx3D.CenterX + ux * labelR;
                    ly = _previewCtx3D.CenterY + elevY + uy * labelR;
                }
                double chordAtLabel = 2.0 * labelR * Math.Sin(spanRad * 0.5);
                double maxBox = (sector.Ring == RadialRing.Inner ? 50.0 : (sector.Ring == RadialRing.Outer ? 40.0 : 36.0)) * sc;
                boxW = Math.Clamp(chordAtLabel * 0.84, 22.0 * sc, maxBox);
                rot = Radial3DWheelRenderer.NormalizeTangentRotation(midDeg + 90.0);
            }
            else
            {
   // 取消勾选「文字显示在外层较宽处」：水平文字直接放在图标下方
                double chordAtMid = 2.0 * midR * Math.Sin(spanRad * 0.5);
                double maxBox = (sector.Ring == RadialRing.Inner ? 62.0 : (sector.Ring == RadialRing.Outer ? 50.0 : 42.0)) * sc;
                boxW = Math.Clamp(chordAtMid * 0.76, 26.0 * sc, maxBox);
                lx = ix;
                ly = iy + iconSize * 0.5 + (isThird ? 6.5 : 7.8) * sc;
                rot = 0.0;
            }
            var tb = Radial3DWheelRenderer.CreateTangentLabel(action.Name, fontSz, boxW, pal.TextNormal, false, lx, ly, rot);
            Panel.SetZIndex(tb, 30);
            slotContainer.Children.Add(tb);
            sector.LabelElement = tb;
        }

   // 含子动作提示：图标右上角数字小圆标（与经典平面样式一致，显示 +N）
        if (subCount > 0)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(0xF5, 0x9E, 0x0B)),
                BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x66, 0x00, 0x00, 0x00)),
                BorderThickness = new Thickness(0.6),
                CornerRadius = new CornerRadius(8),
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(3, 0, 3, 0),
                IsHitTestVisible = false,
                ToolTip = $"含 {subCount} 个子动作"
            };
            badge.Child = new TextBlock
            {
                Text = "+" + subCount,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(badge, ix + iconSize / 2 - 6);
            Canvas.SetTop(badge, iy - iconSize / 2 - 8);
            Panel.SetZIndex(badge, 35);
            slotContainer.Children.Add(badge);
            sector.SubBadgeElement = badge;
        }
    }

   /// <summary>
   /// 构建一圈扇形区域。每个扇形由两条径向线 + 内外弧围成，
   /// 使用 Path 几何绘制边框；内部放置图标和标签。
   /// 空白扇形不显示任何内容（干净留白）。
   /// </summary>
    private void BuildSectorRing(RadialRing ring, int count, double innerR, double outerR, bool faint, double? centerYOverride = null)
    {
        if (_radialCfg is null) return;
        double cx = RadialCanvasSize / 2, cy = centerYOverride ?? (RadialCanvasSize / 2);
        double angleStep = 360.0 / count;

   // ★ 扇区间隙与圆角按预览尺寸缩放（与弹出轮盘一致）
        double sizeScale = RadialCanvasSize / 420.0;
        double gap = _wheelTheme.SectorGap * sizeScale;
        double cornerR = _wheelTheme.CornerRadius * sizeScale;

        for (int i = 0; i < count; i++)
        {
   // ★ 偏移半格：12点钟方向为扇区中心（非边界线）
            double startDeg = -90 - angleStep / 2.0 + i * angleStep;
            double endDeg = startDeg + angleStep;
            double startRad = startDeg * Math.PI / 180.0;
            double endRad = endDeg * Math.PI / 180.0;

            var sector = new SectorData
            {
                Ring = ring,
                Index = i,
                StartAngleDeg = startDeg,
                EndAngleDeg = endDeg,
                InnerRadius = innerR,
                OuterRadius = outerR,
                CenterY = cy
            };

   // --- 命中区 Path（用于点击检测和拖放接收；同时承载扇形外观） ---
    // ★ 圆角环形扇区几何，描边即分隔线
            var hitPath = new Path
            {
                Data = RadialSectorGeometry.Create(cx, cy, startDeg, endDeg, innerR, outerR, "Original", gap, cornerR)
            };
            ApplySectorBaseStyle(hitPath, faint);
   // 已绑定动作 → 四向光标提示"可拖走"；空位 → 手型提示"可放进来"
            hitPath.Cursor = GetSectorActionId(sector) is not null ? WpfCursors.SizeAll : WpfCursors.Hand;
            hitPath.Tag = sector;
            hitPath.MouseEnter += Sector_MouseEnter;
            hitPath.MouseLeave += Sector_MouseLeave;
   // ★ 左键按住拖动 = 扇区间搬运
            hitPath.MouseLeftButtonDown += Sector_MouseLeftButtonDown;
            hitPath.MouseMove += Sector_MouseMove;
   // ★ 左键不再弹框选动作（仅拖拽）；右键弹出上下文菜单
            hitPath.MouseRightButtonUp += Sector_RightClick;
            hitPath.AllowDrop = true;
            hitPath.Drop += Sector_Drop;
            hitPath.DragOver += Sector_DragOver;
            hitPath.DragLeave += Sector_DragLeave;
            RadialEditorCanvas.Children.Add(hitPath);
            sector.HitPath = hitPath;

   // --- 内容：图标 + 标签（仅在有动作时显示） ---
            RenderSectorContent(sector, faint);

            _sectors.Add(sector);
        }
    }

   /// <summary>计算扇形中心点（用于放置图标和文字）。</summary>
    private static Point GetSectorCenter(double cx, double cy, double rIn, double rOut, double aStart, double aEnd)
    {
        double midAngle = (aStart + aEnd) / 2.0;
        double midR = (rIn + rOut) / 2.0;
        return new Point(cx + Math.Cos(midAngle) * midR, cy + Math.Sin(midAngle) * midR);
    }

   /// <summary>
   /// 把动作登记进 Id → 动作索引。扇区渲染（图标/名称）、手势绑定下拉、扇区悬停提示都靠它解析；
   /// 本窗口内新建/导入的动作必须登记，否则拖到轮盘后只记得 Id、渲染时查不到对象 → 扇区空白。
   /// </summary>
    private void RegisterAction(ActionBase action)
    {
        if (!string.IsNullOrEmpty(action.Id)) _actionById[action.Id] = action;
    }

   /// <summary>
   /// 按 Id 解析动作：先查索引；查不到再扫当前动作页（并顺手补登记）。
   /// 兜底任何漏调 <see cref="RegisterAction"/> 的入口，避免再次出现「扇区空白、保存后才生效」。
   /// </summary>
    private ActionBase? TryResolveAction(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (_actionById.TryGetValue(id, out var cached)) return cached;

        var found = _page.Actions.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));
        if (found is not null) RegisterAction(found);
        return found;
    }

    private void RenderSectorContent(SectorData sector, bool faint)
    {
        if (_radialCfg is null) return;

   // 3D 预览模式下热更新动作图标/文字/子动作标记，确保拖拽绑定与清空即时生效
        if (_previewCtx3D is not null && sector.Ring != RadialRing.Extension
            && _previewCtx3D.Sectors.TryGetValue((sector.Ring, sector.Index), out var vis3D))
        {
            Render3DPreviewSlotContent(sector, vis3D);
            return;
        }

   // 查找该位置绑定的动作
        var mapForContent = _radialCfg.GetRingMap(sector.Ring);
        var id = mapForContent.TryGetValue(sector.Index, out var v) ? v : null;
        var action = TryResolveAction(id);

        double cx = RadialCanvasSize / 2, cy = sector.CenterY;
        double aStart = sector.StartAngleDeg * Math.PI / 180.0;
        double aEnd = sector.EndAngleDeg * Math.PI / 180.0;
        var center = GetSectorCenter(cx, cy, sector.InnerRadius, sector.OuterRadius, aStart, aEnd);

   // 移除旧内容
        if (sector.IconElement is not null) RadialEditorCanvas.Children.Remove(sector.IconElement);
        if (sector.LabelElement is not null) RadialEditorCanvas.Children.Remove(sector.LabelElement);
        if (sector.SubBadgeElement is not null) RadialEditorCanvas.Children.Remove(sector.SubBadgeElement);
        sector.IconElement = null;
        sector.LabelElement = null;
        sector.SubBadgeElement = null;

   // 几何参数：扇形径向宽度/张角/中角，用于按扇区自适应字号、切线方向对齐
        double ringW = Math.Max(12, sector.OuterRadius - sector.InnerRadius);
        double midAngleDeg = (sector.StartAngleDeg + sector.EndAngleDeg) / 2.0;
        double spanDeg = Math.Max(1.0, sector.EndAngleDeg - sector.StartAngleDeg);
        int slotCount = Math.Max(1, (int)Math.Round(360.0 / spanDeg));
        double midAngleRad = midAngleDeg * Math.PI / 180.0;
        double ux = Math.Cos(midAngleRad), uy = Math.Sin(midAngleRad);
        double midR = Math.Sqrt((center.X - cx) * (center.X - cx) + (center.Y - cy) * (center.Y - cy));
   // 扇区弧长（弦长）决定文字可用切线宽度
        double arcChord = slotCount > 1 ? 2.0 * midR * Math.Sin(Math.PI / slotCount) : ringW * 2;
        bool isExtension = sector.Ring == RadialRing.Extension;

   // 不再自适应缩小字号——使用固定的清晰字号（略收小一点），超出可用宽度直接省略号截断。
   // 扩展圈仍可用接近整段弧长（4 字默认操作名完整显示），其它圈按中径弦长留边。
        double availW = isExtension
            ? Math.Clamp(arcChord * 0.96, 44, 160)
            : Math.Clamp(arcChord * 0.90, 20, 96);
        double baseFont = isExtension
            ? Math.Clamp(ringW * 0.29, 10, 13)
            : Math.Clamp(ringW * 0.20, 8.5, 10);
        double labelRotate = midAngleDeg + 90;   // 切线方向：文字沿扇区弧线居中排列

   // 以扇区中心为锚点居中放置旋转文字。
   // 使用「固定宽度盒子 + TextAlignment=Center」，不把 Width 卡成与 DesiredSize 相等：
   // 旧写法在布局取整时会被判定放不下而误触发 CharacterEllipsis（扩展圈「切换窗口」变「切换...」）。
        void PlaceLabel(TextBlock tb, Point anchor, double boxW, double rotateDeg)
        {
            double norm = rotateDeg % 360;
            if (norm > 180) norm -= 360;
            if (norm > 90) norm -= 180;
            rotateDeg = norm;

            tb.Width = boxW;
            tb.TextWrapping = TextWrapping.NoWrap;
            tb.TextAlignment = TextAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.IsHitTestVisible = false;   // 让鼠标事件穿透到下层扇形 Path
   // 旋转文字用 Ideal 平滑轮廓 + 灰度抗锯齿，避免 Display 竖排 hinting 在旋转后发虚
            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(tb, TextRenderingMode.Grayscale);
            tb.Measure(new WpfSize(boxW, double.PositiveInfinity));
            double h = tb.DesiredSize.Height;
            Canvas.SetLeft(tb, anchor.X - boxW / 2);
            Canvas.SetTop(tb, anchor.Y - h / 2);
            tb.RenderTransformOrigin = new Point(0.5, 0.5);
            tb.RenderTransform = new RotateTransform(rotateDeg);
            RadialEditorCanvas.Children.Add(tb);
        }

        if (action is null)
        {
   // 扩展圈空位：显示默认通用操作名（主题文字色 + 加粗 + 固定清晰字号，超出截断）
            if (isExtension && sector.Index < _extensionDefaults.Length)
            {
                string text = _extensionDefaults[sector.Index];
                var defLabel = new TextBlock
                {
                    Text = text,
                    FontSize = baseFont,
                    Foreground = _themedLabelBrush,
                    FontWeight = FontWeights.Bold,
                    FontFamily = new FontFamily(_wheelTheme.FontFamily),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                PlaceLabel(defLabel, center, availW, labelRotate);
                sector.LabelElement = defLabel;
            }
            return;   // 内/外圈空扇形 —— 不显示任何东西
        }

   // 标签文字使用固定字号（不再按文字长度缩小），超出可用宽度由省略号截断
        var label = new TextBlock
        {
            Text = action.Name,
            FontSize = baseFont,
            Foreground = _themedLabelBrush,
            FontWeight = isExtension ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = new FontFamily(_wheelTheme.FontFamily),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        double fittedFont = baseFont;

   // 图标与文字布局：勾选「文字显示在外层较宽处」沿切线径向叠放；取消勾选则水平文字置于图标下方
        double iconSize = Math.Clamp(ringW * 0.50, 14, 24);
        var iconSource = ActionIconConverter.ConvertStatic(action);
        bool hasIcon = iconSource is not null;
        bool useTile = hasIcon && _radialCfg.UniformIconTile;
        double iconSpan = useTile ? iconSize + 2.0 * Math.Max(3.0, iconSize * 0.16) : iconSize;
        double iconGap = useTile ? 4.0 : 2.0;
        double textLine = fittedFont * 1.45;
        bool outerLayout = _radialCfg.OuterTextLayout;
   // 与弹出轮盘一致：勾选「有图标时隐藏文字」且有图标时不画扇区文字（图标居中）；
   // 另外开启盘缘外全名铭牌后 16/24 格外层布局同样省略密圈小字
        bool showSlotLabel = !(hasIcon && _radialCfg.HideLabelIfIcon);
        if (showSlotLabel && !isExtension && outerLayout && _radialCfg.ShowFullNameHint && slotCount >= 16)
            showSlotLabel = false;
        Point iconCenter, labelCenter;
        double effectiveLabelRotate;
        if (outerLayout)
        {
            double stackH = showSlotLabel ? iconSpan + iconGap + textLine : iconSpan;
            iconCenter = new Point(
                center.X + ux * (-stackH / 2 + iconSpan / 2),
                center.Y + uy * (-stackH / 2 + iconSpan / 2));
            labelCenter = new Point(
                center.X + ux * (-stackH / 2 + iconSpan + iconGap + textLine / 2),
                center.Y + uy * (-stackH / 2 + iconSpan + iconGap + textLine / 2));
            effectiveLabelRotate = labelRotate;
        }
        else
        {
            double upShift = showSlotLabel ? textLine * 0.42 : 0;
            iconCenter = new Point(center.X, center.Y - upShift);
            labelCenter = new Point(center.X, iconCenter.Y + iconSpan / 2 + 3 + textLine / 2);
            effectiveLabelRotate = 0;
        }

        if (hasIcon)
        {
   // 图标 + 可选统一底座包进同一个 Grid：热更新与拖拽半透明反馈只操作 sector.IconElement 即可整体生效
            var host = new Grid { Width = iconSpan, Height = iconSpan, IsHitTestVisible = false };
            if (useTile)
            {
                host.Children.Add(new Border
                {
                    Width = iconSpan,
                    Height = iconSpan,
                    CornerRadius = new CornerRadius(iconSpan * 0.28),
                    Background = _iconTileFillBrush,
                    BorderBrush = _iconTileBorderBrush,
                    BorderThickness = new Thickness(0.8),
                    IsHitTestVisible = false
                });
            }
            host.Children.Add(new Image
            {
                Source = iconSource,
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            });
            Canvas.SetLeft(host, iconCenter.X - iconSpan / 2);
            Canvas.SetTop(host, iconCenter.Y - iconSpan / 2);
            RadialEditorCanvas.Children.Add(host);
            sector.IconElement = host;
        }
        else
        {
   // 无图标时显示首字圆形徽章（主题强调色底 + 配对字色，修复浅色 Accent 白字看不清）
            var badge = new Border
            {
                Background = _themedBadgeBrush,
                CornerRadius = new CornerRadius(iconSize / 2),
                Width = iconSize,
                Height = iconSize,
                IsHitTestVisible = false
            };
            badge.Child = new TextBlock
            {
                Text = FirstCharConverter.GetFirstChar(action.Name),
                Foreground = _themedBadgeTextBrush,
                FontSize = Math.Clamp(iconSize * 0.56, 10, 14),
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Canvas.SetLeft(badge, iconCenter.X - iconSize / 2);
            Canvas.SetTop(badge, iconCenter.Y - iconSize / 2);
            RadialEditorCanvas.Children.Add(badge);
            sector.IconElement = badge;
        }

   // 标签文字：固定宽度盒子（可用宽度）居中于扇区布局的标签锚点，超出即省略号截断
        if (showSlotLabel)
        {
            PlaceLabel(label, labelCenter, availW, effectiveLabelRotate);
            sector.LabelElement = label;
        }

   // 含子动作提示：图标右上角小圆标（数字=子动作数量）
        int subCount = _radialCfg.GetSubActionIds(sector.Ring, sector.Index).Count;
        if (subCount > 0)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(0xF5, 0x9E, 0x0B)),
                CornerRadius = new CornerRadius(8),
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(3, 0, 3, 0),
                IsHitTestVisible = false
            };
            badge.Child = new TextBlock
            {
                Text = "+" + subCount,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Canvas.SetLeft(badge, iconCenter.X + iconSize / 2 - 6);
            Canvas.SetTop(badge, iconCenter.Y - iconSize / 2 - 8);
            RadialEditorCanvas.Children.Add(badge);
            sector.SubBadgeElement = badge;
        }
    }

   // ---- 扇形交互事件 ----

    private void Sector_MouseEnter(object sender, WpfMouseEventArgs e)
    {
        if (sender is Path p)
        {
            ApplySectorHoverStyle(p);
        }
    }

    private void Sector_MouseLeave(object sender, WpfMouseEventArgs e)
    {
        if (sender is Path p)
        {
            bool isExt = p.Tag is SectorData sd && sd.Ring == RadialRing.Extension;
            ApplySectorBaseStyle(p, isExt);
        }
    }

   /// <summary>扇形右键菜单：扩展圈有动作时可"恢复通用操作"/"清空"，内/外圈有动作时仅"清空"。</summary>
    private void Sector_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (_radialCfg is null || sender is not Path { Tag: SectorData sec }) return;

        var map = _radialCfg.GetRingMap(sec.Ring);

        bool hasAction = map.ContainsKey(sec.Index);
        bool isExt = sec.Ring == RadialRing.Extension;

        var cm = new ContextMenu();

        if (isExt && hasAction)
        {
   // ★ 扩展圈有绑定动作 → 可恢复为通用操作
            string defaultName = (sec.Index < _extensionDefaults.Length) ? _extensionDefaults[sec.Index] : "默认";
            cm.Items.Add(MakeItem($"恢复通用操作（{defaultName}）", () =>
            {
                map.Remove(sec.Index);
                RenderSectorContent(sec, true);
                if (sec.HitPath is not null) ApplySectorBaseStyle(sec.HitPath, true);
                RefreshSectorCursor(sec);
            }));
            cm.Items.Add(new Separator());
        }

        if (hasAction)
        {
   // 子动作配置（最多 7 项，悬停父动作项时以其为中心展开）
            int subCount = _radialCfg.GetSubActionIds(sec.Ring, sec.Index).Count;
            cm.Items.Add(MakeItem($"配置子动作（{subCount}/{RadialMenuConfig.MaxSubActions}）…", () =>
            {
                var dlg = new RadialSubActionEditorWindow(_radialCfg, sec.Ring, sec.Index, _actionById.Values)
                {
                    Owner = this
                };
                dlg.ShowDialog();
                RenderSectorContent(sec, isExt);
            }));
            cm.Items.Add(new Separator());

   // ★ 有动作 → 清空此位置
            cm.Items.Add(MakeItem("清空此位置", () =>
            {
                map.Remove(sec.Index);
                _radialCfg.ClearSubActions(sec.Ring, sec.Index);
                RenderSectorContent(sec, isExt);
                if (sec.HitPath is not null) ApplySectorBaseStyle(sec.HitPath, isExt);
                RefreshSectorCursor(sec);
            }));
        }
        else if (!isExt)
        {
   // ★ 内/外圈无动作 → 灰色提示（仅拖拽可放置）
            var hint = MakeItem("（拖拽动作到此处绑定）", () => { });
            hint.IsEnabled = false;
            cm.Items.Add(hint);
        }

        if (cm.Items.Count > 0)
        {
            cm.PlacementTarget = (UIElement)sender;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            cm.IsOpen = true;
        }
    }

   // ================================================================
   //  扇区之间拖拽重排：目标有动作则互换、空位则移入
   // ================================================================

   /// <summary>取扇区当前绑定的动作 Id（空或无效 Id 均视为空位）。</summary>
    private string? GetSectorActionId(SectorData sector)
    {
        var map = GetRingMap(sector.Ring);
        return map is not null && map.TryGetValue(sector.Index, out var id) && !string.IsNullOrWhiteSpace(id)
            ? id
            : null;
    }

   /// <summary>圈层 → 配置字典（未加载轮盘配置时返回 null）。</summary>
    private Dictionary<int, string?>? GetRingMap(RadialRing ring) => _radialCfg?.GetRingMap(ring);

   /// <summary>左键按下：只有已绑定动作的扇区才能被拖走，空位仅作落点。</summary>
    private void Sector_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Path { Tag: SectorData sec } || GetSectorActionId(sec) is null)
        {
            _sectorDragSource = null;
            return;
        }

        _sectorDragSource = sec;
        _sectorDragStartPos = e.GetPosition(RadialEditorCanvas);
    }

   /// <summary>按住左键移动超过系统拖拽阈值 → 进入拖放循环（移动语义）。</summary>
    private void Sector_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_sectorDragSource?.HitPath is null || e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(RadialEditorCanvas);
        if (Math.Abs(pos.X - _sectorDragStartPos.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _sectorDragStartPos.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var source = _sectorDragSource;
        _sectorDragSource = null;   // 先清空，避免 DoDragDrop 阻塞期间重入

        var data = new WpfDataObject(SectorMoveFormat, new SectorMovePayload(source.Ring, source.Index));
        SetSectorDragSourceVisual(source);
        try
        {
            DragDrop.DoDragDrop(source.HitPath!, data, WpfDragDropEffects.Move);
        }
        finally
        {
   // 无论成功还是取消（Esc / 落在空白处），外观都要复原
            ClearSectorDragVisuals();
        }
    }

   /// <summary>源扇区在拖拽期间半透明，表示"正在搬走"。</summary>
    private static void SetSectorDragSourceVisual(SectorData source)
    {
        if (source.HitPath is not null) source.HitPath.Opacity = 0.45;
        if (source.IconElement is not null) source.IconElement.Opacity = 0.45;
        if (source.LabelElement is not null) source.LabelElement.Opacity = 0.45;
        if (source.SubBadgeElement is not null) source.SubBadgeElement.Opacity = 0.45;
    }

   /// <summary>恢复全部扇区外观（拖拽结束的统一收尾，拖放高亮一并清掉）。</summary>
    private void ClearSectorDragVisuals()
    {
        if (_lastDragOverPath is not null)
        {
            bool isExt = _lastDragOverPath.Tag is SectorData sd && sd.Ring == RadialRing.Extension;
            ApplySectorBaseStyle(_lastDragOverPath, isExt);
            _lastDragOverPath = null;
        }

        foreach (var s in _sectors)
        {
            if (s.HitPath is not null) s.HitPath.Opacity = 1.0;
            if (s.IconElement is not null) s.IconElement.Opacity = 1.0;
            if (s.LabelElement is not null) s.LabelElement.Opacity = 1.0;
            if (s.SubBadgeElement is not null) s.SubBadgeElement.Opacity = 1.0;
        }
    }

   /// <summary>
   /// 轮盘扇区间搬运：规则在 Core 的 <see cref="RadialSlotMover"/>（目标有动作则互换、空则移动，
   /// 跨圈同样适用，槽位上的子动作配置随动作一起走）；这里只负责重绘受影响的两个扇区——
   /// 扩展圈被清空后要恢复默认操作名。
   /// </summary>
    private void MoveSectorAction(SectorMovePayload source, SectorData target)
    {
        if (_radialCfg is null) return;

        var result = RadialSlotMover.Move(_radialCfg, source.Ring, source.Index, target.Ring, target.Index);
        if (!result.Changed) return;

        var srcSector = FindSector(source.Ring, source.Index);
        if (srcSector is not null)
        {
            RenderSectorContent(srcSector, srcSector.Ring == RadialRing.Extension);
            RefreshSectorCursor(srcSector);
        }
        RenderSectorContent(target, target.Ring == RadialRing.Extension);
        RefreshSectorCursor(target);

        if (result.Kind == RadialSlotMoveKind.Swapped)
        {
            Logger.Info($"GroupManage: 轮盘互换 {source.Ring}[{source.Index}]「{ActionDisplayName(result.ActionId)}」" +
                        $" ↔ {target.Ring}[{target.Index}]「{ActionDisplayName(result.SwappedActionId)}」");
        }
        else
        {
            Logger.Info($"GroupManage: 轮盘移动 {source.Ring}[{source.Index}]「{ActionDisplayName(result.ActionId)}」" +
                        $" → {target.Ring}[{target.Index}]（空位）");
        }
    }

    private SectorData? FindSector(RadialRing ring, int index)
        => _sectors.FirstOrDefault(s => s.Ring == ring && s.Index == index);

    private string ActionDisplayName(string? id)
        => TryResolveAction(id)?.Name ?? "?";

   /// <summary>内容变化后同步光标提示（有动作=可拖走，空位=手型）。</summary>
    private void RefreshSectorCursor(SectorData? sector)
    {
        if (sector?.HitPath is null) return;
        sector.HitPath.Cursor = GetSectorActionId(sector) is not null ? WpfCursors.SizeAll : WpfCursors.Hand;
    }

   // ---- 拖放到扇形 ----

   // 最后一次拖拽高亮的扇形（用于 MouseLeave/DragLeave 时恢复）
    private Path? _lastDragOverPath;

    private void Sector_DragLeave(object sender, WpfDragEventArgs e)
    {
   // 拖拽离开扇形时恢复外观
        if (sender is Path p && _lastDragOverPath == p)
        {
            bool isExt = p.Tag is SectorData sd && sd.Ring == RadialRing.Extension;
            ApplySectorBaseStyle(p, isExt);
            _lastDragOverPath = null;
        }
    }

    private void Sector_DragOver(object sender, WpfDragEventArgs e)
    {
   // 两种来源：① 扇区之间搬运（Move）② 从动作网格拖入（Copy）
        bool isMove = e.Data.GetDataPresent(SectorMoveFormat);
        bool isAction = e.Data.GetDataPresent(typeof(ActionBase));

        if (!isMove && !isAction)
        {
            e.Effects = WpfDragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (sender is Path p && p.Tag is SectorData target)
        {
   // 拖回自己原位 → 不算有效落点（避免自己和自己互换）
            if (isMove && e.Data.GetData(SectorMoveFormat) is SectorMovePayload payload
                && payload.Ring == target.Ring && payload.Index == target.Index)
            {
                if (_lastDragOverPath is not null)
                {
                    bool prevExt = _lastDragOverPath.Tag is SectorData psd && psd.Ring == RadialRing.Extension;
                    ApplySectorBaseStyle(_lastDragOverPath, prevExt);
                    _lastDragOverPath = null;
                }
                e.Effects = WpfDragDropEffects.None;
                e.Handled = true;
                return;
            }

            e.Effects = isMove ? WpfDragDropEffects.Move : WpfDragDropEffects.Copy;
   // 高亮拖拽目标扇形
   // 先恢复上一个（区分扩展圈颜色）
            if (_lastDragOverPath is not null && _lastDragOverPath != p)
            {
                bool prevExt = _lastDragOverPath.Tag is SectorData psd && psd.Ring == RadialRing.Extension;
                ApplySectorBaseStyle(_lastDragOverPath, prevExt);
            }
            ApplySectorDragOverStyle(p);
            _lastDragOverPath = p;
        }
        e.Handled = true;
    }

    private void Sector_Drop(object sender, WpfDragEventArgs e)
    {
        if (_radialCfg is null || sender is not Path { Tag: SectorData sec }) return;

   // ① 轮盘内部重排：有动作则互换、空位则移入（跨圈也支持）
        if (e.Data.GetData(SectorMoveFormat) is SectorMovePayload payload)
        {
            MoveSectorAction(payload, sec);
            ClearSectorDragVisuals();
            e.Handled = true;
            return;
        }

   // ② 从动作网格拖入 → 覆盖绑定
        if (e.Data.GetData(typeof(ActionBase)) is not ActionBase action) return;

        var map = _radialCfg.GetRingMap(sec.Ring);
        map[sec.Index] = action.Id;
        _radialCfg.ClearSubActions(sec.Ring, sec.Index);   // 换绑新动作后旧子动作配置失效
        RegisterAction(action);   // 拖拽载荷自带实例，顺手补登记（兜底新建动作未登记的路径）

        RenderSectorContent(sec, sec.Ring == RadialRing.Extension);
        RefreshSectorCursor(sec);
        Logger.Info($"GroupManage: 拖拽「{action.Name}」→ 轮盘 {sec.Ring}[{sec.Index}]");

   // 清除拖拽高亮
        if (_lastDragOverPath is not null)
        {
            bool isExt = _lastDragOverPath.Tag is SectorData ds && ds.Ring == RadialRing.Extension;
            ApplySectorBaseStyle(_lastDragOverPath, isExt);
            _lastDragOverPath = null;
        }
    }

    private void RadialCanvas_DragOver(object sender, WpfDragEventArgs e)
    {
   // 让子 Path 处理实际 drop；仅接受动作拖入与扇区搬运两种载荷
        e.Effects = e.Data.GetDataPresent(typeof(ActionBase)) || e.Data.GetDataPresent(SectorMoveFormat)
            ? WpfDragDropEffects.Copy
            : WpfDragDropEffects.None;
    }

   // ================================================================
   //  动作网格拖拽增强（支持拖到轮盘）
   // ================================================================

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        _draggedActionForRadial = null;
        _sectorDragSource = null;   // 任何新按下都重置扇区搬运候选（真实候选由扇区自身按下事件设置）
    }

   // ================================================================
   //  顶栏 / 底栏操作
   // ================================================================

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

   /// <summary>
   /// 「保存并关闭」：把界面上的轮盘 / 手势设置写回配置。落盘统一放在 Closing 里做一次——
   /// 此前这里先保存一次、随后的 Close() 又触发 Closing 再保存一次，重复落盘并两次重装热键。
   /// </summary>
    private void SaveAndClose_Click(object sender, RoutedEventArgs e)
    {
        _cancelRequested = false;
        Close();
    }

   /// <summary>「取消」：丢弃轮盘/扇区/子动作/手势草稿（运行配置不受影响，不写配置落盘）。动作页区域的编辑是即时生效的，不回滚。</summary>
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cancelRequested = true;
        Close();
    }

   /// <summary>有动作在原分组放不下、被视图模型分流到别的分组：明确告诉用户它去了哪里，避免以为动作丢了。</summary>
    private void OnOverflowRelocated(IReadOnlyList<GroupManageViewModel.OverflowMove> moves)
    {
        foreach (var move in moves)
        {
            ToastService.Show(
                $"「{move.Action.Name}」在「{GroupDisplayName(move.FromGroup)}」里放不下，已移到「{GroupDisplayName(move.ToGroup)}」",
                ToastType.Info, 4000);
            Logger.Info($"GroupManage: 「{move.Action.Name}」放不进「{move.FromGroup ?? "默认"}」，已分流到「{move.ToGroup ?? "默认"}」");
        }
    }

    private string GroupDisplayName(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName)) return "默认";
        return _vm.GroupPages.FirstOrDefault(p =>
                   string.Equals(p.GroupNameInternal, internalName, StringComparison.OrdinalIgnoreCase))?.DisplayName
               ?? internalName;
    }

   /// <summary>
   /// 切换动作页的显影状态：取消勾选 = 隐藏，该页不再出现在中键呼出的动作面板中
   /// （分组标签、滚轮切换、上下文自动切换都会跳过），但保留在本窗口可正常编辑。
   /// </summary>
    private void GroupShown_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.DataContext is not GroupPageModel page) return;
        if (page.GroupNameInternal is null) return; // 默认分组恒显示，不接受隐藏

        bool shown = cb.IsChecked == true;
        _vm.SetGroupShown(page.GroupNameInternal, shown);
        Logger.Info($"GroupManage: 动作页「{page.DisplayName}」显影 → {(shown ? "显示" : "隐藏")}");
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new InputBoxWindow("请输入新动作页名称：");
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ResultText))
        {
            if (_vm.AddGroup(dlg.ResultText!))
                Logger.Info($"GroupManage: 新建动作页「{dlg.ResultText}」");
            else
                AppMessageBox.Show("该名称已存在或无效", "提示");
        }
    }

    private void RecycleBin_Click(object sender, RoutedEventArgs e)
    {
        var w = new RecycleBinWindow(_recycleBin, async item =>
        {
            var action = item.Action;
            RecycleRestore.PlaceBack(_page, action, item.OriginalGroup, item.OriginalPosition, _vm.Capacity);
            RegisterAction(action);
            _vm.Rebuild();
   // 立即落盘：还原后动作已离开回收站，页面不保存的话此时崩溃就两边都没有了
   // 这里只保存动作页，不提交窗口内尚未确认的轮盘/手势草稿。
            return await _onSaved(_page, false);
        });
        TransientTopmost.Apply(w, this);
        w.ShowDialog();
    }

   /// <summary>
   /// 打开「示例动作库」窗口：展示分类+搜索的预置动作卡片，
   /// 双击/“添加”即把模板克隆到当前选中动作页（默认或命名分组）。
   /// </summary>
    private void OpenTemplateGallery_Click(object sender, RoutedEventArgs e)
    {
        var groups = _vm.GroupPages
            .Select(g => (g.DisplayName, g.GroupNameInternal))
            .ToList();
        var galleryVm = new ActionTemplateGalleryViewModel(groups);
        var w = new ActionTemplateGalleryWindow(galleryVm)
        {
            Owner = this
        };
        galleryVm.TemplateAddRequested += OnTemplateAddRequested;
        w.ShowDialog();
        galleryVm.TemplateAddRequested -= OnTemplateAddRequested;
    }

   /// <summary>示例动作库“添加”回调：克隆模板、分配目标分组、加入动作页并刷新。</summary>
    private void OnTemplateAddRequested(object? sender, (BuiltinTemplate Template, string? TargetGroup) e)
    {
        var action = e.Template.Build();   // 每次都是全新实例（新 Id）
        string? targetGroup = e.TargetGroup;   // null = 默认分组

   // 目标分组已满 → 先智能查找是否已有带空位的页，有则复用；
   // 仅当所有分组都满，才新建一个动作页（避免反复新建导致页爆炸）。
        if (_vm.IsGroupFull(targetGroup))
        {
            var free = _vm.FindGroupWithFreeSlot();
            if (free is not null)
            {
                targetGroup = free.GroupNameInternal;   // 复用已有空位页
                ToastService.Show($"「{action.Name}」目标分组已满，已放入有空位的「{free.DisplayName}」", ToastType.Info);
                Logger.Info($"GroupManage: 示例动作库目标分组满，复用有空位页「{free.DisplayName}」");
            }
            else
            {
                string? newName = null;
                for (int attempt = 0; attempt < 20 && newName is null; attempt++)
                {
                    var candidate = AutoGroupName();
                    if (_vm.AddGroup(candidate))
                        newName = candidate;
                }
                if (newName is not null)
                {
                    targetGroup = newName;
                    ToastService.Show($"「{action.Name}」所有分组已满，已自动新建「{newName}」并添加", ToastType.Info);
                    Logger.Info($"GroupManage: 示例动作库所有分组满，自动新建动作页「{newName}」");
                }
            }
        }

        action.Group = targetGroup;   // null = 默认分组
        action.Position = null;   // 由 Rebuild 分配到首个空位
        _page.Actions.Add(action);
        RegisterAction(action);
        _vm.Rebuild();
        ToastService.Show($"已添加「{action.Name}」到动作页", ToastType.Success);
        Logger.Info($"GroupManage: 示例动作库添加「{action.Name}」（分组={targetGroup ?? "默认"}）");
    }

   /// <summary>生成不与现有分组重名的自动分组名（示例动作 1 / 2 / …）。</summary>
    private string AutoGroupName()
    {
        int n = 1;
        while (_vm.GroupPages.Any(g => g.DisplayName == $"示例动作 {n}"))
            n++;
        return $"示例动作 {n}";
    }

   // ================================================================
   //  分组菜单（⋯ 按钮）
   // ================================================================
    private void GroupMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is GroupPageModel page)
        {
            var cm = new ContextMenu();
            cm.Items.Add(MakeItem("重命名…", () => RenameGroupPage(page)));
            cm.Items.Add(new Separator());
            cm.Items.Add(MakeItem("删除此页", () => DeleteGroupPage(page)));
            cm.PlacementTarget = btn;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            cm.IsOpen = true;
        }
    }

    private void RenameGroupPage(GroupPageModel page)
    {
        if (page.GroupNameInternal is null) { AppMessageBox.Show("不能重命名默认分组"); return; }
        int idx = _vm.GroupPages.IndexOf(page);
        if (idx < 0) return;

        var dlg = new InputBoxWindow($"重命名动作页「{page.DisplayName}」：", page.DisplayName);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ResultText))
        {
            if (_vm.RenameGroup(idx, dlg.ResultText!))
                Logger.Info($"GroupManage: 重命名 {page.DisplayName} → {dlg.ResultText}");
            else
                AppMessageBox.Show("该名称已存在或无效", "提示");
        }
    }

    private void DeleteGroupPage(GroupPageModel page)
    {
        if (page.GroupNameInternal is null) { AppMessageBox.Show("不能删除默认分组"); return; }
        int idx = _vm.GroupPages.IndexOf(page);
        if (idx < 0) return;

        var result = AppMessageBox.Show(
            $"确定删除动作页「{page.DisplayName}」？\n其下所有动作将移入回收站，可在托盘菜单『动作回收站』中恢复。",
            "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
   // 先整批入站、再从页面移除：逐条入站时每条都重写一次回收站文件，中途出错就会留下
   // 「已从页面删除、却没进回收站」的空档，那些动作就真丢了。
            var doomed = _page.Actions
                .Where(a => string.Equals(a.Group, page.GroupNameInternal, StringComparison.OrdinalIgnoreCase))
                .ToList();
            try
            {
                _recycleBin.AddRange(doomed.Select(a => (a, a.Group, a.Position)));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "删除动作页失败：动作移入回收站时出错");
                AppMessageBox.Show("动作移入回收站失败，动作页未被删除。\n" + ex.Message,
                    "删除动作页", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var removed = _vm.DeleteGroup(idx);

   // 一整页的动作一起清引用（轮盘/手势只清草稿；其余配置即时清理）
            var cleanup = removed.Count > 0
                ? PurgeDeletedActionReferences(removed)
                : new ActionReferenceCleaner.Result();
            foreach (var a in removed) _actionById.Remove(a.Id);
            RefreshRadialSectors();

            ToastService.Show($"已删除动作页「{page.DisplayName}」（{removed.Count} 个动作移至回收站）", ToastType.Info);
            Logger.Info($"GroupManage: 删除动作页「{page.DisplayName}」，{removed.Count} 个动作入回收站"
                        + (cleanup.Changed ? $"；已清理引用：{cleanup.Summary}" : string.Empty));
        }
    }

   // ================================================================
   //  网格格子交互
   // ================================================================

    private void MgmtSlot_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressClick) { _suppressClick = false; return; }
        if (sender is not Button btn || btn.Tag is not SlotModel slot) return;

        var group = FindParentGroupPage(btn);
        if (group is null) return;

        if (!slot.HasAction)
        {
            var cm = new ContextMenu();
            cm.Tag = (group, slot);
            cm.Items.Add(MakeItem("新建简单动作", () =>
            {
                if (cm.Tag is (GroupPageModel g, SlotModel s)) NewSimpleInGroup(g, s);
            }));
            cm.Items.Add(MakeItem("新建组合动作", () =>
            {
                if (cm.Tag is (GroupPageModel g, SlotModel s)) NewComboInGroup(g, s);
            }));
            cm.Items.Add(MakeItem("新建文本动作", () =>
            {
                if (cm.Tag is (GroupPageModel g, SlotModel s)) NewTextInGroup(g, s);
            }));
            cm.PlacementTarget = btn;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
            cm.IsOpen = true;
        }
        else
        {
            EditAction(slot.Action!, group);
        }
    }

    private void EditAction(ActionBase action, GroupPageModel sourceGroup)
    {
   // 嵌套编辑器是模态（ShowDialog），返回即编辑结束。
   // ★ 返回后必须刷新动作网格 —— 名称/图标改了要立刻可见；
   //   若是「新建后取消」，App 会把这个动作从页面移除，网格里那一格也得跟着消失。
        ActionEditRequested?.Invoke(this, (action, sourceGroup));
        AfterNestedEditorClosed(action, isNew: false);
    }

   /// <summary>
   /// 嵌套编辑器关闭后的统一收尾。
   /// 新建动作走的是 <see cref="ActionCreated"/>（不是 <c>ActionEditRequested</c>），
   /// 之前只有后者会重绘轮盘、两者都不重建网格 —— 于是出现「新建后名称/图标不更新」
   /// 以及「新建后取消仍残留一格」。
   /// </summary>
    private void AfterNestedEditorClosed(ActionBase action, bool isNew)
    {
        bool removed = action is null || !_page.Actions.Contains(action);
        if (removed && action is not null)
        {
   // 编辑器里点了取消 / 保存失败 / 被单实例守卫拦截：App 已把动作移出页面，
   // 这里同步清掉索引与配置里的引用（轮盘槽位、手势、悬浮按钮、事件触发），
   // 否则轮盘上会留一个指向已删除动作的空扇区。
            _actionById.Remove(action.Id);

            if (isNew)
            {
                var purge = PurgeDeletedActionReferences(new[] { action });
                if (purge.Changed)
                {
                    Logger.Info($"GroupManage: 取消新建「{action.Name}」→ {purge.Summary}");
                }
            }
        }

        _vm.Rebuild();
        RefreshRadialSectors();
    }

   /// <summary>重绘全部扇区内容（动作改名/换图标后保持轮盘预览同步）。</summary>
    private void RefreshRadialSectors()
    {
        foreach (var s in _sectors) RenderSectorContent(s, s.Ring == RadialRing.Extension);
    }

    private void MgmtSlot_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not SlotModel slot) return;
        e.Handled = true;

        var group = FindParentGroupPage(btn);
        if (group is null) return;

        var cm = new ContextMenu();

        if (slot.HasAction)
        {
            cm.Items.Add(MakeItem("编辑动作", () => EditAction(slot.Action!, group)));
            cm.Items.Add(BuildMoveSubMenu(slot.Action!, group));
            cm.Items.Add(new Separator());
            cm.Items.Add(MakeItem("设置快捷键…", () => RequestSetHotkey(slot.Action!)));
            cm.Items.Add(MakeItem("设置位置键…", () => RequestSetPositionKey(slot.Action!)));
            cm.Items.Add(new Separator());
            cm.Items.Add(MakeItem("删除动作", () => DeleteActionFromGroup(slot.Action!)));
        }
        else
        {
            cm.Items.Add(MakeItem("新建简单动作", () => NewSimpleInGroup(group, slot)));
            cm.Items.Add(MakeItem("新建组合动作", () => NewComboInGroup(group, slot)));
            cm.Items.Add(MakeItem("新建文本动作", () => NewTextInGroup(group, slot)));
        }

        cm.PlacementTarget = btn;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        cm.IsOpen = true;
    }

    private MenuItem BuildMoveSubMenu(ActionBase action, GroupPageModel sourceGroup)
    {
        var menu = new MenuItem { Header = "移动到…" };
        foreach (var target in _vm.GroupPages)
        {
            if (target == sourceGroup) continue;
            string name = target.DisplayName;

   // 目标分组已满就不给选：此前照样移过去，动作在满分组里排不进任何格子，
   // 面板和管理窗里都看不到（现在视图模型另有兜底分流，这里直接从入口上拦住更清楚）
            if (_vm.IsGroupFull(target.GroupNameInternal))
            {
                menu.Items.Add(new MenuItem { Header = $"{name}（已满）", IsEnabled = false });
                continue;
            }

            menu.Items.Add(MakeItem(name, () =>
            {
                action.Group = target.GroupNameInternal;
                _vm.Rebuild();
                Logger.Info($"GroupManage: 「{action.Name}」→ {name}");
            }));
        }
        return menu;
    }

   /// <summary>
   /// 右键「设置快捷键…」：与中键动作面板一致，交给 App 弹出捕获框并注册全局快捷键
   /// （冲突/占用探测、持久化与托盘提示都在 App.SetActionHotkey 中统一处理）。
   /// 延迟到 ContextMenu 关闭后再弹模态框；返回后重建网格刷新右上角标识。
   /// </summary>
    private void RequestSetHotkey(ActionBase action)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible) return;
            SetHotkeyRequested?.Invoke(this, action);
            _vm.Rebuild();
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// 面板右键修改同一动作的快捷键/位置键后，刷新仍打开的分组管理窗口右上角标识。
    /// </summary>
    public void RefreshActionBadges()
    {
   // 先让动作索引与共享的 _page.Actions 保持一致（外部面板可能新增/删除了动作）
        var validIds = new HashSet<string>(
            _page.Actions.Where(a => a is not null && !string.IsNullOrEmpty(a.Id)).Select(a => a.Id),
            StringComparer.Ordinal);
        foreach (string staleKey in _actionById.Keys.Where(k => !validIds.Contains(k)).ToList())
        {
            _actionById.Remove(staleKey);
        }
        foreach (var a in _page.Actions) RegisterAction(a);

   // 外部（如仍开着的钉住面板）删除了动作时，草稿里可能还留着指向这些动作的槽位/手势引用；
   // 在刷新前先按当前动作页实际存在的动作 Id 清理草稿，避免「保存并关闭」时把悬空引用写回运行配置。
        PruneOrphanDraftReferences();
        _vm.Rebuild();
        RefreshRadialSectors();
    }

   /// <summary>
   /// 删除动作时的引用清理：悬浮按钮/事件触发/自动运行/文本指令/最近使用仍属于即时生效区，直接清理运行配置 _config；
   /// 轮盘槽位/子动作与鼠标手势属于本窗口草稿，只清理草稿 _radialCfg / _gestureCfg——
   /// 保存并关闭时由草稿统一提交，取消时草稿丢弃且运行配置完全未被触碰。
   /// </summary>
    private ActionReferenceCleaner.Result PurgeDeletedActionReferences(IEnumerable<ActionBase> removed)
    {
        var list = removed.Where(a => a is not null).ToList();
   // 动作页删除是即时生效的；运行配置里的轮盘/手势引用也必须同步清理，否则取消后运行配置仍指向已删动作
        var cleanup = ActionReferenceCleaner.Purge(_config, list);
        var draftResult = new ActionReferenceCleaner.Result();
        var ids = list.Select(a => a.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
        ActionReferenceCleaner.PurgeRadial(_radialCfg, ids, draftResult);
        ActionReferenceCleaner.PurgeGestures(_gestureCfg, ids, draftResult);
        cleanup.RadialSlots.AddRange(draftResult.RadialSlots);
        cleanup.Gestures.AddRange(draftResult.Gestures);
        return cleanup;
    }

    /// <summary>打开窗口时把运行配置与草稿中指向“已不存在的动作 Id”的悬空引用一并清掉。</summary>
    private void PruneOrphanReferencesOnOpen()
    {
        var validIds = new HashSet<string>(
            _page.Actions.Where(a => a is not null && !string.IsNullOrEmpty(a.Id)).Select(a => a.Id),
            StringComparer.Ordinal);
        var staleIds = new HashSet<string>(StringComparer.Ordinal);
        void Collect(RadialMenuConfig? radial, MouseGestureConfig? gestures)
        {
            if (radial is not null)
            {
                foreach (var map in new[] { radial.Inner, radial.Outer, radial.Third, radial.Extension })
                {
                    if (map is null) continue;
                    foreach (var v in map.Values)
                        if (!string.IsNullOrEmpty(v) && !validIds.Contains(v)) staleIds.Add(v);
                }
                foreach (var kv in radial.SubActions)
                {
                    if (kv.Value is null) continue;
                    foreach (var id in kv.Value)
                        if (!string.IsNullOrEmpty(id) && !validIds.Contains(id)) staleIds.Add(id);
                }
            }
            if (gestures?.Gestures is not null)
            {
                foreach (var v in gestures.Gestures.Values)
                    if (!string.IsNullOrEmpty(v) && !validIds.Contains(v)) staleIds.Add(v);
            }
        }

        Collect(_config.Radial, _config.MouseGestures);
        Collect(_radialCfg, _gestureCfg);
        if (staleIds.Count == 0) return;

        var cleaned = new ActionReferenceCleaner.Result();
        ActionReferenceCleaner.PurgeRadial(_config.Radial, staleIds, cleaned);
        ActionReferenceCleaner.PurgeGestures(_config.MouseGestures, staleIds, cleaned);
        ActionReferenceCleaner.PurgeRadial(_radialCfg, staleIds, cleaned);
        ActionReferenceCleaner.PurgeGestures(_gestureCfg, staleIds, cleaned);
        Logger.Info("GroupManage: 打开时清理了悬空动作引用（" + cleaned.Summary + "）");
    }

   /// <summary>清理草稿中指向当前动作页已不存在动作 Id 的轮盘槽位/子动作/手势绑定。</summary>
    private void PruneOrphanDraftReferences()
    {
        var validIds = new HashSet<string>(
            _page.Actions.Where(a => a is not null && !string.IsNullOrEmpty(a.Id)).Select(a => a.Id),
            StringComparer.Ordinal);
        var staleIds = new HashSet<string>(StringComparer.Ordinal);

        if (_radialCfg is not null)
        {
            foreach (var map in new[] { _radialCfg.Inner, _radialCfg.Outer, _radialCfg.Third, _radialCfg.Extension })
            {
                if (map is null) continue;
                foreach (var v in map.Values)
                    if (!string.IsNullOrEmpty(v) && !validIds.Contains(v)) staleIds.Add(v);
            }
            foreach (var kv in _radialCfg.SubActions)
            {
                if (kv.Value is null) continue;
                foreach (var id in kv.Value)
                    if (!string.IsNullOrEmpty(id) && !validIds.Contains(id)) staleIds.Add(id);
            }
        }

        if (_gestureCfg?.Gestures is not null)
        {
            foreach (var v in _gestureCfg.Gestures.Values)
                if (!string.IsNullOrEmpty(v) && !validIds.Contains(v)) staleIds.Add(v);
        }

        if (staleIds.Count > 0)
        {
            var cleaned = new ActionReferenceCleaner.Result();
            ActionReferenceCleaner.PurgeRadial(_radialCfg, staleIds, cleaned);
            ActionReferenceCleaner.PurgeGestures(_gestureCfg, staleIds, cleaned);
            Logger.Info("GroupManage: 已同步清理草稿中指向已删除动作的引用（" + cleaned.Summary + "）");
        }
    }

   /// <summary>右键「设置位置键…」：与中键动作面板一致，捕获无修饰键单键作为扩展模式位置键。</summary>
    private void RequestSetPositionKey(ActionBase action)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible) return;
            SetPositionKeyRequested?.Invoke(this, action);
            _vm.Rebuild();
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void DeleteActionFromGroup(ActionBase action)
    {
        var result = AppMessageBox.Show(
            $"确定删除「{action.Name}」？\n\n将移入回收站，可在托盘菜单『动作回收站』中恢复。", "删除",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
   // 先把动作可靠写入回收站，再做内存移除和引用清理；写盘失败时什么都不改。
            try
            {
                _recycleBin.Add(action, action.Group, action.Position);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "删除动作失败：动作移入回收站时出错");
                AppMessageBox.Show("动作移入回收站失败，动作未被删除。\n" + ex.Message,
                    "删除", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

   // 先清掉引用：轮盘槽位/子动作/手势清草稿，悬浮按钮/事件触发/最近使用等即时生效项清运行配置
            var cleanup = PurgeDeletedActionReferences(new[] { action });
            _actionById.Remove(action.Id);

            _page.Actions.Remove(action);
            _vm.Rebuild();
            RefreshRadialSectors();
            Logger.Info($"GroupManage: 删除「{action.Name}」→ 回收站（Position={action.Position}）"
                        + (cleanup.Changed ? $"；已清理引用：{cleanup.Summary}" : string.Empty));
        }
    }

    private void NewSimpleInGroup(GroupPageModel group, SlotModel targetSlot)
    {
        var action = new SimpleAction { Name = "新动作" };
        action.Group = group.GroupNameInternal;
        int tgtIdx = targetSlot.Row * group.Columns + targetSlot.Col;
        InsertActionAtSlot(group, action, tgtIdx);
        ActionCreated?.Invoke(this, (action, group));
        AfterNestedEditorClosed(action, isNew: true);
    }

    private void NewComboInGroup(GroupPageModel group, SlotModel targetSlot)
    {
        var action = new ComboAction { Name = "新组合动作" };
        action.Group = group.GroupNameInternal;
        int tgtIdx = targetSlot.Row * group.Columns + targetSlot.Col;
        InsertActionAtSlot(group, action, tgtIdx);
        ActionCreated?.Invoke(this, (action, group));
        AfterNestedEditorClosed(action, isNew: true);
    }

    private void NewTextInGroup(GroupPageModel group, SlotModel targetSlot)
    {
        var action = new TextAction { Name = "新文本动作" };
        action.Group = group.GroupNameInternal;
        int tgtIdx = targetSlot.Row * group.Columns + targetSlot.Col;
        InsertActionAtSlot(group, action, tgtIdx);
        ActionCreated?.Invoke(this, (action, group));
        AfterNestedEditorClosed(action, isNew: true);
    }

    private void InsertActionAtSlot(GroupPageModel group, ActionBase action, int targetSlotIndex)
    {
        action.Position = targetSlotIndex;
        _page.Actions.Add(action);
   // ★ 新建的动作必须立刻登记：否则拖到轮盘后 RenderSectorContent 查不到对象 → 扇区空白
   //   （旧版要等「保存并关闭」回到 App 重建索引才显示，看起来像"没保存所以不生效"）
        RegisterAction(action);
        _vm.Rebuild();
    }

   // ================================================================
   //  拖拽排序（跨组支持 + 支持拖到轮盘）
   // ================================================================

    private void MgmtSlot_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not SlotModel slot) return;
        if (!slot.HasAction) return;

        SetDropTarget(null);
        _dragSourceBtn = btn;
        _dragSourceSlot = slot;
        _dragSourceGroup = FindParentGroupPage(btn);
        _dragStartPos = e.GetPosition(this);
        _isDragging = false;
        _suppressClick = false;
        _draggedActionForRadial = slot.Action;   // 记住要拖拽的动作
    }

    private void MgmtSlot_PreviewMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_dragSourceSlot is null || _dragSourceGroup is null || _dragSourceBtn is null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetMgmtDragState();
            return;
        }

        if (!_isDragging)
        {
            var pos = e.GetPosition(this);
            double dx = pos.X - _dragStartPos.X;
            double dy = pos.Y - _dragStartPos.Y;
            if (Math.Sqrt(dx * dx + dy * dy) > 4)
            {
                _isDragging = true;
                try { Mouse.Capture(_dragSourceBtn); } catch { /* ignore */ }
            }
        }

        if (_isDragging)
        {
            var pos = e.GetPosition(this);
            var (targetSlot, targetGroup) = FindSlotAt(pos);
            Button? targetBtn = targetSlot is not null ? FindButtonForSlot(targetSlot) : null;
            SetDropTarget(targetBtn == _dragSourceBtn ? null : targetBtn);
        }
    }

    private void MgmtSlot_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            ResetMgmtDragState();
            return;
        }

        var dropPos = e.GetPosition(this);
        var (targetSlot, targetGroup) = FindSlotAt(dropPos);
        var sourceSlot = _dragSourceSlot;
        var sourceGroup = _dragSourceGroup;
        var sourceBtn = _dragSourceBtn;
        var draggedAction = _draggedActionForRadial;

        // 先清状态再释放捕获：Mouse.Capture(null) 会触发 LostMouseCapture，
        // 如果此刻仍标记 _isDragging，Lost 处理器会把 source 字段清掉，导致下面无法移动/拖出。
        _isDragging = false;
        _suppressClick = true;
        _dragSourceSlot = null;
        _dragSourceGroup = null;
        _dragSourceBtn = null;
        _draggedActionForRadial = null;
        SetDropTarget(null);
        Mouse.Capture(null);

        if (targetSlot is not null && targetGroup is not null &&
            targetSlot != sourceSlot && sourceSlot is not null && sourceGroup is not null)
        {
   // 落在网格内 → 原有交换/移动逻辑
            MoveActionToSlot(sourceSlot, sourceGroup, targetSlot, targetGroup);
        }
        else if (draggedAction is not null && sourceBtn is not null)
        {
   // 落在网格外（可能在轮盘区域）→ 启动 DoDragDrop 让轮盘扇形接收
            var dragData = new WpfDataObject(typeof(ActionBase), draggedAction);
            DragDrop.DoDragDrop(sourceBtn, dragData, WpfDragDropEffects.Copy);
        }
    }

    private void MoveActionToSlot(SlotModel source, GroupPageModel srcGroup,
                                   SlotModel target, GroupPageModel tgtGroup)
    {
        if (source.Action is null) return;
        var action = source.Action;

        int tgtPos = target.Row * tgtGroup.Columns + target.Col;

        if (srcGroup == tgtGroup)
        {
            if (target.HasAction && target.Action is not null)
            {
                int srcPos = source.Row * srcGroup.Columns + source.Col;
                var targetAction = target.Action;
                action.Position = tgtPos;
                targetAction.Position = srcPos;
                Logger.Info($"GroupManage: 交换「{action.Name}」(→格{tgtPos}) ↔ 「{targetAction.Name}」(→格{srcPos})");
            }
            else
            {
                action.Position = tgtPos;
                Logger.Info($"GroupManage: 移动「{action.Name}」→ 格{tgtPos}（空位）");
            }
        }
        else
        {
   // 跨组：落到已有动作的格子上同样互换（目标动作回到来源格）。此前只是把目标动作挤出原位：
   // 目标分组若已满，被挤出的动作排不进任何格子，面板和管理窗里都看不到。
            int srcPos = source.Row * srcGroup.Columns + source.Col;
            action.Group = tgtGroup.GroupNameInternal;
            action.Position = tgtPos;
            if (target.HasAction && target.Action is { } displaced)
            {
                displaced.Group = srcGroup.GroupNameInternal;
                displaced.Position = srcPos;
                Logger.Info($"GroupManage: 跨组交换「{action.Name}」→ {tgtGroup.DisplayName} 格{tgtPos} ↔ 「{displaced.Name}」→ {srcGroup.DisplayName} 格{srcPos}");
            }
            else
            {
                Logger.Info($"GroupManage: 拖拽「{action.Name}」从 {srcGroup.DisplayName} → {tgtGroup.DisplayName} 格{tgtPos}");
            }
        }

        _vm.Rebuild();
    }

   // ================================================================
   //  拖拽文件 / 程序到动作页 → 自动创建动作（页容量不足时自动建新页）
   //  参照 QuickPanel 的 OnFileDroppedOnSlot（创建 LaunchApp 类型简单动作）
   // ================================================================
    private void PageGrid_DragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = WpfDragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = WpfDragDropEffects.None;
        }
    }

    private void PageGrid_Drop(object sender, WpfDragEventArgs e)
    {
   // 仅响应从资源管理器/桌面拖来的文件，不干扰内部动作排序拖拽（ActionBase 格式）
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        var files = (string[]?)e.Data.GetData(System.Windows.DataFormats.FileDrop);
        if (files is null || files.Length == 0) return;

   // 落点动作页（内层 ItemsControl 的 DataContext 即 GroupPageModel）
        var targetPage = (sender as FrameworkElement)?.DataContext as GroupPageModel;
        if (targetPage is null) return;

        int capacity = targetPage.Rows * targetPage.Columns;

   // ★ 根据鼠标落点计算目标槽位索引（而非盲目找第一个空位）
        int dropSlotIndex = GetDropSlotIndex(sender, e, targetPage);
   // 落点在网格外或无法确定时回退到第一个空位
        if (dropSlotIndex < 0) dropSlotIndex = FirstEmptySlotIndex(targetPage);

        int cursor = dropSlotIndex;
        int createdPages = 0;

   // .rpaction 分享包单独收集，交由 App 经 ImportActionPackageFile 正确导入（而非当作普通文件建无效 LaunchApp）
        var packageFiles = new List<string>();

        foreach (var filePath in files)
        {
            if (!System.IO.File.Exists(filePath)) continue;

   // .rpaction 分享包：不在此创建动作，统一交给 App.ImportActionPackageFile 导入
            if (string.Equals(System.IO.Path.GetExtension(filePath), ".rpaction", StringComparison.OrdinalIgnoreCase))
            {
                packageFiles.Add(filePath);
                continue;
            }

            if (cursor < 0 || cursor >= capacity)
            {
   // ★ 当前页容量不足 → 自动创建新动作页（参照中键钉住面板的行为）
                int n = _vm.GroupPages.Count + createdPages;
                string newName = $"动作页{n}";
                while (_vm.GroupPages.Any(p => string.Equals(p.DisplayName, newName, StringComparison.OrdinalIgnoreCase)))
                    newName = $"动作页{++n}";
                if (!_vm.AddGroup(newName)) continue;
                targetPage = _vm.GroupPages[_vm.GroupPages.Count - 1];
                capacity = targetPage.Rows * targetPage.Columns;
                cursor = 0;
                createdPages++;
            }

            string fileName = System.IO.Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "新动作";

            var action = new SimpleAction
            {
                Name = fileName,
                Id = Guid.NewGuid().ToString(),
                Group = targetPage.GroupNameInternal // 默认页为 null
            };
            action.Simple.Type = SimpleActionType.LaunchApp;
            action.Simple.Exe = filePath;

   // 尝试从源文件提取图标存入图标库
            string? iconRelPath = IconStore.ImportFromFile(filePath);
            if (iconRelPath is not null) action.Icon = iconRelPath;

            action.Position = cursor;
            _page.Actions.Add(action);
            RegisterAction(action);
            Logger.Info($"GroupManage: 拖拽创建动作「{action.Name}」→ {filePath}（页「{targetPage.DisplayName}」槽位{cursor}）");

            cursor++;
        }

   // .rpaction 分享包：交给 App 经 ImportActionPackageFile 导入（含分组登记、空闲槽位放置、同步显示）
        if (packageFiles.Count > 0)
        {
            ActionPackageFilesDropped?.Invoke(this, (packageFiles.ToArray(), targetPage));
        }

        _vm.Rebuild();
        e.Handled = true;
    }

    private static int FirstEmptySlotIndex(GroupPageModel page)
    {
        for (int i = 0; i < page.Slots.Count; i++)
            if (!page.Slots[i].HasAction) return i;
        return -1;
    }

   /// <summary>
   /// 根据鼠标在 UniformGrid ItemsControl 上的落点坐标，计算目标槽位索引（row * cols + col）。
   /// 落点超出网格范围时返回 -1（调用方应回退到 FirstEmptySlotIndex）。
   /// </summary>
    private static int GetDropSlotIndex(object sender, WpfDragEventArgs e, GroupPageModel page)
    {
        if (sender is not FrameworkElement grid) return -1;
        if (grid.ActualWidth <= 0 || grid.ActualHeight <= 0) return -1;

        var pos = e.GetPosition(grid);
        int cols = page.Columns;
        int rows = page.Rows;

        double cellW = grid.ActualWidth / cols;
        double cellH = grid.ActualHeight / rows;

        int col = (int)(pos.X / cellW);
        int row = (int)(pos.Y / cellH);

   // clamp 到有效范围
        if (col < 0 || col >= cols || row < 0 || row >= rows) return -1;

        return row * cols + col;
    }

   // ================================================================
   //  辅助方法
   // ================================================================

    private void SetDropTarget(Button? btn)
    {
        if (ReferenceEquals(_dropTargetBtn, btn)) return;
        if (_dropTargetBtn is not null)
        {
   // 必须清除本地值，让按钮样式里的主题画刷（ActionSlotBorderBrush）重新生效。
   // 旧实现写死 _defaultBorder（浅灰 #DADADA），在深色卡片上就是一圈白边；
   // 拖拽经过多个格子后每格都残留白边，看起来像多选。
            _dropTargetBtn.ClearValue(Button.BorderBrushProperty);
            _dropTargetBtn.ClearValue(Button.BorderThicknessProperty);
        }
        _dropTargetBtn = btn;
        if (_dropTargetBtn is not null)
        {
            _dropTargetBtn.BorderBrush = _accentBorder;
            _dropTargetBtn.BorderThickness = new Thickness(2.5);
        }
    }

   /// <summary>拖拽中鼠标捕获意外丢失（Alt+Tab / 窗口失活等）时完整取消拖拽，避免旧动作留在拖拽状态。</summary>
    private void MgmtSlot_LostMouseCapture(object sender, WpfMouseEventArgs e)
    {
        if (_isDragging)
        {
            ResetMgmtDragState();
        }
    }

    private void ResetMgmtDragState()
    {
        SetDropTarget(null);
        _isDragging = false;
        _dragSourceSlot = null;
        _dragSourceGroup = null;
        _dragSourceBtn = null;
        _draggedActionForRadial = null;
    }

    private Button? FindButtonForSlot(SlotModel slot)
    {
        var gridHost = GroupGridsHost;
        if (gridHost is null) return null;

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(gridHost); i++)
        {
            var child = VisualTreeHelper.GetChild(gridHost, i);
            var result = FindButtonForSlotRecursive(child, slot);
            if (result is not null) return result;
        }
        return null;
    }

    private static Button? FindButtonForSlotRecursive(DependencyObject parent, SlotModel slot)
    {
        if (parent is Button btn && btn.Tag == slot) return btn;

        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            var result = FindButtonForSlotRecursive(child, slot);
            if (result is not null) return result;
        }
        return null;
    }

    private static GroupPageModel? FindParentGroupPage(DependencyObject child)
    {
        while (child is not null)
        {
            if (child is ItemsControl ic && ic.DataContext is GroupPageModel gpm)
                return gpm;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private (SlotModel?, GroupPageModel?) FindSlotAt(Point windowPos)
    {
        Button? sourceBtn = _dragSourceBtn;
        DependencyObject? hitVisual = null;

        var filter = new HitTestFilterCallback(target =>
            ReferenceEquals(target, sourceBtn) ? HitTestFilterBehavior.ContinueSkipSelf : HitTestFilterBehavior.Continue);
        var result = new HitTestResultCallback(r =>
        {
            hitVisual = r.VisualHit;
            return HitTestResultBehavior.Stop;
        });

        VisualTreeHelper.HitTest(this, filter, result, new PointHitTestParameters(windowPos));

        if (hitVisual is FrameworkElement fe)
        {
            var btn = FindParent<Button>(fe);
            if (btn?.Tag is SlotModel slot)
            {
                var group = FindParentGroupPage(btn);
                return (slot, group);
            }
        }
        return (null, null);
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T t) return t;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private static T? FindFirstVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var deeper = FindFirstVisualChild<T>(child);
            if (deeper is not null) return deeper;
        }
        return null;
    }

    private static MenuItem MakeItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

   /// <summary>轮盘菜单全局热键捕获（与设置窗口入口热键一致：打开 HotKeyCaptureWindow）。</summary>
    private void RadialHotkeyCapture_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new HotKeyCaptureWindow(RadialHotkeyText.Text, allowNoModifier: false);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && dlg.ResultCombo is not null)
        {
   // ResultCombo 为 "" 表示在捕获框内点了「清除」
            RadialHotkeyText.Text = dlg.ResultCombo;
        }
    }

    private void RadialHotkeyClear_Click(object sender, RoutedEventArgs e)
    {
        RadialHotkeyText.Text = string.Empty;
    }

    private void ClearAllRadial_Click(object sender, RoutedEventArgs e)
    {
        if (_radialCfg is null) return;
        var result = AppMessageBox.Show(
            "确定清空全部轮盘动作？\n（各圈位置将恢复为空；点「保存并关闭」后生效，取消可恢复）",
            "确认清空", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _radialCfg.Inner.Clear();
            _radialCfg.Outer.Clear();
            _radialCfg.Third.Clear();
            _radialCfg.Extension.Clear();
            _radialCfg.SubActions.Clear();
            BuildRadialSectors();
            Logger.Info("GroupManage: 已清空全部轮盘动作");
        }
    }

   // ================================================================
   //  公开事件
   // ================================================================

    public event EventHandler<(ActionBase Action, GroupPageModel Group)>? ActionCreated;
    public event EventHandler<(ActionBase Action, GroupPageModel SourceGroup)>? ActionEditRequested;

    /// <summary>
    /// 动作页数据（动作/分组/显影状态）发生变更时触发。
    /// App 据此在管理窗口仍打开时同步刷新钉住的快捷动作面板。
    /// </summary>
    public event EventHandler? ActionPageChanged;

   /// <summary>动作右键「设置快捷键…」：由 App 弹出捕获框并注册全局快捷键。</summary>
    public event EventHandler<ActionBase>? SetHotkeyRequested;

   /// <summary>动作右键「设置位置键…」：由 App 弹出捕获框并写入扩展模式位置键。</summary>
    public event EventHandler<ActionBase>? SetPositionKeyRequested;

   // .rpaction 分享包拖入动作页时触发（由 App 复用 ImportActionPackageFile 导入，而非当作普通文件创建无效 LaunchApp）
    public event EventHandler<(string[] Files, GroupPageModel TargetPage)>? ActionPackageFilesDropped;
}
