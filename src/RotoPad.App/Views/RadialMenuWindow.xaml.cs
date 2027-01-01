using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using Rect = System.Windows.Rect;

// 本工程启用 Windows Forms（UseWindowsForms），SDK 全局导入 System.Windows.Forms / System.Drawing，
// 导致多个 WPF 类型同名冲突；这里显式别名指向 WPF。
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;
using Orientation = System.Windows.Controls.Orientation;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using CornerRadius = System.Windows.CornerRadius;
using WpfColor = System.Windows.Media.Color;
using WpfSize = System.Windows.Size;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfBrushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using DropShadowEffect = System.Windows.Media.Effects.DropShadowEffect;

namespace RotoPad.App.Views;

// RadialRing 枚举已迁至 RotoPad.Core.Models：拖拽重排逻辑要在 Core 里被离线测试。

/// <summary>单个轮盘位置的数据（传递已解析的动作）。</summary>
public sealed class RadialSlotData
{
    public RadialRing Ring { get; init; }
    public int Index { get; init; }
    public ActionBase? Action { get; init; }

   /// <summary>该动作项配置的子动作（最多 7 项）：鼠标悬停时以其为中心展开。</summary>
    public System.Collections.Generic.IReadOnlyList<ActionBase> SubActions { get; init; } = Array.Empty<ActionBase>();
}

/// <summary>轮盘上选中「展开型动作」时携带的上下文。</summary>
public sealed class RadialExpandEventArgs : EventArgs
{
    public ActionBase Action { get; }
    public RadialRing Ring { get; }
    public int Index { get; }

    public RadialExpandEventArgs(ActionBase action, RadialRing ring, int index)
    {
        Action = action;
        Ring = ring;
        Index = index;
    }
}

/// <summary>
/// 轮盘菜单窗口：无边框、置顶、透明浮层，扇形分区样式。
/// 内圈(8)/外圈(8或16)可见 + 扩展圈(8)隐藏交互。
///
/// ★ 尺寸定义（#213 修改）：RingSize 指内两层（内圈+外圈）的直径，不含扩展圈。
///   扩展圈在弹出时不可见但可交互（超出 outerOuterR 的区域）。
///   半径分配：_ringW = (RingSize/2 - _hubR) / 2.0（两等分）。
///
/// 命中检测策略：
///   用顶层透明覆盖网格(RingOverlay)的 MouseMove + 角度/距离数学计算，
///   Canvas 和 Overlay 都显式设为 _ringSize 尺寸（零缩放），
///   用 GetPosition(RingCanvas) 获取坐标与 Path 绘制坐标系完全一致。
///   所有视觉元素全部 IsHitTestVisible=false，只有 RingOverlay 接收鼠标事件。
/// </summary>
public partial class RadialMenuWindow : Window
{
    public event EventHandler<ActionBase>? ActionInvoked;

   /// <summary>
   /// 选中「展开型动作」（文件夹/文件列表）时触发。
   /// 宿主应据此计算锚点并弹出列表；本事件不与 <see cref="ActionInvoked"/> 同时触发。
   /// </summary>
    public event EventHandler<RadialExpandEventArgs>? ExpandRequested;
   /// <summary>扩展圈通用操作「显示面板」触发时由宿主处理（显示 RotoPad 主面板）。</summary>
    public event EventHandler? PanelRequested;
   /// <summary>
   /// 扩展圈通用操作（前进/后退等）的快捷键投递目标：呼出轮盘前用户正在使用的
   /// 前台窗口（如浏览器）。由宿主在弹出时写入。触发时一律把按键发到该窗口，
   /// 而非重新取 GetForegroundWindow()（轮盘 Hide 后前台可能已落回 RotoPad 自身）。
   /// </summary>
    public IntPtr TargetWindow { get; set; } = IntPtr.Zero;
    public ActionBase? CurrentSelection { get; private set; }
    public RadialRing CurrentRing { get; private set; } = RadialRing.Inner;
    public int CurrentIndex { get; private set; } = -1;
    public bool IsGestureMode { get; set; }

    private RadialMenuConfig? _cfg;
    private bool _showLabels = true;
    private bool _hideLabelIfIcon = true;
    private double _ringSize = 420;

    private readonly Dictionary<(RadialRing, int), RadialSlotData> _slotMap = new();
    private readonly Dictionary<(RadialRing, int), Path> _sectorPaths = new();
    private (RadialRing Ring, int Index)? _highlightedSector;
    private bool _isOverExtension;

   // 动作项子菜单（悬停含子项的动作项时以其为中心展开，最多 7 项，朝主轮盘圆心方向留空）
    private sealed class SubItemVisual
    {
        public ActionBase Action = null!;
        public Border? Badge;
        public System.Windows.Shapes.Path? WedgePath;   // 2D 扇环绽放子菜单的子扇区 Path（与主盘同源几何）
        public double X;
        public double Y;
    }

    private readonly List<UIElement> _mainSubBadges = new();   // 主轮盘 +N 子动作角标（2D 子菜单展开时整体隐藏，防止穿透覆盖）
    private bool _subWedgeMode;                                // 当前 2D 子菜单是否为同心扇环绽放模式
    private double _subWIn, _subWOut, _subWTotalSpanDeg, _subWMidAngleDeg;
    private readonly List<(double R0, double R1, double Rel0, double Rel1)> _subWedgeCells = new();

    private readonly List<SubItemVisual> _subItems = new();
    private readonly List<FrameworkElement> _subDecor = new();
    private bool _subMenuOpen;
    private (RadialRing Ring, int Index)? _subParent;
    private RadialSlotData? _subParentSlot;
    private int _hoveredSubIndex = -1;
    private double _subCenterX, _subCenterY, _subRadius, _subOuterR, _subItemSize;

   // 3D 立体展示上下文（方向 A 精密阶梯 / 方向 C 实体键帽 / 方向 B 微倾透视全息；Flat 模式下为 null）
    private Radial3DRenderContext? _ctx3D;
    private SubMenu3DContext? _subCtx3D;
    private UIElement? _active3DNamePill;   // 3D 主盘下方固定的立体全名铭牌（避免与扇区/子项外沿铭牌叠盖）
    private HoloCamera _holoBaseCamera;
    private Matrix _holoParallaxMatrix = Matrix.Identity;
    private double _holoParallaxTargetNx, _holoParallaxTargetNy;
    private double _holoParallaxCurNx, _holoParallaxCurNy;
    private System.Windows.Threading.DispatcherTimer? _holoParallaxTimer;

    // ★ 主题外观：材质由轮盘风格主题驱动——
   //   配色 / 圆角扇形几何 / 描边 / 投影 / 外圈装饰 / 文字颜色与字体；
   //   命中检测、圈层结构与触发逻辑完全不变。
    private RadialWheelThemeProfile _theme = null!;
    private double _themedStrokeW = 1;   // 主题描边宽（按尺寸缩放）
    private double _themedHoverStrokeW = 1.7;   // 主题悬停描边宽
    private Brush _themedBorderBrush = WpfBrushes.Transparent;   // 主题扇区描边
    private Brush? _themedLabelBrush;   // 主题文字颜色
    private Brush? _themedLabelHoverBrush;   // 主题悬停文字颜色
    private Brush? _themedBadgeBrush;   // 主题无图标徽章颜色
    private DropShadowEffect? _sectorShadow;   // 主题扇区投影（冻结共享）
    private DropShadowEffect? _sectorHoverShadow;
    private DropShadowEffect? _hubGlow;   // 辉光主题的 hub 光环（无辉光主题为 null）
    private readonly Dictionary<(RadialRing, int), List<TextBlock>> _labelTexts = new();

   // 扇区画刷运行时持有者（每次 SetRings 由主题重建；字段化便于高亮切换零分配还原）
    private Brush _sectorFill = new SolidColorBrush(WpfColor.FromArgb(0xF5, 0xF5, 0xF5, 0xF5));
    private Brush _sectorFillEmpty = new SolidColorBrush(WpfColor.FromArgb(0xF5, 0xF5, 0xF5, 0xF5));
    private Brush _sectorHoverFill = new SolidColorBrush(WpfColor.FromArgb(0xEF, 0xE8, 0xE8, 0xEE));
    private SolidColorBrush _sectorHoverStroke = new(WpfColor.FromRgb(0xE5, 0x4B, 0x35));

   // 2D 视觉优化（CleanEmptySlots / UniformIconTile / ShowFullNameHint / WheelAnimationsEnabled）：
    private Brush _emptyBorderBrush = WpfBrushes.Transparent;   // 空槽弱描边
    private Brush _themedBadgeTextBrush = WpfBrushes.White;     // 首字母徽章字色（跟 WheelHighlightText 配对 Accent）
    private Brush _iconTileFillBrush = WpfBrushes.Transparent;  // 图标统一底座淡底
    private Brush _iconTileBorderBrush = WpfBrushes.Transparent; // 图标统一底座细边
    private readonly Dictionary<(RadialRing, int), ScaleTransform> _slotIconScales = new();
   // 每个槽位在 ContentCanvas 上的图标/底座/文字/角标元素：2D 子菜单展开时按槽位整体压暗非父扇区
    private readonly Dictionary<(RadialRing, int), List<UIElement>> _slotContentElements = new();
    private Path? _hoverOverlay;   // 2D 悬停高亮覆盖层（不动原扇区 Fill，支持平滑淡入）
    private Path? _focusScrim;     // 2D 子菜单展开时的压暗遮罩（整盘挖空父扇区，压暗底座/扇区/空槽而不依赖逐格透明度）
    private Canvas? _sectorHost;   // 2D 空槽扇区容器（凹槽底，不挂抬升投影）
    private Canvas? _occupiedHost; // 2D 有动作扇区容器（共享一次整体抬升投影，让动作格浮出凹槽底）
    private DropShadowEffect? _raisedShadow; // 动作薄板抬升投影（浅暗主题自适应透明度）
    private Canvas? _subHost;      // 2D 子菜单容器（承载子圆盘与弹入动画）
    private Path? _baseDiscPath;   // 2D 实心底盘（DiscBase 主题）

    // 内部只读属性供离线测试断言（不影响运行时逻辑）
    internal double VisibleOuterDrawRadius => _drawOuterR;
    internal double WheelHubRadius => _hubR;
    internal double WheelCanvasCenterX => _centerX;
    internal IReadOnlyDictionary<(RadialRing Ring, int Index), Path> SectorPathsView => _sectorPaths;
    internal Path? HoverOverlayPath => _hoverOverlay;
    internal Path? FocusScrimForTest => _focusScrim;
    internal Border HubHintBorder => HubBorder;
    internal Brush? BaseDiscFillForTest => _baseDiscPath?.Fill;
    internal int BaseDiscZForTest => _baseDiscPath is null ? -1 : Panel.GetZIndex(_baseDiscPath);
    internal int EmptyHostZForTest => _sectorHost is null ? -1 : Panel.GetZIndex(_sectorHost);
    internal int OccupiedHostZForTest => _occupiedHost is null ? -1 : Panel.GetZIndex(_occupiedHost);
    internal Radial3DRenderContext? Context3DForTest => _ctx3D;
    internal UIElement? Active3DNamePillForTest => _active3DNamePill;
    internal SubMenu3DContext? SubContext3DForTest => _subCtx3D;
    internal int HoveredSubIndexForTest => _hoveredSubIndex;
    internal int IndicatorLayerZ => Panel.GetZIndex(Indicator);
    internal int ContentLayerZ => Panel.GetZIndex(ContentCanvas);
    internal bool IndicatorVisibleNow => Indicator.Visibility == Visibility.Visible;
    internal bool IsSubMenuOpenForTest => _subMenuOpen;
    internal Point SubMenuCenterForTest => new(_subCenterX, _subCenterY);
    internal bool SubWedgeModeForTest => _subWedgeMode;
    internal (double RIn, double ROut, double SpanDeg, double MidAngleDeg) SubWedgeInfoForTest
        => (_subWIn, _subWOut, _subWTotalSpanDeg, _subWMidAngleDeg);
    internal List<Point> SubItemCentersForTest
    {
        get
        {
            var list = new List<Point>(_subItems.Count);
            foreach (var it in _subItems) list.Add(new Point(it.X, it.Y));
            return list;
        }
    }
    internal int VisibleMainSubBadgeCountForTest
    {
        get
        {
            int n = 0;
            foreach (var b in _mainSubBadges)
                if (b.Visibility == Visibility.Visible) n++;
            return n;
        }
    }
    internal Point GetSlotCenterForTest(RadialRing ring, int index) => GetSlotCenter(ring, index);

   // ★ 扩展圈默认通用操作名（与 GroupManageWindow._extensionDefaults 保持一致）
   //   0=上:切换窗口  1=右上:显示面板  2=右:前进  3=右下:关闭文档
   //   4=下:末尾      5=左下:回车      6=左:后退  7=左上:关闭窗口
    private static readonly string[] _extensionDefaults =
    {
        "切换窗口", "显示面板", "前进", "关闭文档",
        "末尾", "回车", "后退", "关闭窗口"
    };

   // 半径缓存（支持内三圈 8+8+8 / 8+16+24 + 可选最外圈 16 格；画布四周留子动作展开空间）
    private double _hubR, _ringW, _innerOuterR, _outerOuterR, _thirdOuterR, _extOuterR, _drawOuterR;
    private double _canvasSize, _centerX, _centerY;

   /// <summary>中心提示文本的基准字号（取自 XAML，11px）。每次显示提示都从它起算，缩放只作用于当前这条提示。</summary>
    private readonly double _hubBaseFontSize;

   // 当前鼠标位置（用于指示线中点跟随）
    private double _cursorX, _cursorY;

   // 边缘夹紧后把指针移到轮盘中心（Show 之后延后到消息队列空闲时执行 + 重试，
   // 避免 Show 期间积压的鼠标移动把刚移好的指针又带走）
    private bool _pointerCenterPending;
    private int _pointerCenterX, _pointerCenterY, _pointerCenterRetries;
    private bool _pointerCenterWarped;
   // 本次呼出轮盘时轮盘中心被屏幕边界夹紧（按下点 != 轮盘中心）
    private bool _gestureShifted;
    private double _gestureOriginX, _gestureOriginY;   // 屏幕物理像素：按下点（退化方向基准）
    private System.Windows.Threading.DispatcherTimer? _pointerCenterTimer;

   // 子菜单开启门槛只保留手势模式的「指针确实移动过」（去掉 150ms 固定等待——
   // 那是给旧复用窗口兜底的，会让呼出初期悬停含子动作的扇区有轻微停顿/不跟手；每次重建/清理后不再需要）。
    private bool _subMenuPointerMoved;
    private double _subMenuBaseX, _subMenuBaseY;   // 基准=轮盘中心（手势坐标已按按下点原点换算）

   /// <summary>轮盘当前是否处于展示态（常驻离屏待机时 false）。</summary>
    private bool _wheelActive;

   /// <summary>窗口自行收起（Esc / 点 hub / 扩展圈通用操作）时通知宿主复位 _radialShowing 等状态。</summary>
    public event EventHandler? DismissRequested;

   /// <summary>
   /// 手势模式下轮盘被屏幕边界夹紧、且指针尚未成功移到中心（或已放弃移动）时，
   /// 方向应以「按下点」为圆心计算（等价于把轮盘平移回按下点），避免指针留在边缘导致
   /// 方向永远指向边缘或高亮错乱。成功把指针移到轮盘中心后返回 false（按真实中心算）。
   /// </summary>
    public bool UsePressOriginForGesture => _gestureShifted && !_pointerCenterWarped;

   /// <summary>按下点（屏幕物理像素），仅 <see cref="UsePressOriginForGesture"/> 为 true 时有效。</summary>
    public double GestureOriginX => _gestureOriginX;
    public double GestureOriginY => _gestureOriginY;

