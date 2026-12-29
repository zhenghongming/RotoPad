using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
// 显式别名消解 WPF 与 WinForms/Drawing 同名类型冲突（项目同时 UseWPF + UseWindowsForms）。
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using MouseButton = System.Windows.Input.MouseButton;
using System.Windows.Controls.Primitives;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

/// <summary>
/// 单个悬浮动作按钮窗口。
/// - 透明置顶圆角按钮，含图标 + 可选名称标签（无图标时回退首字母头像）。
/// - 左键点击运行 / 按住拖动移动；Shift+左键编辑；中键关闭；右键菜单。
/// - WS_EX_TOOLWINDOW：从 Alt-Tab / 任务栏隐藏。
/// - 绑定进程时，由管理器根据前台进程控制可见性。
/// </summary>
public partial class FloatingButtonWindow : Window
{
    private readonly FloatingButtonItem _item;
    private readonly ActionBase _action;
    private readonly FloatingButtonContext _host;

    private bool _isDown;
    private bool _moved;
    private NativeMethods.POINT _downPhys;   // 按下时光标物理像素（阈值判断用）
    private NativeMethods.POINT _lastPhys;   // 上一帧光标物理像素（增量拖动用）
    private IntPtr _hwnd;   // Win32 窗口句柄（取真实 DPI 用）
    private IntPtr _targetHwnd;   // 按下瞬间记录的前台窗口（键盘类动作投递目标）
    private readonly bool _centerOnCursor; // 新建按钮（Alt+拖出/悬浮到桌面）加载时居中到光标
    private double _desiredWidth; // 折叠时 WPF 的 Width 属性可能被压成极小值，布局计算以本字段为准

    private static void Log(string msg)
    {
        try { Logger.Info("[悬浮] " + msg); }
        catch { /* 忽略日志异常 */ }
    }

    private const double DragThreshold = 3;

    public FloatingButtonWindow(FloatingButtonItem item, ActionBase action, FloatingButtonContext host, bool centerOnCursor = false)
    {
        _item = item;
        _action = action;
        _host = host;
        _centerOnCursor = centerOnCursor;
        InitializeComponent();
        ApplyContent();
    }

   /// <summary>Win32 窗口句柄（供管理器做物理像素命中检测 / 定位）。</summary>
    public IntPtr Hwnd => _hwnd;

   /// <summary>按钮在屏幕坐标系中的矩形（含标签）。供管理器做吸附 / 命中检测。</summary>
    public Rect ScreenBounds => new(Left, Top, ActualWidth, ActualHeight);

    /// <summary>取当前窗口用于组重排的尺寸；隐藏/未布局时按按钮尺寸 + 标签实测高度给出期望值。</summary>
    public (double Width, double Height) GetLayoutSize()
    {
        if (IsVisible && ActualWidth > 0 && ActualHeight > 0)
            return (ActualWidth, ActualHeight);

        double width = _desiredWidth > 0 ? _desiredWidth : _item.Size;
        double height = _item.Size;
        if (LabelBorder.Visibility == Visibility.Visible)
        {
            LabelBorder.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            height += LabelBorder.DesiredSize.Height + LabelBorder.Margin.Top + LabelBorder.Margin.Bottom;
        }
        return (width, height);
    }

    public FloatingButtonItem Item => _item;

    public ActionBase Action => _action;

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
   // 位置在 Loaded 后再设，确保 ActualWidth/Height 已确定（SizeToContent）。
        if (_centerOnCursor)
        {
   // 新建按钮：用 GetCursorPos（物理像素）+ 本窗口真实 DPI(GetDpiForWindow) 换算 DIP，
   // 再用 WPF 的 Left/Top（DIP）定位。这是 v3 右键菜单已验证可行的坐标系，
   // 彻底规避 Mouse.GetPosition(null) 在 PMv2 下与 Left/Top 不一致的偏右问题。
            if (_hwnd != IntPtr.Zero && NativeMethods.GetCursorPos(out var cp))
            {
                var (sx, sy) = NativeMethods.GetScale(_hwnd);
                double w = ActualWidth > 0 ? ActualWidth : _item.Size;
                double h = ActualHeight > 0 ? ActualHeight : _item.Size;
                _item.X = cp.x / sx - w / 2.0;
                _item.Y = cp.y / sy - h / 2.0;
                Left = _item.X;
                Top = _item.Y;
                Log($"[CREATE] phys=({cp.x},{cp.y}) scale=({sx:F3},{sy:F3}) aw={ActualWidth:F1} ah={ActualHeight:F1} -> Left={_item.X:F1} Top={_item.Y:F1}");
            }
            else
            {
                Left = _item.X;
                Top = _item.Y;
            }
        }
        else
        {
            Left = _item.X;
            Top = _item.Y;
        }
   // 句柄/位置在 Loaded 后才能拿到真实显示器工作区，再按工作区约束一次宽度
        UpdateWindowWidth();
        UpdateLayout();
        ApplyVisibilityByProcess();
        Log($"[SIZE] item.Size={_item.Size} IconW={IconImage.ActualWidth:F1} IconH={IconImage.ActualHeight:F1} WinW={ActualWidth:F1} WinH={ActualHeight:F1} SizeToContent={SizeToContent}");
    }

   /// <summary>把窗口左上角移动到指定 DIP 坐标。
   /// 纯 WPF（Left/Top 即 DIP，WPF 在 PMv2 下自动换算物理像素）——单一坐标源，
   /// 不再用 Win32 SetWindowPos 与 WPF 自身定位打架，根除拖动闪变与释放位置漂移。</summary>
    public void SetPositionDip(double x, double y)
    {
        _item.X = x;
        _item.Y = y;
        Left = x;
        Top = y;
    }

    private void ApplyContent()
    {
        ButtonArea.Width = _item.Size;
        ButtonArea.Height = _item.Size;

   // 宽度显式按“按钮直径 / 标签实测宽度”计算，高度仍由 SizeToContent=Height 自适应：
   // 旧做法完全依赖 SizeToContent=WidthAndHeight 会导致隐藏标签后窗口宽度不回缩，
   // 留下不可见宽边，之后吸附/拖拽按 ScreenBounds 计算会把其他按钮放到很远的“右侧”。
        LabelBorder.MinWidth = _item.Size;

   // 约束图标自身尺寸，防止位图/矢量图的自然尺寸（如 136）在 SizeToContent 下撑大
   // 窗口，导致 Alt+拖出浮动图标落在鼠标右侧。内容区 = Size - 左右/上下内边距。
        double hPad = IconImage.Margin.Left + IconImage.Margin.Right;
        double vPad = IconImage.Margin.Top + IconImage.Margin.Bottom;
        IconImage.Width = Math.Max(1.0, _item.Size - hPad);
        IconImage.Height = Math.Max(1.0, _item.Size - vPad);

        var icon = ActionIconConverter.ConvertStatic(_action);
        if (icon != null)
        {
            IconImage.Source = icon;
            IconImage.Visibility = Visibility.Visible;
            FallbackText.Visibility = Visibility.Collapsed;
        }
        else
        {
            IconImage.Visibility = Visibility.Collapsed;
            FallbackText.Visibility = Visibility.Visible;
            FallbackText.Text = string.IsNullOrWhiteSpace(_action.Name)
                ? "?"
                : _action.Name.Trim()[..1].ToUpperInvariant();
        }

        LabelText.Text = _action.Name;
        SetShowLabel(_item.ShowLabel);
    }

   /// <summary>按当前标签显隐/文字重新计算窗口宽度：隐藏时固定为按钮直径，显示时按实测文字宽（上限 200 + 内边距）向右扩展。</summary>
    private void UpdateWindowWidth()
    {
        double oldWidth = _desiredWidth > 0 ? _desiredWidth : _item.Size;
        double newWidth;
        if (LabelBorder.Visibility != Visibility.Visible)
        {
            newWidth = _item.Size;
        }
        else
        {
            LabelText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            double textWidth = Math.Min(200.0, LabelText.DesiredSize.Width);
            double contentWidth = textWidth + LabelBorder.Padding.Left + LabelBorder.Padding.Right;
            newWidth = Math.Max(_item.Size, Math.Ceiling(contentWidth));
        }

   // 按钮/标签都在窗口内居中：宽度变化时对称调整 Left，保持按钮中心不动；同时限制在当前显示器工作区内
        double oldLeft = _item.X;
        double centerX = oldLeft + oldWidth / 2.0;
        if (_hwnd != IntPtr.Zero)
        {
            try
            {
                var wa = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
                var (sx, _) = NativeMethods.GetScale(_hwnd);
                if (sx > 0)
                {
                    double waLeft = wa.Left / sx;
                    double waRight = wa.Right / sx;
                    double half = Math.Min(centerX - waLeft, waRight - centerX);
                    if (half > 0) newWidth = Math.Min(newWidth, Math.Max(_item.Size, half * 2.0));
                }
            }
            catch { /* 显示器信息取不到时保持原宽度 */ }
        }

        double delta = newWidth - oldWidth;
        _desiredWidth = newWidth;
        Width = newWidth;
        if (Math.Abs(delta) > 0.01)
        {
            double shift = delta / 2.0;
            _item.X = oldLeft - shift;
            if (!string.IsNullOrEmpty(_item.AnchorId)) _item.AnchorDx -= shift;
            if (IsLoaded) Left = _item.X;
        }
    }

   /// <summary>刷新图标 / 名称（动作被编辑后调用）。</summary>
    public void RefreshAction(ActionBase action)
    {
        var old = _action;
   // 仅更新展示，不替换 _action 引用（_item.ActionId 不变）。
        var icon = ActionIconConverter.ConvertStatic(action);
        if (icon != null)
        {
            IconImage.Source = icon;
            IconImage.Visibility = Visibility.Visible;
            FallbackText.Visibility = Visibility.Collapsed;
        }
        else
        {
            IconImage.Visibility = Visibility.Collapsed;
            FallbackText.Visibility = Visibility.Visible;
            FallbackText.Text = string.IsNullOrWhiteSpace(action.Name)
                ? "?"
                : action.Name.Trim()[..1].ToUpperInvariant();
        }
        LabelText.Text = action.Name;
        UpdateWindowWidth();
        if (IsLoaded && Visibility == Visibility.Visible)
        {
   // 文字变化可能改变窗口宽度（含标签时），主动重算一次便于外部立即读取 ScreenBounds
            UpdateLayout();
        }
    }

    public void SetShowLabel(bool show)
    {
        LabelBorder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateWindowWidth();
        if (IsLoaded && Visibility == Visibility.Visible)
        {
   // 立即刷新布局，让吸附/命中判断读取到的 ScreenBounds 已包含完整标签（或已回缩）
            UpdateLayout();
        }
    }

   /// <summary>根据绑定进程 / 当前前台进程刷新可见性。返回是否可见。</summary>
    public bool ApplyVisibilityByProcess()
    {
        if (string.IsNullOrWhiteSpace(_item.BoundProcess))
        {
            bool wasVisible = Visibility == Visibility.Visible;
            Visibility = Visibility.Visible;
            if (!wasVisible && IsLoaded)
            {
                InvalidateMeasure();
                UpdateWindowWidth();
                UpdateLayout();
            }
            return true;
        }

        var cur = _host.CurrentProcessName()?.Trim().ToLowerInvariant();
        var bound = _item.BoundProcess.Trim().ToLowerInvariant();
        bool visible = string.Equals(cur, bound, StringComparison.OrdinalIgnoreCase);
        bool was = Visibility == Visibility.Visible;
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && !was && IsLoaded)
        {
            InvalidateMeasure();
            UpdateWindowWidth();
            UpdateLayout();
        }
        return visible;
    }

   // ===== 交互 =====

    private void ButtonArea_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right)
        {
            e.Handled = true;
   // 菜单交由管理器单例持有（避免多菜单共存 / 外部点击不消失，修正#3）。
            _host.OpenContextMenu(_item, this);
            return;
        }

        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            _host.RequestClose(_item);
            return;
        }

        if (e.ChangedButton == MouseButton.Left)
        {
            _isDown = true;
            _moved = false;
            NativeMethods.GetCursorPos(out _downPhys);
            _lastPhys = _downPhys;
   // 记录键盘类动作的投递目标窗口。
   // ★ 不能用 GetForegroundWindow() —— 点击会把本窗口激活，
   //   此时前台已经是悬浮按钮自己，发送按键/文本会「发给一个没有输入框的窗口」
   //   （表现为完全没输入，或只有后面几个字符落到了真正的目标程序）。
   //   改由宿主返回「点击发生前的外部前台窗口」（全局钩子在激活前就已记录）。
            _targetHwnd = _host.ResolveInputTarget();
            if (_targetHwnd == IntPtr.Zero)
            {
                _targetHwnd = NativeMethods.GetForegroundWindow();
            }

            _host.BeginDrag(_item);
            ButtonArea.CaptureMouse();
            e.Handled = true;
        }
    }

    private void ButtonArea_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDown) return;

   // 差值从物理光标(GetCursorPos)换算为 DIP：与 Left/Top(WPF) 同一坐标系，
   // 避免 Mouse.GetPosition(null) 在 PMv2 下空间不一致导致 item.X/Y 与视觉脱节。
        NativeMethods.GetCursorPos(out var cp);
        var (sx, sy) = _hwnd != IntPtr.Zero ? NativeMethods.GetScale(_hwnd) : (1.0, 1.0);
        double dx = (cp.x - _lastPhys.x) / sx;
        double dy = (cp.y - _lastPhys.y) / sy;
        _lastPhys = cp;

        if (!_moved)
        {
            double distPhys = Math.Abs(cp.x - _downPhys.x) + Math.Abs(cp.y - _downPhys.y);
            if (distPhys / sx < DragThreshold && distPhys / sy < DragThreshold)
            {
                e.Handled = true;
                return;
            }
            _moved = true;
        }

   // 增量拖动：整组（自身 + 全部粘连后代）按同一位移刚性移动。dx/dy 为 DIP 增量。
        _host.DragToDelta(_item, dx, dy);
        e.Handled = true;
    }

    private void ButtonArea_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

   // ★ 无论 _isDown 是否已被清掉，左键抬起都必须复位「拖动中」标志。
   //   旧实现里短按（未移动）分支只 RunAction、从不 EndDrag，于是管理器 _isDragging 永久为 true，
   //   App.OnMouseEvent 顶部「拖动中直接放行」把中键/右键全部吞掉 —— 面板与轮盘都呼不出来，
   //   而且关掉悬浮按钮也不恢复（标志在管理器上，不在窗口上）。
        if (!_isDown)
        {
            _host.CancelDrag();
            return;
        }

        _isDown = false;
        if (ButtonArea.IsMouseCaptured) ButtonArea.ReleaseMouseCapture();
        e.Handled = true;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            _host.CancelDrag();
            _ = _host.EditAction(_action);
            return;
        }

        if (_moved)
        {
   // ★ 关键：先把 _item.X/Y（拖动中逐帧累加，始终准确）回写到 WPF Left/Top，
   //   使 ScreenBounds 反映真实位置。EndDrag 依赖 ScreenBounds 做粘连检测。
            Left = _item.X;
            Top = _item.Y;
   // 松开时尝试粘连到邻近按钮（右侧/下侧），并同步组内坐标。
            _host.EndDrag(_item);
            _host.NotifyPositionChanged(_item);
        }
        else
        {
   // 短按：未移动，不吸附、不落位，只复位拖动标志后执行动作。
            _host.CancelDrag();
            _ = _host.RunAction(_action, _targetHwnd);
        }
    }

   /// <summary>
   /// 拖动中丢失鼠标捕获（窗口被隐藏/关闭、其它窗口抢占等）：必须复位拖动标志，
   /// 否则全局鼠标钩子会被永久放行。
   /// </summary>
    private void ButtonArea_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_isDown) return;

        _isDown = false;
        _host.CancelDrag();
        Log("[LOSTCAPTURE] 拖动中丢失捕获，已复位拖动标志");
    }

    private void Window_Closed(object sender, EventArgs e)
    {
   // 窗口关闭时兜底：若正处于拖动中（例如拖动中被中键关闭），复位标志。
        _isDown = false;
        _host.CancelDrag();
    }

    private void ButtonArea_MouseLeave(object sender, MouseEventArgs e)
    {
   // 拖动中若指针暂时离开，不改变状态（PreviewMouseMove 仍会触发，因已捕获）。
    }

   // 右键菜单已迁移到 FloatingButtonManager（单例，避免多菜单共存 / 外部点击不消失，修正#3）。


    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
   // 设为工具窗口：即便可见也绝不出现在 Alt-Tab / 任务栏切换列表。
        int ex = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);
    }

}