    public RadialMenuWindow()
    {
        InitializeComponent();
        _hubBaseFontSize = HubText.FontSize;
        Icon = AppIcon.WpfIcon;
        ShowActivated = false;
        PreviewKeyDown += OnPreviewKeyDown;

   // ★ 命中检测：顶层透明覆盖网格接收所有鼠标事件
        RingOverlay.MouseMove += Overlay_MouseMove;
        RingOverlay.MouseLeave += Overlay_MouseLeave;
        RingOverlay.MouseLeftButtonDown += Overlay_MouseDown;

   // 收起/隐藏时同步清理子菜单、高亮与门槛状态（常驻离屏待机，正常收起走 Dismiss()）
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                ResetHoloParallax();
                CloseSubMenu();
                ClearSectorHighlight();
                _subMenuPointerMoved = false;
            }
        };
    }

   /// <summary>
   /// 常驻离屏待机。真窗口只创建一次并保持显示在虚拟屏幕外，避免每次呼出都
   /// EnsureHandle + 首次 Show（实测约 110ms + 60ms 的 UI 卡顿）；也不再 Hide/Show 复用（残影来源）。
   /// 窗口不可见（离屏）时保持空白画面，移回屏幕后只渲染新内容。
   /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
   // 常驻离屏后从 Alt-Tab / 任务栏彻底隐藏，避免被当作可切换窗口
                int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);

                // 允许透明大窗口突破系统默认最大尺寸限制（否则大轮盘会被窗口底边裁掉，见 WndProc 注释）
                System.Windows.Interop.HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

                // 首次 Show 时系统会在 hook 安装前就按默认上限把窗口高度截短（如 1220）；
                // hook 装好后等布局完成再套用一次完整画布尺寸，让大轮盘窗口真正展开到 1.72×RingSize。
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_canvasSize <= 0 || !IsLoaded) return;
                    double target = _canvasSize;
                    if (Math.Abs(Width - target) > 0.5) Width = target;
                    if (Math.Abs(Height - target) > 0.5) Height = target;
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        catch
        {
   // 样式设置失败不影响功能
        }
    }

    private const int WM_GETMINMAXINFO = 0x0024;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }

   /// <summary>
   /// 放行超过系统默认上限的透明大窗口。
   /// Windows 默认把顶层窗口最大尺寸限制在「虚拟屏幕尺寸 + 边框」（本机约 1220 DIP），
   /// 而轮盘画布 = 1.72 × RingSize（RingSize=1200 时约 2064 DIP）。窗口高度被截短后，
   /// 轮盘仍按完整画布居中绘制，下半部分就被窗口底边裁掉（主屏 928 侥幸完整、副屏 1037 明显截断）。
   /// </summary>
    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO && lParam != IntPtr.Zero)
        {
            try
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                const int maxTrackPx = 12000; // 物理像素，足够容纳 1200 DIP 画布在高缩放下的尺寸
                if (mmi.ptMaxTrackSize.X < maxTrackPx) mmi.ptMaxTrackSize.X = maxTrackPx;
                if (mmi.ptMaxTrackSize.Y < maxTrackPx) mmi.ptMaxTrackSize.Y = maxTrackPx;
                Marshal.StructureToPtr(mmi, lParam, false);
                handled = true;
            }
            catch
            {
                // 结构体读取失败时交给默认处理，不影响轮盘功能
            }
        }

        return IntPtr.Zero;
    }

   /// <summary>把窗口挪到所有显示器左侧/上方之外的离屏区域（DIP 坐标）。</summary>
    public void ParkOffscreen()
    {
        try
        {
            double w = Width > 0 && !double.IsNaN(Width) ? Width : (_canvasSize > 0 ? _canvasSize : 600);
            double h = Height > 0 && !double.IsNaN(Height) ? Height : (_canvasSize > 0 ? _canvasSize : 600);
            Left = SystemParameters.VirtualScreenLeft - w - 200;
            Top = SystemParameters.VirtualScreenTop - h - 200;
        }
        catch
        {
   // 忽略：极端环境保持原位
        }
    }

   /// <summary>
   /// 收起轮盘 = 移回离屏 + 清空旧画面 + 复位状态（宿主随即可复用来再次呼出）。
   /// 清空 RingCanvas 确保离屏合成表面不再留有子项圆圈，移回可见区时不会闪出旧内容。
   /// </summary>
    public void DismissToStandby()
    {
        _wheelActive = false;
        _pointerCenterPending = false;
        _pointerCenterTimer?.Stop();
        ResetHoloParallax();

        CloseSubMenu();
        ClearHighlight();
        CurrentIndex = -1;
        CurrentRing = RadialRing.Inner;
        CurrentSelection = null;
        _subMenuPointerMoved = false;
        _subMenuBaseX = _subMenuBaseY = _canvasSize / 2;
        _ctx3D = null;
        _subCtx3D = null;

   // 先移出可见区域，再清空画布：同一 UI 批次内不产生中间渲染，旧画面不会闪现
        ParkOffscreen();
   // 清掉内容层可能残留的透明度动画并复位为 1.0（避免离屏待机时残留动画时钟影响下次呼出首帧）
        RingCanvas.BeginAnimation(OpacityProperty, null);
        ContentCanvas.BeginAnimation(OpacityProperty, null);
        RingCanvas.Opacity = 1.0;
        ContentCanvas.Opacity = 1.0;
        RingCanvas.Children.Clear();
        _active3DNamePill = null;
        ContentCanvas.Children.Clear();
        _hoverOverlay = null;
        _focusScrim = null;
        _sectorHost = null;
        _subHost = null;
        _slotIconScales.Clear();
        _slotContentElements.Clear();
        _slotMap.Clear();
        _sectorPaths.Clear();
        _mainSubBadges.Clear();
        _labelTexts.Clear();
        _highlightedSector = null;
        _isOverExtension = false;
        HubContent.Visibility = Visibility.Collapsed;
        Indicator.Visibility = Visibility.Collapsed;
    }

   /// <summary>
   /// 启动后在空闲时预热一次——把窗口/句柄与首帧渲染开销提前付掉，
   /// 之后首次右键呼出也不会卡顿（之后常驻离屏待机）。
   /// </summary>
    public void WarmUp(IEnumerable<RadialSlotData> slots, RadialMenuConfig cfg, PanelStyleProfile style)
    {
        SetRings(slots, cfg, showLabels: true, gestureControlled: false);
        ApplyTheme(style);
        ParkOffscreen();
        new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        Show();
        UpdateLayout();
        DismissToStandby();
    }

    private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);

   /// <summary>
   /// 填充轮盘数据并布局。每次呼出前调用。
   /// <paramref name="maxRingSize"/> 为当前触发点所在屏幕可容纳的最大逻辑尺寸（DIP，由调用方按屏幕工作区与 DPI 算出）；
   /// 配置值先钳制到 [300, 1200]，再与屏幕上限取小，避免大尺寸/小屏/高缩放下轮盘被屏幕边缘截断。
   /// </summary>
    public void SetRings(
        IEnumerable<RadialSlotData> slots, RadialMenuConfig cfg, bool showLabels, bool gestureControlled,
        double maxRingSize = RadialMenuConfig.MaxRingSize)
    {
        _cfg = cfg;
        _showLabels = showLabels;
        _hideLabelIfIcon = cfg.HideLabelIfIcon;
        IsGestureMode = gestureControlled;
        double screenMax = Math.Clamp(maxRingSize, RadialMenuConfig.MinRingSize, RadialMenuConfig.MaxRingSize);
        _ringSize = Math.Min(RadialMenuConfig.ClampRingSize(cfg.RingSize), screenMax);   // ★ 300–1200，且不超过屏幕可容纳尺寸

   // 窗口四周留出子动作展开的空白（父动作在轮盘边缘时子项与外侧文字仍完整显示）。
   // 轮盘本体仍以 _ringSize 为直径，Canvas/Overlay 同尺寸并把轮盘画在正中心。
        double pad = _ringSize * 0.36;
        _canvasSize = _ringSize + pad * 2;
        Width = _canvasSize;
        Height = _canvasSize;
        RingCanvas.Width = _canvasSize;
        RingCanvas.Height = _canvasSize;
        RingOverlay.Width = _canvasSize;
        RingOverlay.Height = _canvasSize;

        CloseSubMenu();
        ResetHoloParallax();
        RingCanvas.Children.Clear();
        ContentCanvas.Children.Clear();
        _active3DNamePill = null;
        ContentCanvas.Opacity = 1.0;
        _hoverOverlay = null;
        _focusScrim = null;
        _sectorHost = null;
        _subHost = null;
        _slotIconScales.Clear();
        _slotContentElements.Clear();
        _slotMap.Clear();
        _sectorPaths.Clear();
        _mainSubBadges.Clear();
        _highlightedSector = null;
        _isOverExtension = false;
        ClearHighlight();
   // 重置选中与子菜单开启门槛（刚弹出不自动展开子菜单；仅手势模式需指针先真实移动）
        CurrentIndex = -1;
        CurrentRing = RadialRing.Inner;
        CurrentSelection = null;
        _subMenuPointerMoved = false;
        _subMenuBaseX = _canvasSize / 2;
        _subMenuBaseY = _canvasSize / 2;
        _wheelActive = true;

    // ★ 主题材质：由当前轮盘风格主题驱动；
   //   尺寸缩放基于本次 _ringSize（修复此前沿用上次呼出值的隐患）
        _theme = RadialWheelTheme.Resolve(cfg.WheelStyle);
        _labelTexts.Clear();
        double sizeScale = _ringSize / 420.0;
        double wheelAlpha = Clamp(_theme.WheelOpacity, 0.6, 1.0);
   // ★ 扇区填充改为 RadialWheelPaint 生成：辉光主题是「中心浅 → 外缘深」的整盘径向渐变，
   //   旧五风格没有 WheelBackgroundEnd，退回纯色，渲染结果不变。填充画刷依赖圆心/半径，故延后到半径算完再建。
        _themedBorderBrush = RadialWheelPaint.CreateBorder(_theme);
        _sectorHoverStroke = RadialWheelDecorations.HexBrush(_theme.Accent);
        _indicatorColor = _sectorHoverStroke;
        _themedStrokeW = Math.Max(1.0, _theme.StrokeWidth * sizeScale);
        _themedHoverStrokeW = Math.Min(4.0, _theme.StrokeWidth + 0.7);
        _themedLabelBrush = RadialWheelDecorations.HexBrush(_theme.WheelText);
        _themedLabelHoverBrush = RadialWheelDecorations.HexBrush(_theme.WheelHighlightText);
        _themedBadgeBrush = RadialWheelDecorations.HexBrush(_theme.Accent);
   // 首字母徽章字色与 Accent 底色配对（修复 Aurora 浅绿 Accent 配白字对比度不足）：
        _themedBadgeTextBrush = RadialWheelDecorations.HexBrush(_theme.WheelHighlightText);
   // 空槽弱描边 + 统一图标底座（以 WheelText 亮度自适应深浅主题：深主题呈淡玻璃底、浅主题呈淡灰底）
        _emptyBorderBrush = RadialWheelDecorations.HexBrush(_theme.WheelBorder, 0.16);
        var labelColor = RadialWheelDecorations.HexColor(_theme.WheelText);
        var tileFill = new SolidColorBrush(WpfColor.FromArgb(20, labelColor.R, labelColor.G, labelColor.B));
        tileFill.Freeze();
        _iconTileFillBrush = tileFill;
        var tileBorder = new SolidColorBrush(WpfColor.FromArgb(52, labelColor.R, labelColor.G, labelColor.B));
        tileBorder.Freeze();
        _iconTileBorderBrush = tileBorder;
        var black = WpfColor.FromRgb(0, 0, 0);
        var accentColor = _sectorHoverStroke.Color;
        _sectorShadow = RadialWheelDecorations.CreateShadow(black, _theme.ShadowBlur, _theme.ShadowDepth, _theme.ShadowOpacity);
   // 悬停辉光优先于投影：辉光主题下悬停扇区是被「点亮」而非「抬起」
        _sectorHoverShadow = RadialWheelPaint.CreateGlow(_theme, 1.0)
            ?? RadialWheelDecorations.CreateShadow(accentColor, _theme.ShadowBlur, _theme.ShadowDepth, _theme.ShadowOpacity);
        _hubGlow = RadialWheelPaint.CreateGlow(_theme, 0.55);

   // ★ 轮盘透明度：整窗语义——分组管理滑块直接控制窗口 Opacity，与预览画布一致；
   //   主题 WheelOpacity 只负责扇区材质通透感，不再与用户滑块相乘。
        this.Opacity = Clamp(_cfg?.PanelOpacity ?? 0.92, 0.4, 1.0);

        double cx = _canvasSize / 2, cy = _canvasSize / 2;
        _centerX = cx;
        _centerY = cy;

   // ---- 尺寸公式（修正）----
   // 可视动作层：内圈(8) + 外圈(8/16) + 可选第三圈(8/24)；
   // 最外扩展圈固定 8 方向、运行时不可见（不画扇形），仅在外侧留一圈宽度做方向命中。
        bool thirdEnabled = cfg.ThirdRingEnabled;
        int actionRingCount = thirdEnabled ? 3 : 2;
        _hubR = _ringSize * 0.06;
        double maxActionR = _ringSize / 2.0 * 0.86;
        _ringW = (maxActionR - _hubR) / actionRingCount;
        _innerOuterR = _hubR + _ringW;
        _outerOuterR = _innerOuterR + _ringW;
        _thirdOuterR = thirdEnabled ? _outerOuterR + _ringW : _outerOuterR;
        _extOuterR = _thirdOuterR + _ringW;   // 不可见扩展圈外边界（固定 8 方向）
        _drawOuterR = _thirdOuterR;   // 实际绘制扇形的最外半径

   // ---- 3D 立体展示分支（方向 A 精密阶梯 / 方向 C 实体键帽 / 方向 B 微倾透视全息）----
        Radial3DStyle style3D = cfg.Effective3DStyle;
        if (style3D != Radial3DStyle.Flat)
        {
   // 填充槽位字典后再构建 3D 主轮盘，以便内容一次到位
            foreach (var s in slots)
                _slotMap[(s.Ring, s.Index)] = s;

            _ctx3D = Build3DMainWheel(cfg, _theme, style3D, cx, cy, thirdEnabled, actionRingCount);
            return;
        }
        _ctx3D = null;

        foreach (var s in slots)
            _slotMap[(s.Ring, s.Index)] = s;

        ContentCanvas.Width = _canvasSize;
        ContentCanvas.Height = _canvasSize;
        bool cleanEmpty = cfg.CleanEmptySlots;
        _baseDiscPath = null;

   // 扇区填充：开启空槽退底时，DiscBase 主题用「凹槽暗色填充」（压暗约 48% 的不透明扇形色）直接盖在正常亮度底盘上，
   // 让空槽成为真正的深色凹坑、动作格保持亮板浮出；关闭时完全恢复旧版 0.55 透明空槽填充。
        _sectorFill = RadialWheelPaint.CreateSectorFill(_theme, cx, cy, _drawOuterR, wheelAlpha);
        _sectorFillEmpty = cleanEmpty
            ? (_theme.DiscBase
                ? RadialWheelPaint.CreateRecessedDiscFill(_theme, cx, cy, _drawOuterR, wheelAlpha)
                : RadialWheelPaint.CreateSectorFill(_theme, cx, cy, _drawOuterR, wheelAlpha * 0.22))
            : RadialWheelPaint.CreateSectorFill(_theme, cx, cy, _drawOuterR, wheelAlpha * 0.55);
        _sectorHoverFill = RadialWheelPaint.CreateHoverFill(_theme, cx, cy, _drawOuterR, wheelAlpha);
        _raisedShadow = RadialWheelDecorations.CreateShadow(black, Math.Max(10, _theme.ShadowBlur * 0.8), 2.5,
            _theme.IsDark ? 0.42 : 0.18);

        _sectorHost = new Canvas
        {
            Width = _canvasSize,
            Height = _canvasSize,
            IsHitTestVisible = false
        };
        Panel.SetZIndex(_sectorHost, 1);
        RingCanvas.Children.Add(_sectorHost);

   // 有动作扇区容器（仅 cleanEmpty 模式使用）：一组共享一次抬升投影，动作薄板浮出凹槽托盘，避免逐格灰晕叠加
        _occupiedHost = new Canvas
        {
            Width = _canvasSize,
            Height = _canvasSize,
            IsHitTestVisible = false,
            Effect = cleanEmpty ? _raisedShadow : null
        };
        Panel.SetZIndex(_occupiedHost, 2);
        RingCanvas.Children.Add(_occupiedHost);

   // 实心圆盘保持主题正常亮度（两种模式一致）；空槽靠上方凹坑填充退底、动作格带抬升投影浮出。
   // ★ ZIndex=-1 必须在 _sectorHost(1) 与 _occupiedHost(2) 之下（装饰 Z=0 在其上），否则底盘会盖住扇区层！
        if (_theme.DiscBase)
        {
            _baseDiscPath = new System.Windows.Shapes.Path
            {
                Fill = _sectorFill,
                Data = new System.Windows.Media.EllipseGeometry(new System.Windows.Point(cx, cy), _drawOuterR, _drawOuterR),
                IsHitTestVisible = false,
                Effect = _sectorShadow
            };
            Panel.SetZIndex(_baseDiscPath, -1);
            RingCanvas.Children.Add(_baseDiscPath);
        }

   // Hub 圆（Z=4 在扇区层之上；_hoverOverlay Z=6）
        var hub = new System.Windows.Shapes.Path
        {
            Fill = _sectorFill,
            Stroke = _themedBorderBrush,
            StrokeThickness = Math.Max(0.8, _themedStrokeW),
            Data = new System.Windows.Media.EllipseGeometry(new System.Windows.Point(cx, cy), _hubR, _hubR),
            IsHitTestVisible = false,
            Effect = _hubGlow ?? _sectorShadow
        };
        Panel.SetZIndex(hub, 3);
        RingCanvas.Children.Add(hub);

   // 构建扇形（经典 2D 模式；3D 模式已在上方提前构建并返回）
        BuildSectorRing(RadialRing.Inner, RadialMenuConfig.InnerCount, _hubR, _innerOuterR, cx, cy);
        BuildSectorRing(RadialRing.Outer, cfg.EffectiveOuterCount, _innerOuterR, _outerOuterR, cx, cy);
        if (thirdEnabled)
            BuildSectorRing(RadialRing.Third, cfg.EffectiveThirdCount, _outerOuterR, _thirdOuterR, cx, cy);
   // ★ 扩展圈保持原设计：运行时不可见（不绘制扇形），固定 8 方向，仅外侧做命中

    // 主题外圈装饰
        RadialWheelDecorations.Render(RingCanvas, cx, cy, _drawOuterR, _theme, _ringSize / 420.0);

   // 悬停高亮覆盖层：置于扇区上层（RingCanvas 内 Z=4，窗口级指示线与 ContentCanvas 内容层在其上）
        _hoverOverlay = new Path
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Opacity = 1.0
        };
        Panel.SetZIndex(_hoverOverlay, 6);
        RingCanvas.Children.Add(_hoverOverlay);
    }

   /// <summary>
   /// 呼出收尾（在窗口已移动到目标位置并布局后调用）。
   /// ★ 2D 呼出不做透明度淡入：实测 75ms 的快速淡入在真实渲染下首帧就跳到约 60%~80% 不透明度、
   ///   2~4 帧（约 40ms）内即到 100%，肉眼呈现为「闪一下」；改为直接以全不透明显示。
   ///   过渡动效（悬停高亮淡入、图标微放大、子菜单弹入）不受影响；3D 同样直接显示。
   /// </summary>
    public void PlayOpenAnimation()
    {
        RingCanvas.BeginAnimation(OpacityProperty, null);
        ContentCanvas.BeginAnimation(OpacityProperty, null);
        RingCanvas.Opacity = 1.0;
        ContentCanvas.Opacity = 1.0;
    }

   /// <summary>
   /// 构建 3D 立体主轮盘（方向 A 精密阶梯 / 方向 C 实体键帽 / 方向 B 微倾透视全息）。
   /// </summary>
    private Radial3DRenderContext Build3DMainWheel(
        RadialMenuConfig cfg, RadialWheelThemeProfile theme, Radial3DStyle style3D,
        double cx, double cy, bool thirdEnabled, int actionRingCount)
    {
        double sizeScale = _ringSize / 420.0;
        var pal = Radial3DPalette.Create(theme, style3D, sizeScale);

   // 3D 模式下底盘紧贴最外动作圈（仅保留精致薄金属边/表圈，不向外扩展暗色宽环，确保最外扩展圈运行时完全不可见）
        double wheelR = style3D == Radial3DStyle.TactileHardware
            ? _drawOuterR + 10.5 * sizeScale
            : _drawOuterR + 6.5 * sizeScale;
        double holoCx = cx;
        double holoCy = cy + _ringSize * 0.04;   // 略下移 4%，为顶部 12 点空中 3D 子翼留出更舒展空间
        var holoCam = HoloCamera.CreateDefault(holoCx, holoCy);
        _holoBaseCamera = holoCam;

        var ctx = new Radial3DRenderContext
        {
            Canvas = RingCanvas,
            Style = style3D,
            Theme = theme,
            Palette = pal,
            CenterX = style3D == Radial3DStyle.TiltedHolo ? holoCx : cx,
            CenterY = style3D == Radial3DStyle.TiltedHolo ? holoCy : cy,
            WheelRadius = wheelR,
            DrawOuterR = _drawOuterR,
            HubR = _hubR,
            RingW = _ringW,
            ActionRingCount = actionRingCount,
            OuterCount = cfg.EffectiveOuterCount,
            ThirdCount = thirdEnabled ? cfg.EffectiveThirdCount : 0,
            IsPreview = false,
            ShowLabels = _showLabels,
            HideLabelIfIcon = _hideLabelIfIcon,
            OuterTextLayout = cfg.OuterTextLayout,
            CanvasSize = _canvasSize,
            CleanEmpty3D = cfg.CleanEmpty3D,
            FullName3DPill = cfg.FullName3DPill,
            Sectors = new Dictionary<(RadialRing, int), Sector3DVisual>(),
            HoloCamera = holoCam,
            InnerOuterR = _innerOuterR,
            OuterOuterR = _outerOuterR,
            ThirdOuterR = _thirdOuterR,
            ExtOuterR = _extOuterR
        };

        (bool HasAction, string Name, bool HasIcon, int SubActionCount) SlotInfo((RadialRing Ring, int Index) key)
        {
            if (_slotMap.TryGetValue(key, out var s) && s.Action is not null)
                return (true, s.Action.Name, HasIcon(s.Action), s.SubActions?.Count ?? 0);
            return (false, string.Empty, false, 0);
        }

        UIElement? MakeSlotIcon((RadialRing Ring, int Index) key)
        {
            if (!_slotMap.TryGetValue(key, out var s) || s.Action is null) return null;
            var src = ActionIconConverter.ConvertStatic(s.Action);
            if (src is null) return null;
            return new Image { Source = src, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }

        switch (style3D)
        {
            case Radial3DStyle.TactileHardware:
                Radial3DWheelRenderer.RenderTactileHardware(ctx, MakeSlotIcon, SlotInfo);
                break;
            case Radial3DStyle.TiltedHolo:
                Radial3DWheelRenderer.RenderTiltedHolo(ctx, MakeSlotIcon, SlotInfo);
                break;
            default:
                Radial3DWheelRenderer.RenderMachinedDeck(ctx, MakeSlotIcon, SlotInfo);
                break;
        }

        return ctx;
    }

   /// <summary>
   /// ★ 渲染扩展圈标签（径向旋转）。
   /// 扩展圈不画扇形（不可见），但在每个位置显示标签：
   ///   - 有绑定动作 → 显示动作名称
   ///   - 空槽位 → 显示默认通用操作名
   /// </summary>
    private void RenderExtensionLabels(double cx, double cy)
    {
        int extCount = RadialMenuConfig.ExtensionCount;
        double extInnerR = _outerOuterR;   // 扩展圈内边界 = 外圈外边界
        double extOuterR = _extOuterR;   // 扩展圈外边界
        double angleStep = 360.0 / extCount;

        for (int i = 0; i < extCount; i++)
        {
   // ★ 偏移半格：与扇区绘制一致
            double startDeg = -90 - angleStep / 2.0 + i * angleStep;
            double endDeg = startDeg + angleStep;
            double midDeg = (startDeg + endDeg) / 2.0;
            double midRad = midDeg * Math.PI / 180.0;
            double midR = (extInnerR + extOuterR) / 2.0;

            double labelX = cx + Math.Cos(midRad) * midR;
            double labelY = cy + Math.Sin(midRad) * midR;

            string text;
            if (_slotMap.TryGetValue((RadialRing.Extension, i), out var slot) && slot.Action is not null)
                text = slot.Action.Name;   // 用户绑定的动作名
            else if (i < _extensionDefaults.Length)
                text = _extensionDefaults[i];   // 默认通用操作名
            else
                continue;

            var label = new TextBlock
            {
                Text = text,
                FontSize = Math.Max(9, _ringSize * 0.022),
                Foreground = new SolidColorBrush(WpfColor.FromRgb(0x88, 0x88, 0x88)),
                MaxWidth = _ringW * 1.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(midDeg + 90)   // ★ 径向旋转：文字沿弧线方向排列
            };
            label.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            double labelW = label.DesiredSize.Width;
            Canvas.SetLeft(label, labelX - labelW / 2);
            Canvas.SetTop(label, labelY - label.DesiredSize.Height / 2);
            RingCanvas.Children.Add(label);
        }
    }

    private void BuildSectorRing(RadialRing ring, int count, double innerR, double outerR, double cx, double cy)
    {
        if (_cfg is null) return;
        double angleStep = 360.0 / count;

    // ★ 扇区间隙与圆角按轮盘尺寸缩放
        double sizeScale = _ringSize / 420.0;
        double gap = _theme.SectorGap * sizeScale;
        double cornerR = _theme.CornerRadius * sizeScale;

        bool cleanEmpty = _cfg.CleanEmptySlots;
        Canvas host = _sectorHost ?? RingCanvas;
        double emptyStrokeW = Math.Max(0.5, _themedStrokeW * 0.65);

        for (int i = 0; i < count; i++)
        {
   // ★ 偏移半格：12点钟方向为扇区中心（非边界线）
            double startDeg = -90 - angleStep / 2.0 + i * angleStep;
            double endDeg = startDeg + angleStep;
            double startRad = startDeg * Math.PI / 180.0;
            double endRad = endDeg * Math.PI / 180.0;

            var sectorPath = new Path
            {
                Data = RadialSectorGeometry.Create(cx, cy, startDeg, endDeg, innerR, outerR, "Original", gap, cornerR)
            };

            bool hasAction = _slotMap.TryGetValue((ring, i), out var slot) && slot.Action is not null;
            sectorPath.Fill = hasAction ? _sectorFill : _sectorFillEmpty;
            Canvas targetHost = host;
            if (cleanEmpty)
            {
   // 空槽：留在底层凹槽容器（弱描边、无投影）；有动作：放进抬升容器，共享整体抬升投影浮出槽底
                sectorPath.Stroke = hasAction ? _themedBorderBrush : _emptyBorderBrush;
                sectorPath.StrokeThickness = hasAction ? _themedStrokeW : emptyStrokeW;
                sectorPath.Effect = null;
                if (hasAction && _occupiedHost is not null) targetHost = _occupiedHost;
            }
            else
            {
                sectorPath.Stroke = _themedBorderBrush;
                sectorPath.StrokeThickness = _themedStrokeW;
                sectorPath.Effect = _sectorShadow;
            }
            sectorPath.Tag = (ring, i);
   // Path 不绑定鼠标事件——由 Overlay 统一处理
            targetHost.Children.Add(sectorPath);
            _sectorPaths[(ring, i)] = sectorPath;

            if (hasAction)
                RenderSlotContent(slot!, ring, i, innerR, outerR, cx, cy, startRad, endRad);
            else if (ring == RadialRing.Extension && i < _extensionDefaults.Length)
                RenderDefaultExtensionLabel(i, innerR, outerR, cx, cy, startRad, endRad);
        }
    }

   /// <summary>扩展圈空位的默认通用操作名（径向旋转文字），与编辑区预览一致。</summary>
    private void RenderDefaultExtensionLabel(int index, double innerR, double outerR, double cx, double cy, double startRad, double endRad)
    {
        var center = GetSectorCenter(cx, cy, innerR, outerR, startRad, endRad);
        double midDeg = (startRad + endRad) * 0.5 * 180.0 / Math.PI;
        var label = new TextBlock
        {
            Text = _extensionDefaults[index],
            FontSize = Math.Max(8, _ringSize * 0.017),
            Foreground = _themedLabelBrush,
            FontFamily = new FontFamily(_theme.FontFamily),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(midDeg + 90)
        };
        label.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, center.X - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, center.Y - label.DesiredSize.Height / 2);
        RingCanvas.Children.Add(label);
    }

   // ==================== 覆盖层命中检测（核心） ====================

   /// <summary>按光标在 Canvas 内的坐标判断主轮盘圈层与扇区（超出最外圈/中心 hub 返回 false）。</summary>
    private bool TryHitMainSlot(Point pos, out RadialRing ring, out int index, out double dist)
    {
        double dx, dy, angDeg;
        if (_ctx3D is { Style: Radial3DStyle.TiltedHolo } holoCtx)
        {
   // 方向 B：先逆变换视差矩阵再 3D 逆透视射线求交，把屏幕坐标精确反算到倾斜盘面局部极坐标（指哪打哪）
            Point localPos = _holoParallaxMatrix.IsIdentity
                ? pos
                : Radial3DWheelRenderer.InvertHoloStagePoint(_holoParallaxMatrix, pos);
            holoCtx.HoloCamera.TryHitPolar(localPos.X, localPos.Y, 6.0 * (_ringSize / 420.0), out dist, out angDeg);
            dx = dy = 0;
        }
        else
        {
            double cx = _ctx3D?.CenterX ?? (_canvasSize / 2);
            double cy = _ctx3D?.CenterY ?? (_canvasSize / 2);
            dx = pos.X - cx;
            dy = pos.Y - cy;
            dist = Math.Sqrt(dx * dx + dy * dy);
            angDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        }

        ring = RadialRing.Inner;
        index = -1;
        if (dist <= _hubR) return false;

        int count;
        if (dist <= _innerOuterR)
        {
            ring = RadialRing.Inner;
            count = RadialMenuConfig.InnerCount;
        }
        else if (dist <= _outerOuterR)
        {
            ring = RadialRing.Outer;
            count = _cfg?.EffectiveOuterCount ?? RadialMenuConfig.OuterCount;
        }
        else if (_cfg?.ThirdRingEnabled == true && dist <= _thirdOuterR)
        {
            ring = RadialRing.Third;
            count = _cfg?.EffectiveThirdCount ?? RadialMenuConfig.ThirdCount;
        }
        else if (dist <= _extOuterR)
        {
   // 扩展圈：固定 8 个方向、运行时不可见（与历史行为一致）
            ring = RadialRing.Extension;
            count = RadialMenuConfig.ExtensionCount;
        }
        else
        {
            return false;
        }

        int step = 360 / count;
        int raw = (int)Math.Floor((angDeg + 90.0 + step / 2.0) / step);
        index = ((raw % count) + count) % count;
        return true;
    }

   /// <summary>
   /// 顶层透明覆盖网格的 MouseMove——用数学计算确定鼠标所在扇区。
   /// 零缩放方案：Canvas 和 Overlay 都显式设为 _canvasSize 尺寸，
   /// 用 GetPosition(RingCanvas) 获取的坐标与 Path 绘制坐标系完全一致。
   /// </summary>
    private void Overlay_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (IsGestureMode) return;

        var pos = e.GetPosition(RingCanvas);
        if (RingCanvas.ActualWidth <= 0 || RingCanvas.ActualHeight <= 0) return;

        _cursorX = pos.X;
        _cursorY = pos.Y;
        UpdateHoloParallaxTarget(pos);

   // 子菜单打开时优先处理子项命中；未命中子项且仍处于子菜单区域/父扇区内保持展开
        if (_subMenuOpen && HandleOpenSubMenuPointer(pos)) return;

        if (!TryHitMainSlot(pos, out var ring, out var idx, out var dist))
        {
            ClearSectorHighlight();
            return;
        }

        SetHighlight(ring, idx, ring == RadialRing.Extension);

   // 悬停含子动作的父项：以该动作项为中心展开子项菜单
        if (_slotMap.TryGetValue((ring, idx), out var slot) && slot.SubActions.Count > 0)
        {
            OpenSubMenu(ring, idx, slot);
        }
    }

    private void Overlay_MouseLeave(object sender, WpfMouseEventArgs e)
    {
        if (!IsGestureMode)
        {
            CloseSubMenu();
            ClearSectorHighlight();
        }
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsGestureMode) return;
        if (e.ChangedButton != MouseButton.Left) return;

        var pos = e.GetPosition(RingCanvas);
   // hub 命中圆心必须与绘制圆心一致：全息风格（TiltedHolo）的盘面中心比画布中心下移了 4%，
   // 此前这里写死画布中心，点击 hub 关闭时上沿一小段区域点不中、下沿外面一点又被当成 hub。
        double cx = _ctx3D?.CenterX ?? (_canvasSize / 2);
        double cy = _ctx3D?.CenterY ?? (_canvasSize / 2);
        double dx = pos.X - cx, dy = pos.Y - cy;
        double dist = Math.Sqrt(dx * dx + dy * dy);

   // 点击 hub 区域 → 关闭（改为关闭窗口，下次重建，彻底杜绝分层窗口旧画面残影）
        if (dist <= _hubR)
        {
            CloseSubMenu();
            DismissToStandby();
            DismissRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

   // 子菜单打开：点击高亮子项触发其动作；点在父动作项中心则触发父动作本身；其余空白不误触
        if (_subMenuOpen)
        {
   // 网格面板模式鼠标点击按实际点击位置命中子项（穿过缝隙保留的高亮不应在点空白时误触发）；手势/旧模式沿用高亮项
            int clickedSub = _subWedgeMode ? HitSubItem(pos) : _hoveredSubIndex;
            if (clickedSub >= 0 && clickedSub < _subItems.Count)
            {
                FireSubAction(_subItems[clickedSub].Action);
            }
            else if (_subParentSlot?.Action is ActionBase parentAction &&
                     Distance(pos, _subCenterX, _subCenterY) <= _subItemSize * 0.55)
            {
                FireSubAction(parentAction);
            }
            return;
        }

   // 触发当前高亮动作
        if (_highlightedSector.HasValue)
            FireSlot(_highlightedSector.Value.Ring, _highlightedSector.Value.Index);
    }

   // ==================== 几何与内容渲染 ====================

    private static Point GetSectorCenter(double cx, double cy, double rIn, double rOut, double aStart, double aEnd)
    {
        double midAngle = (aStart + aEnd) / 2.0;
        double midR = (rIn + rOut) / 2.0;
        return new Point(cx + Math.Cos(midAngle) * midR, cy + Math.Sin(midAngle) * midR);
    }

    private void RenderSlotContent(RadialSlotData slot, RadialRing ring, int index,
                                   double innerR, double outerR, double cx, double cy,
                                   double aStart, double aEnd)
    {
        var action = slot.Action;
        if (action is null) return;

        var center = GetSectorCenter(cx, cy, innerR, outerR, aStart, aEnd);
        var showLabel = _showLabels && !(_hideLabelIfIcon && HasIcon(action));

   // 默认与设置页轮盘预览一致——图标在内侧、文字在扇区外层较宽处，沿切线排列并自适应字号
        if (_cfg?.OuterTextLayout ?? true)
        {
            RenderSlotContentOuterLayout(action, ring, index, innerR, outerR, aStart, aEnd, center, showLabel, slot.SubActions?.Count ?? 0);
            return;
        }

        double iconSize = Math.Max(20, _ringSize * 0.05);   // 图标稍小一点
        bool hasIcon = ActionIconConverter.ConvertStatic(action) is not null;
        var iconVisual = AddSlotIconElement(action, center, iconSize, hasIcon, out var iconScale, out double iconSpan);
        _slotIconScales[(ring, index)] = iconScale;
        TrackSlotContent(ring, index, iconVisual);

        if (slot.SubActions is { Count: > 0 } subs)
        {
            var badge = Radial3DWheelRenderer.AddSubActionBadge(ContentCanvas, center.X, center.Y, iconSpan, subs.Count, _ringSize / 420.0, zIndex: 1);
            if (badge is not null)
            {
                _mainSubBadges.Add(badge);
                TrackSlotContent(ring, index, badge);
            }
        }

        if (showLabel)
        {
   // ★ 计算扇形在标签位置的可用宽度（弦长 × 0.75 留边距）
            double midR = (innerR + outerR) / 2.0;
            double angleStepRad = (aEnd - aStart);
            double availW = 2.0 * midR * Math.Sin(angleStepRad / 2.0) * 0.72;

            double baseFontSize = Math.Max(8, _ringSize * 0.021);
            var label = new TextBlock
            {
                Text = action.Name,
                FontSize = baseFontSize,
                Foreground = _themedLabelBrush,
                FontFamily = new FontFamily(_theme.FontFamily),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false
            };
   // ★ 自动缩放：测量文本宽度，超宽则缩小字号直到适合
            label.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            if (label.DesiredSize.Width > availW && baseFontSize > 6)
            {
                double scale = availW / label.DesiredSize.Width;
                label.FontSize = Math.Max(6, baseFontSize * scale);
                label.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            }
            label.MaxWidth = availW;
            double labelW = label.DesiredSize.Width;
            Canvas.SetLeft(label, center.X - labelW / 2);
            Canvas.SetTop(label, center.Y + iconSpan / 2 + 3);
            AddSlotLabel(ring, index, label);
        }
    }

   /// <summary>
   /// 创建并挂载槽位图标（有图标时按 UniformIconTile 加统一圆角底座）或无图标首字母徽章；
   /// 统一放入 ContentCanvas（窗口 Z=6，位于扇区与中心指示线之上），并挂好中心缩放变换供悬停微放大。
   /// </summary>
    private FrameworkElement AddSlotIconElement(
        ActionBase action, Point iconCenter, double iconSize, bool hasIcon,
        out ScaleTransform scale, out double hostSpan)
    {
        FrameworkElement visual;
        double hostSize = iconSize;
        if (hasIcon)
        {
            bool useTile = _cfg?.UniformIconTile == true;
            double pad = useTile ? Math.Max(3.0, iconSize * 0.16) : 0.0;
            hostSize = iconSize + pad * 2.0;
            hostSpan = hostSize;
            var host = new Grid { Width = hostSize, Height = hostSize, IsHitTestVisible = false };
            if (useTile)
            {
                host.Children.Add(new Border
                {
                    Width = hostSize,
                    Height = hostSize,
                    CornerRadius = new CornerRadius(hostSize * 0.28),
                    Background = _iconTileFillBrush,
                    BorderBrush = _iconTileBorderBrush,
                    BorderThickness = new Thickness(0.8),
                    IsHitTestVisible = false
                });
            }
            host.Children.Add(new Image
            {
                Source = ActionIconConverter.ConvertStatic(action),
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            });
            visual = host;
        }
        else
        {
            hostSpan = hostSize;
            visual = new Border
            {
                Background = _themedBadgeBrush,
                CornerRadius = new CornerRadius(iconSize / 2),
                Width = iconSize,
                Height = iconSize,
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = FirstCharConverter.GetFirstChar(action.Name),
                    Foreground = _themedBadgeTextBrush,
                    FontSize = Math.Max(10, iconSize * 0.5),
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                }
            };
        }

        Canvas.SetLeft(visual, iconCenter.X - hostSize / 2);
        Canvas.SetTop(visual, iconCenter.Y - hostSize / 2);
        scale = new ScaleTransform(1.0, 1.0);
        visual.RenderTransformOrigin = new Point(0.5, 0.5);
        visual.RenderTransform = scale;
        ContentCanvas.Children.Add(visual);
        return visual;
    }

    private void AddSlotLabel(RadialRing ring, int index, TextBlock label)
    {
        ContentCanvas.Children.Add(label);
        TrackSlotContent(ring, index, label);
        if (!_labelTexts.TryGetValue((ring, index), out var list))
        {
            list = new List<TextBlock>();
            _labelTexts[(ring, index)] = list;
        }
        list.Add(label);
    }

    private void TrackSlotContent(RadialRing ring, int index, UIElement element)
    {
        if (!_slotContentElements.TryGetValue((ring, index), out var list))
        {
            list = new List<UIElement>();
            _slotContentElements[(ring, index)] = list;
        }
        list.Add(element);
    }

   /// <summary>
   /// 外层文字布局（/ 137）：与「分组与动作管理」左侧轮盘预览一致。
   /// 图标在内侧、文字放在扇区外层较宽处，沿扇区切线方向排列，二者沿径向叠放并居中于扇区。
   /// ★ 不再自适应缩小字号——使用固定的清晰字号（按圈宽取 9~10.5px），
   ///   超出扇区可用宽度直接用省略号截断；并用 Ideal + Grayscale 渲染旋转文字，避免小字号被缩成糊字。
   /// </summary>
    private void RenderSlotContentOuterLayout(ActionBase action, RadialRing ring, int index,
        double innerR, double outerR, double aStart, double aEnd, Point center, bool showLabel, int subCount)
    {
        double ringW = Math.Max(12, outerR - innerR);
        double startDeg = aStart * 180.0 / Math.PI;
        double endDeg = aEnd * 180.0 / Math.PI;
        double midDeg = (startDeg + endDeg) * 0.5;
        double spanDeg = Math.Max(1.0, endDeg - startDeg);
        int slotCount = Math.Max(1, (int)Math.Round(360.0 / spanDeg));
        double midAngleRad = midDeg * Math.PI / 180.0;
        double ux = Math.Cos(midAngleRad), uy = Math.Sin(midAngleRad);

        double iconSize = Math.Clamp(ringW * 0.50, 14, 24);
        var iconSource = ActionIconConverter.ConvertStatic(action);
        bool hasIcon = iconSource is not null;

        TextBlock? label = null;
        double textLine = 0, labelBoxW = 0;
        if (showLabel)
        {
            double midR = (innerR + outerR) * 0.5;
            double chord = slotCount > 1
                ? 2.0 * midR * Math.Sin(Math.PI / slotCount)
                : ringW * 2.0;
            double availW = Math.Clamp(chord * 0.92, 18, 120);
   // 固定字号（不再按文字长度等比缩小）：比旧上限略收一点，保证 24 格/小字号时仍清晰
            double fontSize = Math.Clamp(ringW * 0.20, 8.5, 10.0);

            label = new TextBlock
            {
                Text = action.Name,
                FontSize = fontSize,
                Foreground = _themedLabelBrush,
                FontFamily = new FontFamily(_theme.FontFamily),
                FontWeight = FontWeights.Normal,
                IsHitTestVisible = false,
   // 旋转文字在 Display（竖排 hinting）下边缘易发虚；用 Ideal 平滑轮廓 + 灰度抗锯齿更清晰
   // （AllowsTransparency=True 的分层窗口本身无法使用 ClearType，灰度 AA 是实际最优）
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Width = availW
            };
            TextOptions.SetTextFormattingMode(label, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(label, TextRenderingMode.Grayscale);
            labelBoxW = availW;
            textLine = fontSize * 1.45;
        }

   // 开启盘缘外全名铭牌后，16/24 格密圈不再画 8.5px 旋转截断小字，交给铭牌显示全名
        if (showLabel && (_cfg?.ShowFullNameHint ?? false) && slotCount >= 16)
        {
            showLabel = false;
            label = null;
            textLine = 0;
        }

        double iconGap = hasIcon && (_cfg?.UniformIconTile ?? false) ? 4.0 : 2.0;
   // 图标底座占位 span 预先按 iconSize 计算（与 AddSlotIconElement 的 hostSpan 公式一致）
        double iconSpan = hasIcon && (_cfg?.UniformIconTile ?? false)
            ? iconSize + 2.0 * Math.Max(3.0, iconSize * 0.16)
            : iconSize;
        double stackH = showLabel ? iconSpan + iconGap + textLine : iconSpan;
        var iconCenter = new Point(
            center.X + ux * (-stackH / 2 + iconSpan / 2),
            center.Y + uy * (-stackH / 2 + iconSpan / 2));

        var iconVisual = AddSlotIconElement(action, iconCenter, iconSize, hasIcon, out var iconScale, out double hostSpan);
        _slotIconScales[(ring, index)] = iconScale;
        TrackSlotContent(ring, index, iconVisual);

        if (subCount > 0)
        {
            var badge = Radial3DWheelRenderer.AddSubActionBadge(ContentCanvas, iconCenter.X, iconCenter.Y, hostSpan, subCount, _ringSize / 420.0, zIndex: 1);
            if (badge is not null)
            {
                _mainSubBadges.Add(badge);
                TrackSlotContent(ring, index, badge);
            }
        }

        if (label is null) return;

        var labelCenter = new Point(
            center.X + ux * (-stackH / 2 + iconSpan + iconGap + textLine / 2),
            center.Y + uy * (-stackH / 2 + iconSpan + iconGap + textLine / 2));

   // 切线方向旋转，并在底部扇区翻转 180° 保持文字正向可读
        double rotateDeg = midDeg + 90.0;
        double norm = rotateDeg % 360.0;
        if (norm > 180.0) norm -= 360.0;
        if (norm > 90.0) norm -= 180.0;
        rotateDeg = norm;

        label.Measure(new WpfSize(labelBoxW, double.PositiveInfinity));
        double labelH = label.DesiredSize.Height;
        Canvas.SetLeft(label, labelCenter.X - labelBoxW / 2);
        Canvas.SetTop(label, labelCenter.Y - labelH / 2);
        label.RenderTransformOrigin = new Point(0.5, 0.5);
        label.RenderTransform = new RotateTransform(rotateDeg);
        AddSlotLabel(ring, index, label);
    }

   // ==================== 子动作菜单（/ 133） ====================

    private static double Distance(Point p, double x, double y)
    {
        double dx = p.X - x, dy = p.Y - y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private Point GetSlotCenter(RadialRing ring, int index)
    {
        double inner, outer;
        int count;
        switch (ring)
        {
            case RadialRing.Inner:
                inner = _hubR; outer = _innerOuterR; count = RadialMenuConfig.InnerCount; break;
            case RadialRing.Outer:
                inner = _innerOuterR; outer = _outerOuterR; count = _cfg?.EffectiveOuterCount ?? RadialMenuConfig.OuterCount; break;
            case RadialRing.Third:
                inner = _outerOuterR; outer = _thirdOuterR; count = _cfg?.EffectiveThirdCount ?? RadialMenuConfig.ThirdCount; break;
            default:
                inner = _thirdOuterR; outer = _extOuterR; count = RadialMenuConfig.ExtensionCount; break;
        }

        if (count <= 0) count = 8;
        double step = 360.0 / count;
        double midDeg = -90 + index * step;
        double midRad = midDeg * Math.PI / 180.0;
        double midR = (inner + outer) / 2.0;

        if (_ctx3D is { Style: Radial3DStyle.TiltedHolo } holoCtx)
        {
            double u = Math.Cos(midRad) * midR;
            double v = Math.Sin(midRad) * midR;
            var proj = holoCtx.HoloCamera.Project(u, v, 12.0 * (_ringSize / 420.0));
            return TransformHoloPoint(new Point(proj.X, proj.Y));
        }

        double cx = _ctx3D?.CenterX ?? (_canvasSize / 2);
        double cy = _ctx3D?.CenterY ?? (_canvasSize / 2);
        return new Point(cx + Math.Cos(midRad) * midR, cy + Math.Sin(midRad) * midR);
    }

   /// <summary>
   /// 去掉固定 150ms 缓冲等待（为旧「复用窗口」防子项残影加的，会造成呼出瞬间
   /// 悬停含子动作扇区无响应/轻微停顿）。清理重建后残影已由「常驻离屏待机 + 收起清空画面」保证；
   /// 仅手势模式保留「边缘移指针完成 + 指针确实移动过」两个即时条件，防止夹紧位移瞬间误展开。
   /// </summary>
    private bool CanOpenSubMenu()
    {
        if (IsGestureMode)
        {
            if (_pointerCenterPending) return false;
            if (!_subMenuPointerMoved) return false;
        }
        return true;
    }

   /// <summary>
   /// 手势模式下指针相对轮盘中心（已按按下点原点换算）移动超过 6px 才视为用户主动悬停。
   /// 基准用轮盘中心而非「首次收到的指针位置」：快速拖到含子动作的扇区并停住时也能立即展开子菜单，
   /// 不会因为首帧基准恰好落点处而被误判为“尚未移动”再等一次抖动。
   /// </summary>
    private void TrackSubMenuPointer(double x, double y)
    {
        if (!IsGestureMode || _subMenuPointerMoved) return;
        if (Math.Abs(x - _subMenuBaseX) > 6.0 || Math.Abs(y - _subMenuBaseY) > 6.0)
        {
            _subMenuPointerMoved = true;
        }
    }

    private void OpenSubMenu(RadialRing ring, int index, RadialSlotData slot)
    {
        if (slot.SubActions is null || slot.SubActions.Count == 0) return;
        if (!CanOpenSubMenu()) return;
        if (_subMenuOpen && _subParent == (ring, index)) return;

        CloseSubMenu();

        _subParent = (ring, index);
        _subParentSlot = slot;
        var center = GetSlotCenter(ring, index);
        _subCenterX = center.X;
        _subCenterY = center.Y;
        _subRadius = Math.Max(_ringSize * 0.15, 66);
        _subItemSize = Math.Max(_ringSize * 0.10, 46);
        _subOuterR = _subRadius + _subItemSize * 0.72;

        int m = Math.Min(slot.SubActions.Count, RadialMenuConfig.MaxSubActions);

   // ---- 3D 动作子项立体展示（A 圆柱机械键簇 / C 金属托盘方圆键柱 / B 空中 3D 晶体弧翼）----
        if (_ctx3D is not null && _ctx3D.Style != Radial3DStyle.Flat)
        {
   // 父槽位进入 Docked 锁定态（A 下沉基座 / C 橙灯预压 / B 拔高发光）
            Radial3DWheelRenderer.ApplySectorState(_ctx3D, ring, index, Sector3DState.Docked, animate: true);

            var subList = new List<(ActionBase Action, UIElement? IconElement)>(m);
            var actionsOnly = new List<ActionBase>(m);
            for (int i = 0; i < m; i++)
            {
                var act = slot.SubActions[i];
                actionsOnly.Add(act);
                var iconSrc = ActionIconConverter.ConvertStatic(act);
                UIElement? icEl = iconSrc is not null
                    ? new Image { Source = iconSrc, Stretch = Stretch.Uniform, IsHitTestVisible = false }
                    : null;
                subList.Add((act, icEl));
            }

   // 方向 B 空中晶体弧翼略微外扩 10%，保证透视下每颗晶体片之间清爽透气
            double subR = _ctx3D.Style == Radial3DStyle.TiltedHolo ? _subRadius * 1.12 : _subRadius;
   // 子簇锚点固定外扩（原 FocusSubMenu3D 开关已移除）：保持区、虚线起点、中心点击父动作与子簇渲染统一用 subAnchor
            Point subAnchor = Compute3DSubAnchor(
                center, new Point(_ctx3D.CenterX, _ctx3D.CenterY),
                _ringSize, _ctx3D.Style);
            _subCenterX = subAnchor.X;
            _subCenterY = subAnchor.Y;
            _subCtx3D = Radial3DSubMenuRenderer.RenderSubMenu(RingCanvas, _ctx3D, subAnchor, subR, _subItemSize, subList);
            _subItems.Clear();
            for (int i = 0; i < _subCtx3D.Items.Count; i++)
            {
                var it3 = _subCtx3D.Items[i];
                _subItems.Add(new SubItemVisual
                {
                    Action = actionsOnly[i],
                    Badge = it3.CapBody,
                    X = it3.ScreenCenter.X,
                    Y = it3.ScreenCenter.Y
                });
            }

            _subMenuOpen = true;
            _hoveredSubIndex = -1;
            Set3DSubMenuFocus(true);
            if ((_cfg?.FullName3DPill ?? false) && slot.Action is not null)
                ShowHubHint(slot.Action);
            else
                HideHubHint();
            return;
        }

        _subCtx3D = null;

   // ---- 经典平面（Flat）子菜单渲染：固定为与主盘同圆心的扇环绽放（父扇区外缘处展开 + 非父扇区压暗）----
        Build2DSubWedgeMenu(slot, m, center);
    }

   /// <summary>
   /// 2D 子动作「同心扇环绽放」子菜单：与主盘共用同一圆心、同一 RadialSectorGeometry 圆角扇环、同一块径向渐变材质，
   /// 在**父扇区自身外缘之外**（内圈父项即紧贴内圈外侧、覆盖外层圈位置；外圈/第三圈父项即在主盘外缘外侧）沿父扇区中轴
   /// 展开一圈（1~4 项）或两圈（5~7 项：内圈少、外圈多）小扇片；同时压暗非父扇区聚焦（与 3D 子菜单一致）。
   /// 子扇片之间由同半径行无缝铺满，整个扇环托盘都是保持区，穿过片间细缝保留高亮不闪断。
   /// </summary>
    private void Build2DSubWedgeMenu(RadialSlotData slot, int m, Point parentCenter)
    {
        _subWedgeMode = true;
        _subCenterX = parentCenter.X;
        _subCenterY = parentCenter.Y;
        _subWedgeCells.Clear();

        double midAngleDeg = Math.Atan2(parentCenter.Y - _centerY, parentCenter.X - _centerX) * 180.0 / Math.PI;
        _subWMidAngleDeg = midAngleDeg;

   // 托盘锚定在父动作所在圈层的外缘之外：内圈父项就在内圈外沿（近处）展开，不再被搬到整盘最外圈外
        double parentOuterR = slot.Ring switch
        {
            RadialRing.Inner => _innerOuterR,
            RadialRing.Outer => _outerOuterR,
            RadialRing.Third => _thirdOuterR,
            RadialRing.Extension => _extOuterR,
            _ => _drawOuterR
        };
        Compute2DSubWedgeLayout(_ringSize, parentOuterR, m,
            out double rIn, out double rOut, out double totalSpanDeg, out int outerCount, out int innerCount);
        _subWIn = rIn;
        _subWOut = rOut;
        _subWTotalSpanDeg = totalSpanDeg;

        _subItemSize = (rOut - rIn) * 0.5;
        _subRadius = (rIn + rOut) * 0.5;
        _subOuterR = rOut + 14;

        double sc = _ringSize / 420.0;
        double sectorGap = Math.Max(1.6, _theme.SectorGap * sc * 0.75);
        double cornerR = Math.Clamp(_theme.CornerRadius * sc, 3.0, 5.5);

        _subHost = new Canvas
        {
            Width = _canvasSize,
            Height = _canvasSize,
            IsHitTestVisible = false
        };
        Panel.SetZIndex(_subHost, 10);

   // 同圆心扇环托底盘：外轮廓与主盘外圈严格同心平行
        var backdrop = new System.Windows.Shapes.Path
        {
            Data = RadialSectorGeometry.Create(
                _centerX, _centerY,
                midAngleDeg - totalSpanDeg / 2 - 0.6, midAngleDeg + totalSpanDeg / 2 + 0.6,
                rIn - 2.5, rOut + 3.0, "Original", 0, cornerR + 2.5),
            Fill = RadialWheelDecorations.HexBrush(_theme.WheelBackground, 0.98),
            Stroke = RadialWheelDecorations.HexBrush(_theme.Accent, 0.42),
            StrokeThickness = 1,
            Effect = _sectorShadow,
            IsHitTestVisible = false
        };
        _subHost.Children.Add(backdrop);
        _subDecor.Add(backdrop);

   // 组织扇片行：单圈一行；双圈时先排外圈（outerCount 片）再排内圈（innerCount 片），每行内按从左到右（角度递增）顺序
        double rowGap = Math.Max(3.0, _ringSize * 0.007);
        double innerThick = innerCount > 0 ? (rOut - rIn - rowGap) * 0.5 : 0;
        var rowsSpec = new List<(int Count, double R0, double R1, int StartIdx)>();
        if (innerCount > 0)
        {
            rowsSpec.Add((outerCount, rIn + innerThick + rowGap, rOut, 0));
            rowsSpec.Add((innerCount, rIn, rIn + innerThick, outerCount));
        }
        else
        {
            rowsSpec.Add((outerCount, rIn, rOut, 0));
        }

        foreach (var row in rowsSpec)
        {
            double rowStepDeg = totalSpanDeg / row.Count;
            for (int k = 0; k < row.Count; k++)
            {
                int idx = row.StartIdx + k;
                if (idx >= m) break;
                var action = slot.SubActions[idx];
                double a0 = midAngleDeg - totalSpanDeg / 2 + k * rowStepDeg;
                double a1 = a0 + rowStepDeg;
                double r0 = row.R0, r1 = row.R1;

                var wedgePath = new System.Windows.Shapes.Path
                {
                    Data = RadialSectorGeometry.Create(_centerX, _centerY, a0, a1, r0, r1, "Original", sectorGap, cornerR),
                    Fill = _sectorFill,
                    Stroke = _themedBorderBrush,
                    StrokeThickness = _themedStrokeW,
                    IsHitTestVisible = false
                };
                _subHost.Children.Add(wedgePath);

                double midA = (a0 + a1) * 0.5 * Math.PI / 180.0;
                double midR = (r0 + r1) * 0.5;
                double x = _centerX + Math.Cos(midA) * midR;
                double y = _centerY + Math.Sin(midA) * midR;
                double iconSize = Math.Clamp((r1 - r0) * 0.50, 12.0, 22.0);

                var iconSource = ActionIconConverter.ConvertStatic(action);
                FrameworkElement iconNode;
                if (iconSource is not null)
                {
                    iconNode = new Image { Source = iconSource, Width = iconSize, Height = iconSize, Stretch = Stretch.Uniform, IsHitTestVisible = false };
                }
                else
                {
                    iconNode = new Border
                    {
                        Width = iconSize * 0.92,
                        Height = iconSize * 0.92,
                        CornerRadius = new CornerRadius(iconSize),
                        Background = _themedBadgeBrush,
                        IsHitTestVisible = false,
                        Child = new TextBlock
                        {
                            Text = FirstCharConverter.GetFirstChar(action.Name),
                            Foreground = _themedBadgeTextBrush,
                            FontSize = Math.Max(9, iconSize * 0.5),
                            FontWeight = FontWeights.Bold,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            IsHitTestVisible = false
                        }
                    };
                }
                double nodeSize = iconNode.Width;
                Canvas.SetLeft(iconNode, x - nodeSize / 2);
                Canvas.SetTop(iconNode, y - nodeSize / 2);
                _subHost.Children.Add(iconNode);
                _subDecor.Add(iconNode);

                _subWedgeCells.Add((r0, r1, a0 - midAngleDeg, a1 - midAngleDeg));
                _subItems.Add(new SubItemVisual
                {
                    Action = action,
                    WedgePath = wedgePath,
                    X = x,
                    Y = y
                });
            }
        }

        ContentCanvas.Children.Add(_subHost);
        if (_cfg?.WheelAnimationsEnabled == true)
        {
   // 从主盘圆心轻微向外舒展 + 淡入，像从主盘长出来的一圈扇叶
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var st = new ScaleTransform(0.94, 0.94, _centerX, _centerY);
            _subHost.RenderTransform = st;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(105)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(105)) { EasingFunction = ease });
            _subHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(90)) { EasingFunction = ease });
        }

        _subMenuOpen = true;
        _hoveredSubIndex = -1;
        SetMainSubBadgesVisible(false);
        Set2DSubMenuFocus(true);
    }

    private void SetSubButtonContent(Border badge, ActionBase action, double iconSize, double badgeFont)
    {
        var iconSource = ActionIconConverter.ConvertStatic(action);
        if (iconSource is not null)
        {
            badge.Child = new Image { Source = iconSource, Width = iconSize, Height = iconSize, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }
        else
        {
            badge.Child = new TextBlock
            {
                Text = FirstCharConverter.GetFirstChar(action.Name),
                Foreground = _themedBadgeTextBrush,
                FontSize = badgeFont,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
        }
    }

   /// <summary>
   /// 2D 同心扇环绽放几何：返回内半径 rIn、外半径 rOut、总张角 totalSpanDeg、外圈片数 outerCount、内圈片数 innerCount。
   /// rIn = 父扇区所在圈层外半径 parentOuterR + 呼吸缝（内圈父项即在父扇区正外侧展开，不再跳到整盘最外圈之外）；
   /// ≤4 项单圈；5~7 项双圈（外圈 3/3/4，内圈 2/3/3），外圈角步长按目标弧宽约 39px（0.082s）计算，总张角紧凑集中。
   /// </summary>
    internal static void Compute2DSubWedgeLayout(
        double ringSize, double parentOuterR, int count,
        out double rIn, out double rOut, out double totalSpanDeg,
        out int outerCount, out int innerCount)
    {
        int m = Math.Max(1, Math.Min(RadialMenuConfig.MaxSubActions, count));
        double rimGap = Math.Max(8.0, ringSize * 0.02);
        rIn = parentOuterR + rimGap;

        double bandW;
        if (m <= 4)
        {
            outerCount = m;
            innerCount = 0;
            bandW = Math.Clamp(ringSize * 0.095, 38.0, 60.0);
        }
        else
        {
            outerCount = (m + 1) / 2;
            innerCount = m - outerCount;
            bandW = Math.Clamp(ringSize * 0.145, 58.0, 92.0);
        }
        rOut = rIn + bandW;

        double rRef = innerCount > 0 ? (rIn + bandW * 0.75) : ((rIn + rOut) * 0.5);
        double targetW = Math.Clamp(ringSize * 0.082, 32.0, 48.0);
        double stepRad = targetW / rRef;
        totalSpanDeg = outerCount * stepRad * 180.0 / Math.PI;
    }

    private double RelativeAngleFromMid(Point pos)
    {
        double a = Math.Atan2(pos.Y - _centerY, pos.X - _centerX) * 180.0 / Math.PI;
        double d = (a - _subWMidAngleDeg) % 360.0;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }

   /// <summary>
   /// 计算 3D 子键簇锚点：始终沿父槽位相对主盘圆心的外法线外推（机械/键帽 0.14×RingSize，全息 0.10×RingSize），
   /// 让出主盘外圈可视区并尽量露出父键边缘；保持朝主盘圆心的 ±45° 退出缺口不变（原 FocusSubMenu3D 开关已移除，行为固定启用）。
   /// </summary>
    internal static Point Compute3DSubAnchor(
        Point parentCenter, Point wheelCenter, double ringSize, Radial3DStyle style)
    {
        double dx = parentCenter.X - wheelCenter.X, dy = parentCenter.Y - wheelCenter.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1.0) return parentCenter;
        double shift = ringSize * (style == Radial3DStyle.TiltedHolo ? 0.10 : 0.14);
        return new Point(parentCenter.X + dx / len * shift, parentCenter.Y + dy / len * shift);
    }

    /// <summary>
    /// 2D 子菜单展开期间压暗非父扇区：整盘覆盖一层「挖空父扇区」的半透明压暗遮罩（压暗底盘/扇区填充/空槽/描边），
    /// 同时把各槽位的图标、底座、文字、角标淡压到 0.42；不再改扇区 Path 自身 Opacity——否则 DiscBase 主题下
    /// 扇区路径变透明会透出同色亮底盘，空槽暗凹坑反而被亮底盘混亮。收起子菜单或重建时恢复全亮。
    /// </summary>
    private void Set2DSubMenuFocus(bool focused)
    {
        if (_ctx3D is not null) return;
        bool animate = _cfg?.WheelAnimationsEnabled ?? true;
        foreach (var kv in _slotContentElements)
        {
            bool isParent = _subParent == kv.Key;
            double target = (focused && !isParent) ? 0.42 : 1.0;
            foreach (var el in kv.Value)
                ApplyElementOpacity(el, target, animate);
        }

        if (focused)
        {
            Remove2DFocusScrimImmediate();
            Build2DFocusScrim(animate);
        }
        else
        {
            FadeOut2DFocusScrim(animate);
        }
    }

    private void Build2DFocusScrim(bool animate)
    {
        // 整盘圆形区域减去父扇区几何：父扇区保持全亮，其余所有扇区/空槽/底盘统一压暗
        Geometry disc = new EllipseGeometry(new Point(_centerX, _centerY), _drawOuterR + 2.0, _drawOuterR + 2.0);
        Geometry geometry = disc;
        if (_subParent is { } parent
            && _sectorPaths.TryGetValue(parent, out var parentPath)
            && parentPath.Data is not null)
        {
            geometry = Geometry.Combine(disc, parentPath.Data, GeometryCombineMode.Exclude, null);
        }
        geometry.Freeze();

        var fill = new SolidColorBrush(WpfColor.FromArgb(0x66, 0x00, 0x00, 0x00));
        fill.Freeze();
        var scrim = new Path
        {
            Data = geometry,
            Fill = fill,
            IsHitTestVisible = false,
            Opacity = animate ? 0.0 : 1.0
        };
        // 位于扇区层（1/2）与悬停覆盖层（6）之间：不盖父扇区悬停高亮，又盖住底盘/空槽/扇区填充
        Panel.SetZIndex(scrim, 5);
        RingCanvas.Children.Add(scrim);
        _focusScrim = scrim;
        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            scrim.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
        }
    }

    private void FadeOut2DFocusScrim(bool animate)
    {
        var scrim = _focusScrim;
        if (scrim is null) return;
        if (!animate)
        {
            Remove2DFocusScrimImmediate();
            return;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (scrim.Parent is Panel panel) panel.Children.Remove(scrim);
            if (ReferenceEquals(_focusScrim, scrim)) _focusScrim = null;
        };
        scrim.BeginAnimation(OpacityProperty, fade);
    }

    private void Remove2DFocusScrimImmediate()
    {
        if (_focusScrim is not null)
        {
            if (_focusScrim.Parent is Panel panel) panel.Children.Remove(_focusScrim);
            _focusScrim = null;
        }
    }

   /// <summary>
   /// 子菜单展开期间压暗非父扇区（直接整体调扇区宿主与全息叠层的 Opacity，不改 Fill/Stroke 状态机，零冲突），
   /// 收起子菜单或重建时恢复全亮。
   /// </summary>
    private void Set3DSubMenuFocus(bool focused)
    {
        if (_ctx3D is null) return;
        bool animate = _cfg?.WheelAnimationsEnabled ?? true;
        foreach (var kv in _ctx3D.Sectors)
        {
            bool isParent = _subParent == kv.Key;
            double targetOpacity = (focused && !isParent) ? 0.42 : 1.0;
            ApplyElementOpacity(kv.Value.HostContainer, targetOpacity, animate);
            if (kv.Value.OverlayContent is not null)
                ApplyElementOpacity(kv.Value.OverlayContent, targetOpacity, animate);
        }
    }

    private static void ApplyElementOpacity(UIElement? el, double target, bool animate)
    {
        if (el is null) return;
        if (!animate)
        {
            el.BeginAnimation(OpacityProperty, null);
            el.Opacity = target;
            return;
        }
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(110))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private int HitSubItem(Point pos)
    {
        if (!_subMenuOpen) return -1;
        if (_subWedgeMode)
        {
            double dx = pos.X - _centerX, dy = pos.Y - _centerY;
            double r = Math.Sqrt(dx * dx + dy * dy);
            double rel = RelativeAngleFromMid(pos);
            for (int i = 0; i < _subWedgeCells.Count && i < _subItems.Count; i++)
            {
                var c = _subWedgeCells[i];
                if (r >= c.R0 && r <= c.R1 && rel >= c.Rel0 && rel <= c.Rel1) return i;
            }
            return -1;
        }
        double hitR = _subItemSize * 0.62;
        for (int i = 0; i < _subItems.Count; i++)
        {
            var it = _subItems[i];
            if (Distance(pos, it.X, it.Y) <= hitR) return i;
        }

        return -1;
    }

    /// <summary>
    /// 3D 盘面名称是否可能不完整：按估算文字宽度判断盘面标签是否会被省略号截断
    /// （中文按 1 字宽、ASCII 按 0.56 字宽估算，略保守以确保长名称能弹出浮签）。
    /// </summary>
    private bool ShouldShow3DNameTip(RadialRing ring, ActionBase action)
    {
        if (_ctx3D is null || string.IsNullOrEmpty(action.Name)) return false;
        double sc = _ringSize / 420.0;
        double fontSize = Math.Clamp((ring == RadialRing.Third ? 9.5 : (ring == RadialRing.Inner ? 10.5 : 9.5)) * sc, 8.0, 12.0);
        double maxBox = (ring == RadialRing.Inner ? 58.0 : (ring == RadialRing.Outer ? 48.0 : 44.0)) * sc;
        double estimated = 0;
        foreach (char c in action.Name)
            estimated += c > 0x7F ? fontSize : fontSize * 0.56;
        return estimated > maxBox * 0.94;
    }

    private void SetSubHover(int index)
    {
        if (_hoveredSubIndex == index) return;

   // 3D 子项高亮切换（含外沿立体铭牌 + 悬停上浮/预压/法线拔高）
        if (_subCtx3D is not null && _subParentSlot is not null)
        {
            _hoveredSubIndex = index;
            var acts = new List<ActionBase>(_subItems.Count);
            for (int i = 0; i < _subItems.Count; i++) acts.Add(_subItems[i].Action);
            Radial3DSubMenuRenderer.ApplySubHover(_subCtx3D, index, acts);
   // 3D 子项悬停时由子渲染器在外沿显示立体铭牌（隐藏盘下父项铭牌避免重复）；
   // 未指向具体子项且在聚焦模式开启时，在盘下铭牌显示父动作全名
            if (index < 0 && (_cfg?.FullName3DPill ?? false) && _subParentSlot.Action is { } parentAct)
                ShowHubHint(parentAct);
            else
                HideHubHint();
            return;
        }

        bool wedgeSub = _subWedgeMode;
        if (_hoveredSubIndex >= 0 && _hoveredSubIndex < _subItems.Count)
        {
            var prev = _subItems[_hoveredSubIndex];
            if (wedgeSub)
            {
                if (prev.WedgePath is not null)
                {
                    prev.WedgePath.Fill = _sectorFill;
                    prev.WedgePath.Stroke = _themedBorderBrush;
                    prev.WedgePath.StrokeThickness = _themedStrokeW;
                    prev.WedgePath.Effect = null;
                }
            }
            else if (prev.Badge is { } pb)
            {
                pb.BorderBrush = RadialWheelDecorations.HexBrush(_theme.Accent, 0.95);
                pb.BorderThickness = new Thickness(2.2);
                pb.Background = RadialWheelDecorations.HexBrush(_theme.WheelBackground, 1.0);
                pb.Effect = _hubGlow ?? _sectorHoverShadow ?? _sectorShadow;
            }
        }

        _hoveredSubIndex = index;
        if (index >= 0 && index < _subItems.Count)
        {
            var cur = _subItems[index];
            if (wedgeSub)
            {
                if (cur.WedgePath is not null)
                {
                    cur.WedgePath.Fill = _sectorHoverFill;
                    cur.WedgePath.Stroke = _sectorHoverStroke;
                    cur.WedgePath.StrokeThickness = _themedHoverStrokeW;
                    cur.WedgePath.Effect = _sectorHoverShadow;
                }
            }
            else if (cur.Badge is { } cb)
            {
                cb.BorderBrush = RadialWheelDecorations.HexBrush(_theme.WheelHighlightText, 1.0);
                cb.BorderThickness = new Thickness(3.0);
                cb.Background = _sectorHoverStroke;
                cb.Effect = _sectorHoverShadow ?? _hubGlow ?? _sectorShadow;
            }
            ShowHubHint(cur.Action);
        }
        else if (_subMenuOpen)
        {
            if (wedgeSub && _subParentSlot?.Action is { } parentAct && (_cfg?.ShowFullNameHint ?? false))
                ShowHubHint(parentAct);
            else
                HideHubHint();
        }
    }

    private void SetMainSubBadgesVisible(bool visible)
    {
        var vis = visible ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in _mainSubBadges) b.Visibility = vis;
    }

   /// <summary>
   /// 子菜单指针移动公共处理（鼠标模式与手势模式共用，非网格模式与旧逻辑完全等价）：
   /// 返回 true 表示指针已被子菜单消化；返回 false 表示子菜单已关闭，调用方继续主扇区命中。
   /// </summary>
    private bool HandleOpenSubMenuPointer(Point pos)
    {
        if (!_subMenuOpen) return false;
        int subHit = HitSubItem(pos);
        if (subHit >= 0)
        {
            SetSubHover(subHit);
            DrawSubIndicatorLine();
            return true;
        }

   // 扇环托盘内部（含片间细缝微容差）：穿过分隔细缝时保留当前高亮子扇片与提示，不闪断
        if (_subWedgeMode && IsInSubWedgeZone(pos, 2.0, 0.4))
        {
            DrawSubIndicatorLine();
            return true;
        }

        SetSubHover(-1);
        if (IsInSubHoldZone(pos))
        {
            DrawSubIndicatorLine();
            return true;
        }

        if (TryHitMainSlot(pos, out var pr, out var pi, out _)
            && _subParent is { } parent && pr == parent.Ring && pi == parent.Index)
        {
            DrawSubIndicatorLine();
            return true;
        }

        CloseSubMenu();
        return false;
    }

   /// <summary>
   /// 子菜单保持展开区域：同心扇环模式 = 紧贴父扇区外缘的扇环托盘及其外扩磁吸包络（径向 ±12px 覆盖托盘与父扇区之间缝隙、角度 ±2°）；
   /// 圆盘/3D 模式沿用原圆心保持半径。调用顺序在父扇区判断之前，但包络仅在父扇区外侧外扩，不会吞掉远端相邻扇区。
   /// </summary>
    private bool IsInSubHoldZone(Point pos)
    {
        if (_subWedgeMode)
            return IsInSubWedgeZone(pos, 12.0, 2.0);
        return Distance(pos, _subCenterX, _subCenterY) <= _subOuterR;
    }

    private bool IsInSubWedgeZone(Point pos, double marginR, double marginDeg)
    {
        double dx = pos.X - _centerX, dy = pos.Y - _centerY;
        double r = Math.Sqrt(dx * dx + dy * dy);
        if (r < _subWIn - marginR || r > _subWOut + marginR) return false;
        double rel = RelativeAngleFromMid(pos);
        return Math.Abs(rel) <= (_subWTotalSpanDeg / 2.0 + marginDeg);
    }

    private void CloseSubMenu()
    {
        // 只有子菜单确实打开过才会进入压暗状态；未打开时直接跳过，避免每次 SetRings / Dismiss / 鼠标离窗
        // 都对全部扇区路径与内容元素无意义地启动一轮 110ms 透明度恢复动画。
        if (_subMenuOpen)
        {
            Set3DSubMenuFocus(false);
            Set2DSubMenuFocus(false);
        }
        if (_active3DNamePill is not null)
        {
            RingCanvas.Children.Remove(_active3DNamePill);
            _active3DNamePill = null;
        }

        if (_subCtx3D is not null)
        {
            foreach (var d in _subCtx3D.DecorElements)
                RingCanvas.Children.Remove(d);
            foreach (var it in _subCtx3D.Items)
            {
                if (it.HoloOverlayIcon is not null)
                    RingCanvas.Children.Remove(it.HoloOverlayIcon);
            }
            if (_subCtx3D.ActivePill is not null)
                RingCanvas.Children.Remove(_subCtx3D.ActivePill);
            _subCtx3D = null;
        }

        foreach (var it in _subItems)
        {
            if (it.WedgePath is not null)
                (it.WedgePath.Parent as Panel)?.Children.Remove(it.WedgePath);
            if (it.Badge is not null)
                (it.Badge.Parent as Panel)?.Children.Remove(it.Badge);
        }
        _subItems.Clear();
        _subWedgeCells.Clear();
        foreach (var d in _subDecor)
            (d.Parent as Panel)?.Children.Remove(d);
        _subDecor.Clear();
        if (_subHost is not null)
        {
            ContentCanvas.Children.Remove(_subHost);
            _subHost = null;
        }

   // 恢复之前锁定的父槽位视觉态
        if (_ctx3D is not null && _subParent is { } prevParent)
        {
            bool stillMainHover = _highlightedSector == prevParent;
            Radial3DWheelRenderer.ApplySectorState(
                _ctx3D, prevParent.Ring, prevParent.Index,
                stillMainHover ? Sector3DState.Hovered : Sector3DState.Normal,
                animate: false);
        }

        _subMenuOpen = false;
        _subWedgeMode = false;
        _subParent = null;
        _subParentSlot = null;
        _hoveredSubIndex = -1;
        SetMainSubBadgesVisible(true);
    }

    private void FireSubAction(ActionBase action)
    {
        CloseSubMenu();
        Logger.Info($"轮盘菜单：触发子动作 {action.Name}");
        ActionInvoked?.Invoke(this, action);
    }

   // ==================== 高亮与指示线 ====================

    private void SetHighlight(RadialRing ring, int index, bool isExtZone)
    {
        CurrentIndex = index;
   // ★ 扇区高亮状态：仅当扇区变化时才切换 Fill/Stroke（避免每帧重绘 Path）
        bool sectorChanged = !_highlightedSector.HasValue ||
            _highlightedSector.Value.Ring != ring || _highlightedSector.Value.Index != index ||
            _isOverExtension != isExtZone;

        if (sectorChanged)
        {
            RestorePrevHighlight();
            _highlightedSector = (ring, index);
            _isOverExtension = isExtZone;

            if (_ctx3D is not null)
            {
                if (ring != RadialRing.Extension)
                {
                    Radial3DWheelRenderer.ApplySectorState(_ctx3D, ring, index, Sector3DState.Hovered, animate: true);
                }
            }
            else
            {
                if (_sectorPaths.TryGetValue((ring, index), out var path) && _hoverOverlay is not null)
                {
   // 2D 悬停高亮走覆盖层：原扇区 Fill/Stroke 不动，切换零残留；开启过渡时高亮淡入
                    _hoverOverlay.BeginAnimation(OpacityProperty, null);
                    _hoverOverlay.Data = path.Data;
                    _hoverOverlay.Fill = _sectorHoverFill;
                    _hoverOverlay.Stroke = _sectorHoverStroke;
                    _hoverOverlay.StrokeThickness = _themedHoverStrokeW;
                    _hoverOverlay.Effect = _sectorHoverShadow;
                    _hoverOverlay.Visibility = Visibility.Visible;
                    if (_cfg?.WheelAnimationsEnabled == true)
                    {
                        _hoverOverlay.Opacity = 0;
                        _hoverOverlay.BeginAnimation(OpacityProperty,
                            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(85))
                            {
                                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                            });
                    }
                    else
                    {
                        _hoverOverlay.Opacity = 1.0;
                    }
                }
                ApplyThemedLabelColor(ring, index, highlighted: true);
   // 图标悬停微放大（围绕图标中心，不带动扇区与文字）
                if (_slotIconScales.TryGetValue((ring, index), out var iconScale) && _cfg?.WheelAnimationsEnabled == true)
                {
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    var dur = TimeSpan.FromMilliseconds(110);
                    iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.12, dur) { EasingFunction = ease });
                    iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.12, dur) { EasingFunction = ease });
                }
            }
        }

   // ★ 指示线和中心提示：每次鼠标移动都更新（跟随鼠标位置）
        if (_slotMap.TryGetValue((ring, index), out var slot) && slot.Action is not null)
        {
            CurrentSelection = slot.Action;

            if (ring == RadialRing.Extension)
            {
   // 扩展圈：虚线指示线 + 显示全名提示
                DrawIndicatorLine(dashed: true);
                ShowHubHint(slot.Action);
            }
            else
            {
   // 内圈/外圈：实线指示线；2D 开启盘缘外铭牌、3D 开启立体全名铭牌时悬停必显示完整动作名（图标+文字），
   // 关闭铭牌开关则回退旧规则（仅隐藏文字的有图标动作在 hub 显示纯文本）。
                DrawIndicatorLine(dashed: false);
                bool fullNamePillActive = _ctx3D is not null
                    ? (_cfg?.FullName3DPill ?? false)
                    : (_cfg?.ShowFullNameHint ?? false);
                if (fullNamePillActive)
                    ShowHubHint(slot.Action);
                else if (_hideLabelIfIcon && HasIcon(slot.Action))
                    ShowHubHintText(slot.Action.Name);
                else if (_ctx3D is not null && ShouldShow3DNameTip(ring, slot.Action))
   // 3D 密圈自动省略盘面文字、或长名称在盘面被截断时，悬停用光标旁轻量浮签显示完整名称
                    ShowCursorTip(ActionIconConverter.ConvertStatic(slot.Action), slot.Action.Name);
                else
                    HideHubHint();
            }
        }
        else
        {
   // 无动作的扇区
            CurrentSelection = null;
            DrawIndicatorLine(dashed: ring == RadialRing.Extension);

            if (ring == RadialRing.Extension)
            {
   // ★ 扩展圈空槽位（通用操作）：中心显示默认操作名（红色文本）
                string defaultName = (index < _extensionDefaults.Length) ? _extensionDefaults[index] : "";
                if (!string.IsNullOrEmpty(defaultName))
                    ShowHubHintText(defaultName);
                else
                    HideHubHint();
            }
            else
            {
   // 内圈/外圈空扇区：中心保持空白
                HideHubHint();
            }
        }
    }

    private void RestorePrevHighlight()
    {
        if (!_highlightedSector.HasValue) return;
        var (prevRing, prevIdx) = _highlightedSector.Value;

        if (_ctx3D is not null)
        {
            if (prevRing != RadialRing.Extension)
            {
                var nextState = (_subMenuOpen && _subParent == (prevRing, prevIdx))
                    ? Sector3DState.Docked
                    : Sector3DState.Normal;
                Radial3DWheelRenderer.ApplySectorState(_ctx3D, prevRing, prevIdx, nextState, animate: true);
            }
        }
        else
        {
   // 2D：隐藏悬停覆盖层并还原图标微放大（原扇区外观从未改动，无需重置）
            if (_hoverOverlay is not null)
            {
                _hoverOverlay.BeginAnimation(OpacityProperty, null);
                _hoverOverlay.Opacity = 1.0;
                _hoverOverlay.Visibility = Visibility.Collapsed;
            }
            if (_slotIconScales.TryGetValue((prevRing, prevIdx), out var iconScale))
            {
                iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                if (_cfg?.WheelAnimationsEnabled == true)
                {
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    var dur = TimeSpan.FromMilliseconds(95);
                    iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(iconScale.ScaleX, 1.0, dur) { EasingFunction = ease });
                    iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(iconScale.ScaleY, 1.0, dur) { EasingFunction = ease });
                }
                else
                {
                    iconScale.ScaleX = 1.0;
                    iconScale.ScaleY = 1.0;
                }
            }
            ApplyThemedLabelColor(prevRing, prevIdx, highlighted: false);
        }

        _highlightedSector = null;
        _isOverExtension = false;
    }

   /// <summary>切换扇区标签文字颜色（悬停 → WheelHighlightText；还原 → WheelText）。</summary>
    private void ApplyThemedLabelColor(RadialRing ring, int index, bool highlighted)
    {
        if (_labelTexts.TryGetValue((ring, index), out var list))
        {
            var brush = highlighted ? _themedLabelHoverBrush : _themedLabelBrush;
            foreach (var tb in list)
                tb.Foreground = brush;
        }
    }

    private void ClearSectorHighlight()
    {
        RestorePrevHighlight();
        CurrentSelection = null;
        Indicator.Visibility = Visibility.Collapsed;
        HideHubHint();
    }

    private void ClearHighlight()
    {
        RestorePrevHighlight();
        Indicator.Visibility = Visibility.Collapsed;
        HideHubHint();
        CurrentSelection = null;
        _highlightedSector = null;
        _isOverExtension = false;
    }

   /// <summary>
   /// 绘制方向指示线：
   ///   - 从 hub 边缘到当前鼠标位置，中点自然跟随鼠标
   ///   - 内圈：红色实线；外圈/扩展圈：红色虚线
   /// </summary>
    private SolidColorBrush _indicatorColor = new(WpfColor.FromRgb(0xE5, 0x4B, 0x35));

   /// <summary>从指定圆心/起点半径向当前鼠标位置画指示线（子菜单展开与主轮盘共用）。</summary>
    private void DrawIndicatorFrom(double ox, double oy, double startR, bool dashed)
    {
        double dx = _cursorX - ox, dy = _cursorY - oy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 0.01 || dist <= startR + 1)
        {
            Indicator.Visibility = Visibility.Collapsed;
            return;
        }

        double ux = dx / dist, uy = dy / dist;
        Indicator.X1 = ox + ux * startR;
        Indicator.Y1 = oy + uy * startR;
        Indicator.X2 = _cursorX;
        Indicator.Y2 = _cursorY;
        Indicator.Stroke = _indicatorColor;   // ★ 显式红色，不依赖 DynamicResource
        Indicator.StrokeDashArray = dashed ? new DoubleCollection { 6, 4 } : null;
        Indicator.Visibility = Visibility.Visible;
    }

    private void DrawIndicatorLine(bool dashed)
    {
   // 从 hub 边缘出发，避免被 hub 圆遮挡起点（全息视差倾斜时同步跟随舞台中心）
        var origin = _ctx3D is { Style: Radial3DStyle.TiltedHolo }
            ? TransformHoloPoint(new Point(_ctx3D.CenterX, _ctx3D.CenterY))
            : new Point(_canvasSize / 2, _canvasSize / 2);
        DrawIndicatorFrom(origin.X, origin.Y, _hubR + 2, dashed);
        RepositionCursorTip();
    }

   // ==================== 方向 B：零重建 GPU 视差微倾（手势与热键模式均生效） ====================

    private Point TransformHoloPoint(Point stagePt)
    {
        if (_holoParallaxMatrix.IsIdentity) return stagePt;
        return _holoParallaxMatrix.Transform(stagePt);
    }

    private void UpdateHoloParallaxTarget(Point cursorPos)
    {
        if (_ctx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: not null } holoCtx
            || _cfg?.HoloParallaxTilt != true)
        {
            return;
        }

        double r = Math.Max(110.0, _drawOuterR);
        _holoParallaxTargetNx = Math.Clamp((cursorPos.X - holoCtx.HoloStageCenterX) / r, -1.0, 1.0);
        _holoParallaxTargetNy = Math.Clamp((cursorPos.Y - holoCtx.HoloStageCenterY) / r, -1.0, 1.0);

        if (_holoParallaxTimer is null)
        {
            _holoParallaxTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _holoParallaxTimer.Tick += (_, _) => StepHoloParallax();
        }
        if (!_holoParallaxTimer.IsEnabled)
            _holoParallaxTimer.Start();
    }

    private void StepHoloParallax()
    {
        if (!_wheelActive || _ctx3D is not { Style: Radial3DStyle.TiltedHolo, HoloStageTransform: { } stageTf } holoCtx
            || _cfg?.HoloParallaxTilt != true)
        {
            ResetHoloParallax();
            return;
        }

        const double lerp = 0.24;
        _holoParallaxCurNx += (_holoParallaxTargetNx - _holoParallaxCurNx) * lerp;
        _holoParallaxCurNy += (_holoParallaxTargetNy - _holoParallaxCurNy) * lerp;

        bool done = Math.Abs(_holoParallaxTargetNx - _holoParallaxCurNx) < 0.003
                 && Math.Abs(_holoParallaxTargetNy - _holoParallaxCurNy) < 0.003;
        if (done)
        {
            _holoParallaxCurNx = _holoParallaxTargetNx;
            _holoParallaxCurNy = _holoParallaxTargetNy;
        }

        _holoParallaxMatrix = Radial3DWheelRenderer.ComputeHoloParallaxMatrix(
            holoCtx.HoloStageCenterX, holoCtx.HoloStageCenterY,
            _holoBaseCamera.PitchDeg, _holoBaseCamera.YawDeg,
            _holoParallaxCurNx, _holoParallaxCurNy, _ringSize / 420.0);
        stageTf.Matrix = _holoParallaxMatrix;

        if (done)
            _holoParallaxTimer?.Stop();
    }

    private void ResetHoloParallax()
    {
        _holoParallaxTimer?.Stop();
        _holoParallaxTargetNx = _holoParallaxTargetNy = 0;
        _holoParallaxCurNx = _holoParallaxCurNy = 0;
        _holoParallaxMatrix = Matrix.Identity;
        if (_ctx3D?.HoloStageTransform is { } tf)
            tf.Matrix = Matrix.Identity;
    }

   /// <summary>
   /// 子菜单展开时的指示线：从子菜单中心（父动作项）指向当前鼠标位置，
   /// 随鼠标在子项/空白区移动实时重绘（此前子项展开后仍停留在旧连线）。
   /// </summary>
    private void DrawSubIndicatorLine()
    {
        double startOffset = _subWedgeMode ? _subItemSize * 0.55 : _subRadius * 0.36;
        DrawIndicatorFrom(_subCenterX, _subCenterY, startOffset, dashed: true);
        RepositionCursorTip();
    }

   /// <summary>
   /// 鼠标旁轻量名称浮签：圆角 8 圆润小胶囊 + 可选小图标 + 完整水平名称，紧贴光标右下方（16px 偏移），
   /// 靠近画布右/下边缘时自动翻到左/上方，不遮光标也不出画布；替代远处的中心 hub 提示。
   /// </summary>
    private void ShowCursorTip(ImageSource? iconSource, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            HideCursorTip();
            return;
        }
   // 与中心 hub / 其它铭牌互斥
        HubContent.Visibility = Visibility.Collapsed;
        HubBorder.Visibility = Visibility.Collapsed;
        HubBorder.Background = WpfBrushes.Transparent;
        if (_active3DNamePill is not null)
        {
            RingCanvas.Children.Remove(_active3DNamePill);
            _active3DNamePill = null;
        }

        CursorTip.Background = RadialWheelDecorations.HexBrush(_theme.WheelBackground, 0.96);
        CursorTip.BorderBrush = RadialWheelDecorations.HexBrush(_theme.Accent, 0.5);
        CursorTip.Effect = _sectorShadow;

        if (iconSource is not null)
        {
            CursorTipIcon.Source = iconSource;
            CursorTipIcon.Visibility = Visibility.Visible;
        }
        else
        {
            CursorTipIcon.Visibility = Visibility.Collapsed;
        }

        CursorTipText.Text = text;
        CursorTipText.Foreground = _themedLabelBrush;
        double maxTextW = Math.Max(120, Math.Min(260, _ringSize * 0.52));
        CursorTipText.MaxWidth = maxTextW;
        CursorTip.Visibility = Visibility.Visible;
        RepositionCursorTip();
    }

   /// <summary>
   /// 直接以固定有限宽度测内部 TextBlock 并显式算出浮签宽高（不依赖外层 Border.DesiredSize 的缓存状态），
   /// 保证每次光标移动重定位时尺寸恒定准确。
   /// </summary>
    private void MeasureCursorTip(out double w, out double h)
    {
        double maxTextW = CursorTipText.MaxWidth;
        CursorTipText.Measure(new WpfSize(maxTextW, 40));
        double textW = CursorTipText.DesiredSize.Width, textH = CursorTipText.DesiredSize.Height;
        double iconAllowance = CursorTipIcon.Visibility == Visibility.Visible ? 14.0 + 5.0 : 0.0;
   // Padding 7,3 + BorderThickness 1
        w = Math.Ceiling(textW + iconAllowance + 14.0 + 2.0);
        h = Math.Ceiling(Math.Max(textH, 14.0) + 6.0 + 2.0);
    }

    private void RepositionCursorTip()
    {
        if (CursorTip.Visibility != Visibility.Visible) return;
        MeasureCursorTip(out double w, out double h);
   // 沿「主盘圆心→光标」的外法线方向偏移（上象限往上放、左象限往左放），落在子扇环外侧空白处，不蹭相邻子扇片
        double vx = _cursorX - _centerX, vy = _cursorY - _centerY;
        double x = vx >= 0 ? (_cursorX + 16) : (_cursorX - w - 14);
        double y = vy >= 0 ? (_cursorY + 16) : (_cursorY - h - 14);
        if (x + w > _canvasSize - 6) x = _cursorX - w - 14;
        if (x < 6) x = _cursorX + 16;
        if (y + h > _canvasSize - 6) y = _cursorY - h - 12;
        if (y < 6) y = _cursorY + 16;
        x = Clamp(x, 6, Math.Max(6, _canvasSize - w - 6));
        y = Clamp(y, 6, Math.Max(6, _canvasSize - h - 6));
        CursorTip.Width = w;
        CursorTip.Height = h;
        CursorTip.Margin = new Thickness(x, y, 0, 0);
    }

    private void HideCursorTip()
    {
        CursorTip.Visibility = Visibility.Collapsed;
    }

   // ==================== 中心提示区（扩展圈命中 / 隐藏文字的动作悬停） ====================

    internal bool IsHubHintVisibleForTest
        => HubBorder.Visibility == Visibility.Visible && HubContent.Visibility == Visibility.Visible;
    internal double RingCanvasOpacityForTest => RingCanvas.Opacity;
    internal double ContentCanvasOpacityForTest => ContentCanvas.Opacity;
    internal bool CursorTipVisibleForTest => CursorTip.Visibility == Visibility.Visible;
    internal string CursorTipTextForTest => CursorTipText.Text;
    internal Brush HubBorderBackgroundForTest => HubBorder.Background;
    internal Rect CursorTipRectForTest
    {
        get
        {
            MeasureCursorTip(out double w, out double h);
            return new Rect(CursorTip.Margin.Left, CursorTip.Margin.Top, w, h);
        }
    }
    internal double HubHintCenterYForTest
        => HubBorder.HorizontalAlignment == HorizontalAlignment.Center
            ? _centerY
            : (HubBorder.Margin.Top + HubBorder.DesiredSize.Height / 2.0);

   /// <summary>显示动作提示：2D 且开启 ShowFullNameHint 时走盘缘外全名胶囊铭牌，否则在光标旁显示轻量名称浮签；3D 按 FullName3DPill 走盘下铭牌或中心 hub 提示。</summary>
    private void ShowHubHint(ActionBase action)
    {
        var iconSource = ActionIconConverter.ConvertStatic(action);
        if (_ctx3D is not null)
        {
            if (_cfg?.FullName3DPill ?? false)
            {
                Show3DPillHint(iconSource, action.Name);
                return;
            }
        }
        else
        {
            if (_cfg?.ShowFullNameHint ?? false)
            {
                ShowPillHint(iconSource, action.Name);
                return;
            }
            // 2D 固定行为：未开启盘缘外铭牌时始终走光标旁轻量名称浮签
            ShowCursorTip(iconSource, action.Name);
            return;
        }

        SetupLegacyHubHintLayout();
        if (iconSource is not null)
        {
            HubIcon.Source = iconSource;
            HubIcon.Visibility = Visibility.Visible;
            double maxIconSize = _hubR * 0.9;
            HubIcon.Width = Math.Min(24, maxIconSize);
            HubIcon.Height = Math.Min(24, maxIconSize);
            HubIcon.Margin = new Thickness(0, 0, 0, 2);
        }
        else
        {
            HubIcon.Visibility = Visibility.Collapsed;
        }

        ShowLegacyHubHintCore(action.Name);
    }

   /// <summary>显示纯文本提示（无图标；扩展圈通用操作名等）。</summary>
    private void ShowHubHintText(string text)
    {
        if (_ctx3D is not null)
        {
            if (_cfg?.FullName3DPill ?? false)
            {
                Show3DPillHint(null, text);
                return;
            }
        }
        else
        {
            if (_cfg?.ShowFullNameHint ?? false)
            {
                ShowPillHint(null, text);
                return;
            }
            // 2D 固定行为：未开启盘缘外铭牌时始终走光标旁轻量名称浮签
            ShowCursorTip(null, text);
            return;
        }

        SetupLegacyHubHintLayout();
        HubIcon.Visibility = Visibility.Collapsed;
        ShowLegacyHubHintCore(text);
    }

    private void SetupLegacyHubHintLayout()
    {
        HubBorder.Visibility = Visibility.Visible;
        HubBorder.HorizontalAlignment = HorizontalAlignment.Center;
        HubBorder.VerticalAlignment = VerticalAlignment.Center;
        HubBorder.Margin = new Thickness(0);
        HubBorder.CornerRadius = new CornerRadius(Math.Max(4, _hubR));
        HubBorder.Padding = new Thickness(0);
        HubBorder.BorderThickness = new Thickness(0);
        HubBorder.Background = WpfBrushes.Transparent;
        HubBorder.Effect = null;
        HubContent.Visibility = Visibility.Visible;
        HubContent.Orientation = Orientation.Vertical;
    }

   /// <summary>
   /// 盘缘外全名胶囊铭牌：水平排列「图标 + 完整动作名」，放在可见外圈之外的不可见扩展环带内
   /// （不会遮挡任何扇区、hub 或图标）；垂直方向自动取鼠标所在半区的异侧，避免压在光标下。
   /// 文字使用主题 WheelText（高对比），背景使用不透明的 WheelBackground + 细 Accent 描边。
   /// </summary>
    private void ShowPillHint(ImageSource? iconSource, string text)
    {
        HideCursorTip();
        HubBorder.Visibility = Visibility.Visible;
        HubContent.Visibility = Visibility.Visible;
        HubContent.Orientation = Orientation.Horizontal;
        HubBorder.CornerRadius = new CornerRadius(14);
        HubBorder.Padding = new Thickness(10, 4, 10, 4);
        HubBorder.BorderThickness = new Thickness(1);
        HubBorder.BorderBrush = RadialWheelDecorations.HexBrush(_theme.Accent, 0.55);
        HubBorder.Background = RadialWheelDecorations.HexBrush(_theme.WheelBackground, 0.98);
        HubBorder.Effect = _hubGlow ?? _sectorShadow;

        if (iconSource is not null)
        {
            HubIcon.Source = iconSource;
            HubIcon.Width = 18;
            HubIcon.Height = 18;
            HubIcon.Margin = new Thickness(0, 0, 6, 0);
            HubIcon.Visibility = Visibility.Visible;
        }
        else
        {
            HubIcon.Visibility = Visibility.Collapsed;
        }

        HubText.Text = text;
        HubText.Foreground = _themedLabelBrush ?? WpfBrushes.White;
        HubText.FontWeight = FontWeights.Medium;
        HubText.TextAlignment = TextAlignment.Left;
        HubText.FontSize = 12;
        double maxTextW = Math.Max(210, _ringSize * 0.56);
        HubText.MaxWidth = double.PositiveInfinity;
        HubText.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        if (HubText.DesiredSize.Width > maxTextW)
        {
            double scale = maxTextW / HubText.DesiredSize.Width;
            HubText.FontSize = Math.Max(10.5, HubText.FontSize * scale);
            HubText.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        }
        HubText.MaxWidth = maxTextW;

        HubBorder.HorizontalAlignment = HorizontalAlignment.Left;
        HubBorder.VerticalAlignment = VerticalAlignment.Top;
        HubBorder.Margin = new Thickness(0);
        HubBorder.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        double w = HubBorder.DesiredSize.Width;
        double h = Math.Max(26, HubBorder.DesiredSize.Height);

        bool above = _cursorY >= _centerY;
        double gapFromRim = 12.0;
        double centerY = above
            ? (_centerY - _drawOuterR - gapFromRim - h / 2.0)
            : (_centerY + _drawOuterR + gapFromRim + h / 2.0);
        centerY = Clamp(centerY, h / 2.0 + 6, _canvasSize - h / 2.0 - 6);
        double left = Clamp(_centerX - w / 2.0, 8, Math.Max(8, _canvasSize - w - 8));
        HubBorder.Margin = new Thickness(left, centerY - h / 2.0, 0, 0);
    }

   /// <summary>旧版中心 hub 提示文本公共逻辑：超宽缩字号（下限 8px），最后才设 MaxWidth。</summary>
    private void ShowLegacyHubHintCore(string text)
    {
        HubText.Text = text;
        HubText.Foreground = _sectorHoverStroke;
        HubText.FontWeight = FontWeights.SemiBold;
        HubText.TextAlignment = TextAlignment.Center;
        HubText.FontSize = _hubBaseFontSize;
        double maxTextW = _hubR * 1.9;   // 收在 hub 圆内（约 3~4 个汉字短名），不再撑出圆形外的矩形底块
        HubText.MaxWidth = double.PositiveInfinity;
        HubText.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        if (HubText.DesiredSize.Width > maxTextW && HubText.FontSize > 8)
        {
            double scale = maxTextW / HubText.DesiredSize.Width;
            HubText.FontSize = Math.Max(8, HubText.FontSize * scale);
            HubText.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        }
        HubText.MaxWidth = maxTextW;
        HubBorder.Background = WpfBrushes.Transparent;
    }

   /// <summary>
   /// 3D 立体全名铭牌：复用 AddFloatingNamePill（立体厚边+磨砂面+可选图标），固定在主轮盘正下方外侧，
   /// 不遮挡任何扇区/Hub，也不追逐光标；TiltedHolo 跟随视差矩阵变换后的近端盘缘定位。
   /// </summary>
    private void Show3DPillHint(ImageSource? iconSource, string text)
    {
        HideCursorTip();
        if (_ctx3D is null || string.IsNullOrEmpty(text))
        {
            HideHubHint();
            return;
        }
        HubContent.Visibility = Visibility.Collapsed;
        HubBorder.Visibility = Visibility.Collapsed;

        if (_active3DNamePill is not null)
        {
            RingCanvas.Children.Remove(_active3DNamePill);
            _active3DNamePill = null;
        }

        double sc = _ctx3D.Palette.SizeScale;
        double x = _ctx3D.CenterX;
        double y;
        if (_ctx3D.Style == Radial3DStyle.TiltedHolo)
        {
            var nearRim = _ctx3D.HoloCamera.Project(0, _drawOuterR + 10 * sc, 0);
            var screenPt = TransformHoloPoint(new Point(nearRim.X, nearRim.Y));
            x = screenPt.X;
            y = screenPt.Y + 44 * sc;
        }
        else
        {
            y = _ctx3D.CenterY + _drawOuterR + 50 * sc;
        }

        double cr = _ctx3D.Style == Radial3DStyle.MachinedDeck ? 13.0 : 7.0;
        int before = RingCanvas.Children.Count;
        Radial3DWheelRenderer.AddFloatingNamePill(RingCanvas, x, y, text, _ctx3D.Palette, cr, _canvasSize, iconSource);
        if (RingCanvas.Children.Count > before)
            _active3DNamePill = RingCanvas.Children[RingCanvas.Children.Count - 1];
    }

    private void HideHubHint()
    {
        HideCursorTip();
        if (_active3DNamePill is not null)
        {
            RingCanvas.Children.Remove(_active3DNamePill);
            _active3DNamePill = null;
        }
        HubContent.Visibility = Visibility.Collapsed;
        HubBorder.Visibility = Visibility.Collapsed;
        HubBorder.Background = WpfBrushes.Transparent;
    }

   // ==================== 方向高亮（手势模式） ====================

   /// <summary>
   /// 手势模式：按光标在窗口内的本地坐标（PointFromScreen 结果）高亮扇区。
   /// ★ 用逻辑画布尺寸 _canvasSize 作为坐标空间，绝不能用 Window.Width/Height：
   ///   轮盘较大时整窗高度可能超过系统最大窗口尺寸被钳制（如 1376 被钳到 1220，ActualHeight 同步变小），
   ///   此时 Height/2 与实际画布中心不一致，首帧命中会整体偏移。
   /// </summary>
    public void HighlightAtLocalPoint(Point localPoint)
    {
        HighlightAtCanvasPoint(localPoint);
    }

   /// <summary>
   /// 手势回退分支：dx/dy 是相对按下点的位移，不是本地绝对坐标。
   /// TiltedHolo 的 3D 相机中心比画布中心下移 4% RingSize，相对位移必须先加回
   /// _ctx3D.CenterX/CenterY，否则水平向右拖会被算成斜上，命中错误扇区。
   /// </summary>
    public void HighlightByDirection(double dx, double dy)
    {
        HighlightAtCanvasPoint(ComputeDirectionCanvasPoint(
            _canvasSize, _ctx3D?.CenterX, _ctx3D?.CenterY, dx, dy));
    }

    /// <summary>相对位移的基准：优先用 3D 相机中心，普通模式用画布中心；便于离线回归验证。</summary>
    internal static Point ComputeDirectionCanvasPoint(
        double canvasSize, double? cameraCenterX, double? cameraCenterY, double dx, double dy)
    {
        double half = canvasSize / 2;
        return new Point((cameraCenterX ?? half) + dx, (cameraCenterY ?? half) + dy);
    }

    /// <summary>按画布坐标执行命中与高亮；绝对指针路径与相对位移回退路径都汇入这里。</summary>
    private void HighlightAtCanvasPoint(Point canvasPos)
    {
        double cx = _canvasSize / 2, cy = _canvasSize / 2;
        double dist = Math.Sqrt((canvasPos.X - cx) * (canvasPos.X - cx)
                              + (canvasPos.Y - cy) * (canvasPos.Y - cy));
        _cursorX = canvasPos.X;
        _cursorY = canvasPos.Y;
        TrackSubMenuPointer(canvasPos.X, canvasPos.Y);
        UpdateHoloParallaxTarget(canvasPos);

   // 子菜单打开时优先命中子项；未命中且仍在子菜单区域/父扇区内则保持展开
        if (_subMenuOpen && HandleOpenSubMenuPointer(canvasPos)) return;

   // ★ 中心 hub 区域：清除高亮与选择，松手仅关闭轮盘不触发动作
        if (_ctx3D is { Style: Radial3DStyle.TiltedHolo })
        {
            if (TryHitMainSlot(canvasPos, out _, out _, out double holoDist) || holoDist <= _hubR)
            {
                if (holoDist <= _hubR)
                {
                    ClearSectorHighlight();
                    CurrentSelection = null;
                    CurrentRing = RadialRing.Inner;
                    CurrentIndex = -1;
                    return;
                }
            }
            else
            {
                ClearSectorHighlight();
                CurrentSelection = null;
                CurrentRing = RadialRing.Inner;
                CurrentIndex = -1;
                return;
            }
        }
        else if (dist <= _hubR)
        {
            ClearSectorHighlight();
            CurrentSelection = null;
            CurrentRing = RadialRing.Inner;
            CurrentIndex = -1;
            return;
        }

        if (!TryHitMainSlot(canvasPos, out var ring, out var idx, out _))
        {
            ClearSectorHighlight();
            CurrentSelection = null;
            CurrentRing = RadialRing.Inner;
            CurrentIndex = -1;
            return;
        }

        CurrentRing = ring;
        CurrentIndex = idx;
        SetHighlight(ring, idx, ring == RadialRing.Extension);

        if (_slotMap.TryGetValue((ring, idx), out var slot) && slot.SubActions.Count > 0)
        {
            OpenSubMenu(ring, idx, slot);
        }
    }

   // ==================== 触发 ====================

    private void FireSlot(RadialRing ring, int index)
    {
        if (_slotMap.TryGetValue((ring, index), out var slot) && slot.Action is not null)
        {
   // 列表型动作不在轮盘里直接执行，改由宿主展开选择浮层
            if (ActionTraits.IsExpandable(slot.Action))
            {
                Logger.Info($"轮盘菜单：展开列表动作 {slot.Action.Name}（{ring} #{index}）");
                ExpandRequested?.Invoke(this, new RadialExpandEventArgs(slot.Action, ring, index));
                return;
            }

            Logger.Info($"轮盘菜单：触发动作 {slot.Action.Name}（{ring} #{index}）");
            ActionInvoked?.Invoke(this, slot.Action);
            return;
        }

   // ★ 扩展圈空槽位（无绑定动作）→ 执行通用操作（前进/后退/切换窗口 等）
        if (ring == RadialRing.Extension && index >= 0 && index < _extensionDefaults.Length)
        {
            ExecuteExtensionDefault(_extensionDefaults[index]);
        }
    }

   /// <summary>
   /// 按当前高亮的圈/扇区触发（手势模式松手时由宿主调用）。
   /// 统一走 FireSlot，能够同时处理「有绑定动作的动作」与「扩展圈空槽位的通用操作」，
   /// 避免手势模式漏触发扩展圈通用操作（前进/后退等）——此前仅用 CurrentSelection 触发，
   /// 而扩展圈空槽位 CurrentSelection 为 null，导致通用操作被丢弃、毫无反应。
   /// </summary>
    public void TriggerCurrentSelection()
    {
   // 子菜单打开时：优先触发鼠标所在子项；未落在子项上不误触发父动作
        if (_subMenuOpen)
        {
            if (_hoveredSubIndex >= 0 && _hoveredSubIndex < _subItems.Count)
                FireSubAction(_subItems[_hoveredSubIndex].Action);
            else if (_subParentSlot?.Action is ActionBase parentAction &&
                     Distance(new Point(_cursorX, _cursorY), _subCenterX, _subCenterY) <= _subItemSize * 0.55)
                FireSubAction(parentAction);
            return;
        }

        FireSlot(CurrentRing, CurrentIndex);
    }

   /// <summary>
   /// ★ 执行扩展圈通用操作（无绑定动作时的默认行为）。
   /// 通过向「当前前台窗口」注入键盘事件实现（浏览器前进/后退、关闭标签等），
   /// 「显示面板」是内部操作，转交宿主处理。
   /// </summary>
    private void ExecuteExtensionDefault(string op)
    {
        Logger.Info($"轮盘菜单：触发扩展圈通用操作「{op}」");
   // ★ 用呼出轮盘前记录的目标窗口（浏览器等），而非重新取前台：
   // 轮盘 Hide 后前台可能已落回 RotoPad 自身，导致快捷键发错窗口。
        IntPtr fg = TargetWindow != IntPtr.Zero
            ? TargetWindow
            : NativeMethods.GetForegroundWindow();
   // 再收起轮盘，避免遮挡/抢占前台（移回离屏待机并清空画面，不销毁重建）
        DismissToStandby();
        DismissRequested?.Invoke(this, EventArgs.Empty);

        switch (op)
        {
            case "前进":   // 浏览器/文件管理器前进
                KeyboardSimulator.SendKeys(fg, "%{RIGHT}");   // Alt+Right
                break;
            case "后退":   // 浏览器/文件管理器后退
                KeyboardSimulator.SendKeys(fg, "%{LEFT}");   // Alt+Left
                break;
            case "关闭文档": // 关闭当前标签/文档
                KeyboardSimulator.SendKeys(fg, "^{W}");   // Ctrl+W
                break;
            case "关闭窗口": // 关闭当前窗口
                KeyboardSimulator.SendKeys(fg, "%{F4}");   // Alt+F4
                break;
            case "回车":
                KeyboardSimulator.SendKeys(fg, "{ENTER}");
                break;
            case "切换窗口": // 切换到上一个窗口（Alt+Esc 比 Alt+Tab 更可靠）
                KeyboardSimulator.SendKeys(fg, "%{ESC}");   // Alt+Esc
                break;
            case "显示面板": // 内部操作：显示 RotoPad 主面板
                PanelRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "末尾":   // 跳到文档/页面末尾
                KeyboardSimulator.SendKeys(fg, "^{END}");   // Ctrl+End
                break;
            default:
                break;
        }
    }

    public void FireCurrentSelection()
    {
        if (_highlightedSector.HasValue)
            FireSlot(_highlightedSector.Value.Ring, _highlightedSector.Value.Index);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (HandleOverlayKey(e.Key))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 键盘选择逻辑；窗口自身激活与宿主对非激活浮层的全局键盘路由共用同一入口。
    /// </summary>
    public bool HandleOverlayKey(Key key)
    {
        if (key == Key.Escape)
        {
            DismissToStandby();
            DismissRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (!IsGestureMode)
        {
            int idx = key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                Key.D6 or Key.NumPad6 => 5,
                Key.D7 or Key.NumPad7 => 6,
                Key.D8 or Key.NumPad8 => 7,
                _ => -1
            };
            if (idx >= 0)
            {
                FireSlot(RadialRing.Inner, idx);
                return true;
            }
        }

        return false;
    }

   // ==================== 外观自定义 ====================

   /// <summary>跟随动作面板风格换指示线颜色（风格档案化，只取强调色）。</summary>
    public void ApplyTheme(PanelStyleProfile style)
    {
        try
        {
            Resources["IndicatorBrush"] = new SolidColorBrush(
                (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(style.Colors.Accent)!);
        }
        catch { /* keep default */ }
    }

   // ==================== 定位 ====================

   /// <summary>
   /// 取某个扇区中心的屏幕坐标（物理像素），供展开型动作的浮层锚定。
   /// 与 BuildSectorRing 的角度约定一致：索引 0 的中心在正上方，顺时针递增。
   /// </summary>
    public PathAnchor GetSectorAnchor(RadialRing ring, int index)
    {
        double cx = _canvasSize / 2, cy = _canvasSize / 2;
        double inner, outer;
        int count;

        switch (ring)
        {
            case RadialRing.Inner:
                inner = _hubR;
                outer = _innerOuterR;
                count = RadialMenuConfig.InnerCount;
                break;
            case RadialRing.Outer:
                inner = _innerOuterR;
                outer = _outerOuterR;
                count = _cfg?.EffectiveOuterCount ?? RadialMenuConfig.OuterCount;
                break;
            case RadialRing.Third:
                inner = _outerOuterR;
                outer = _thirdOuterR;
                count = _cfg?.EffectiveThirdCount ?? RadialMenuConfig.ThirdCount;
                break;
            default:
                inner = _thirdOuterR;
                outer = _extOuterR;
                count = RadialMenuConfig.ExtensionCount;
                break;
        }

        if (count <= 0) count = 8;

        double step = 360.0 / count;
        double midDeg = -90 + index * step;
        double midRad = midDeg * Math.PI / 180.0;
        double midR = (inner + outer) / 2.0;

        Point local;
        if (_ctx3D is { Style: Radial3DStyle.TiltedHolo } holoCtx)
        {
            double u = Math.Cos(midRad) * midR;
            double v = Math.Sin(midRad) * midR;
            var proj = holoCtx.HoloCamera.Project(u, v, 14.0 * (_ringSize / 420.0));
            local = TransformHoloPoint(new Point(proj.X, proj.Y));
        }
        else
        {
            local = new Point(cx + Math.Cos(midRad) * midR, cy + Math.Sin(midRad) * midR);
        }
        var screen = PointToScreen(local);

        return new PathAnchor(screen.X, screen.Y, 0, 0, PreferRight: true);
    }

    public void PositionCenter()
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null)
        {
            PositionNearPoint(0, 0);
            return;
        }

        var wa = screen.WorkingArea; // 物理像素
        PositionNearPoint(wa.Left + wa.Width / 2.0, wa.Top + wa.Height / 2.0);
    }

   /// <summary>
   /// 把轮盘中心放到指定屏幕点。pressX/pressY 是**屏幕物理像素**（来自鼠标钩子 / GetCursorPos）；
   /// WPF 的 Left/Top 是 DIP，必须经光标所在显示器的 DPI 缩放换算（与 QuickPanelWindow.PositionNearCursor 同口径）。
   /// 修复：此前直接把物理像素当 DIP 赋给 Left/Top，缩放不为 100% 时轮盘位置整体偏移（且屏幕边缘夹紧也会算错）。
   /// </summary>
    public void PositionNearPoint(double pressX, double pressY)
    {
   // SetRings 已把窗口尺寸设为 _canvasSize（含子菜单留白）。窗口常驻复用，
   // 若刚好改了轮盘尺寸，ActualWidth 要等下一次布局才更新，直接用 _canvasSize 保证定位即时准确。
        double fallback = _canvasSize > 0 ? _canvasSize : _ringSize;
        double wDip = fallback;
        double hDip = fallback;

        var pt = new NativeMethods.POINT
        {
            x = (int)Math.Round(pressX),
            y = (int)Math.Round(pressY)
        };
   // 窗口定位时通常尚未 Show（无 HWND），按物理坐标所在显示器取 DPI 缩放因子
        var (sx, sy) = NativeMethods.GetScaleForPoint(pt);

   // DIP 尺寸 → 物理像素
        double w = wDip * sx;
        double h = hDip * sy;
        double left = pressX - w / 2;
        double top = pressY - h / 2;

   // 记录按下点与本次是否发生边缘夹紧（作为移指针失败时的方向基准）
        _gestureOriginX = pressX;
        _gestureOriginY = pressY;
        _gestureShifted = false;
        _pointerCenterWarped = false;
        _pointerCenterPending = false;

        if (_cfg?.ConstrainToScreen ?? true)
        {
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(pt.x, pt.y));
            var wa = screen.WorkingArea; // 物理像素

   // ★ 只约束「轮盘本体」在屏幕工作区内，而不是把整扇窗口（含为子菜单留的
   //   大块透明留白）一起夹进工作区——否则在屏幕边缘触发时，透明留白先把窗口顶回屏内，
   //   轮盘中心被推向屏幕中部（上侧触发时明显偏中间，其它方向同理）。
   //   轮盘本体交互半径为 _extOuterR（含最外隐藏扩展圈的 8 方向命中区），另留 6px 余量。
            double wheelRadiusDip = (_extOuterR > 0 ? _extOuterR : _ringSize * 0.46) + 6;
            double extScaleX = 1.0, extScaleY = 1.0;
            if (_ctx3D is { Style: Radial3DStyle.TiltedHolo } holoClamp)
            {
                var (esx, esy) = holoClamp.HoloCamera.EstimateScreenExtentScale(wheelRadiusDip);
                extScaleX = Math.Clamp(esx, 0.72, 1.25);
                extScaleY = Math.Clamp(esy, 0.65, 1.15);
            }
            double rPxX = wheelRadiusDip * extScaleX * sx;
            double rPxY = wheelRadiusDip * extScaleY * sy;

   // 当前按下点即窗口中心（像素坐标）；透明窗口允许局部伸出屏幕，只保证轮盘本体完整可见
            double centerX = pressX;
            double centerY = pressY;
            double minCx = wa.Left + rPxX, maxCx = wa.Right - rPxX;
            double minCy = wa.Top + rPxY, maxCy = wa.Bottom - rPxY;

            if (minCx > maxCx) centerX = (wa.Left + wa.Right) / 2.0;
            else centerX = Math.Max(minCx, Math.Min(maxCx, centerX));

            if (minCy > maxCy) centerY = (wa.Top + wa.Bottom) / 2.0;
            else centerY = Math.Max(minCy, Math.Min(maxCy, centerY));

            left = centerX - w / 2;
            top = centerY - h / 2;

   // 被屏幕边界推离了按下点时：按选项把物理指针移到轮盘中心，
   // 这样后续鼠标移动仍以轮盘中心为基准（手势方向/指针高亮不会因夹紧偏移而指向错误扇区）。
   // ★ 不在定位阶段直接 SetCursorPos（窗口尚未 Show，经常被显示/布局过程吞掉），
   //   改为记录待处理目标，由 BuildAndShowRadial 在 Show 之后调度执行。
   // ★ 调度延后到消息队列空闲（ContextIdle），等 Show 期间积压的鼠标移动处理完
   //   再移指针；即使移指针始终失败，也用按下点作为手势原点保证方向选择可用。
            bool shifted = Math.Abs(centerX - pressX) > 0.5 || Math.Abs(centerY - pressY) > 0.5;
            _gestureShifted = shifted;
            if (shifted)
            {
                Logger.Info($"轮盘：边缘触发，轮盘中心由按下点({pressX:F0},{pressY:F0})夹紧为({centerX:F0},{centerY:F0})，自动移指针={(_cfg?.AutoMovePointer ?? true)}");
            }
            if (shifted && (_cfg?.AutoMovePointer ?? true))
            {
                _pointerCenterX = (int)Math.Round(centerX);
                _pointerCenterY = (int)Math.Round(centerY);
                _pointerCenterPending = true;
                _pointerCenterRetries = 0;
            }
        }

   // 物理像素 → DIP
        Left = left / sx;
        Top = top / sy;
    }

   /// <summary>
   /// 边缘触发被夹紧后，在窗口 Show 之后把物理指针移到轮盘中心（AutoMovePointer）。
   /// 必须在 Show 返回后、消息队列空闲时（ContextIdle）调用：Show 阻塞 UI 期间积压的鼠标移动
   /// 会在 tick 返回后继续处理，若在 Show 紧跟着就 SetCursorPos，会立刻被这些积压移动覆盖掉
   /// （表现就是「自动移指针到中心经常无效」）。
   /// </summary>
    public void ScheduleApplyPendingPointerCenter()
    {
        if (!_pointerCenterPending || !_wheelActive) return;

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                ApplyPendingPointerCenter();
                if (!_pointerCenterPending) return;

   // 再补一帧（ApplicationIdle，排在渲染/输入之后），并启动短定时器继续重试
                Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                    new Action(ApplyPendingPointerCenter));
                EnsurePointerCenterRetryTimer();
            }),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void EnsurePointerCenterRetryTimer()
    {
        if (_pointerCenterTimer is null)
        {
            _pointerCenterTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _pointerCenterTimer.Tick += (_, _) =>
            {
                ApplyPendingPointerCenter();
                if (!_pointerCenterPending)
                    _pointerCenterTimer?.Stop();
            };
        }

        _pointerCenterTimer.Stop();
        _pointerCenterTimer.Start();
    }

   /// <summary>
   /// 把物理指针移到轮盘中心并用 GetCursorPos 校验；未生效时在后续轮询帧/延后回调里重试。
   /// 最多尝试 6 次；全部失败则放弃并置 _pointerCenterWarped=false（手势改用按下点作为方向原点）。
   /// </summary>
    public void ApplyPendingPointerCenter()
    {
        if (!_pointerCenterPending) return;
        if (!IsVisible || !_wheelActive)
        {
   // 轮盘已收起：不再移动指针
            _pointerCenterPending = false;
            _pointerCenterTimer?.Stop();
            return;
        }

        bool Near(int x, int y) => Math.Abs(x - _pointerCenterX) <= 3 && Math.Abs(y - _pointerCenterY) <= 3;

        if (NativeMethods.GetCursorPos(out var cur) && Near(cur.x, cur.y))
        {
            _pointerCenterPending = false;
            _pointerCenterWarped = true;
            _pointerCenterTimer?.Stop();
            Logger.Info($"轮盘：边缘触发指针已在轮盘中心 ({_pointerCenterX},{_pointerCenterY})");
            return;
        }

        if (_pointerCenterRetries >= 6)
        {
            _pointerCenterPending = false;
            _pointerCenterWarped = false;
            _pointerCenterTimer?.Stop();
            Logger.Warn($"轮盘：移动指针到中心未生效（重试{_pointerCenterRetries}次，当前=({cur.x},{cur.y})，目标=({_pointerCenterX},{_pointerCenterY})），改以按下点作为方向基准");
            return;
        }

        _pointerCenterRetries++;
        bool ok = NativeMethods.SetCursorPos(_pointerCenterX, _pointerCenterY);
        if (NativeMethods.GetCursorPos(out var after) && Near(after.x, after.y))
        {
   // 立即校验通过：关闭待处理（后续用户的主动移动属于正常方向选择，不再拉回）
            _pointerCenterPending = false;
            _pointerCenterWarped = true;
            _pointerCenterTimer?.Stop();
            Logger.Info($"轮盘：边缘触发已把指针移到轮盘中心 ({_pointerCenterX},{_pointerCenterY})，第{_pointerCenterRetries}次尝试成功");
        }
        else
        {
            Logger.Info($"轮盘：移动指针到中心尝试第{_pointerCenterRetries}次未到位（SetCursorPos={ok}，实际=({after.x},{after.y})，目标=({_pointerCenterX},{_pointerCenterY})），稍后重试");
        }
    }

    public Rect ScreenBounds
    {
        get
        {
            double fallback = _canvasSize > 0 ? _canvasSize : _ringSize;
            double w = ActualWidth > 0 ? ActualWidth : fallback;
            double h = ActualHeight > 0 ? ActualHeight : fallback;
            return new Rect(Left, Top, w, h);
        }
    }

    private static bool HasIcon(ActionBase? a) => ActionHasIconConverter.HasIconStatic(a);

    public IReadOnlyDictionary<(RadialRing, int), RadialSlotData> SlotMap => _slotMap;
}
