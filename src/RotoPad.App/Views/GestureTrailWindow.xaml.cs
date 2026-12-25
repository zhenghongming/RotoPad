using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RotoPad.App.Views;

/// <summary>
/// 鼠标手势轨迹覆盖层：全屏透明、置顶、点击穿透（IsHitTestVisible=false），
/// 实时绘制鼠标轨迹折线并显示当前识别方向与命中动作提示。不抢焦点、不进 Alt-Tab。
/// DPI 安全：覆盖主屏虚拟分辨率，点坐标直接使用屏幕物理像素（与钩子/GetCursorPos 同一坐标系）。
/// </summary>
public partial class GestureTrailWindow : Window
{
    private readonly PointCollection _points = new();

   /// <summary>本窗口真实 DPI 缩放（物理像素 / DIP）。PMv2 下每窗口不同，
   /// 轨迹点由 GetCursorPos 取物理像素，必须换算到本窗口 DIP 才与 Canvas 坐标系一致，
   /// 否则多屏/高 DPI 下轨迹整体偏移、副屏尤其明显。</summary>
    private double _scaleX = 1.0;
    private double _scaleY = 1.0;
    private IntPtr _hwnd = IntPtr.Zero;

    public GestureTrailWindow()
    {
        InitializeComponent();
   // 覆盖整个虚拟屏幕（多屏安全）
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        TrailLine.Points = _points;
    }

   /// <summary>隐藏于 Alt-Tab（参考 ToastWindow 的做法：XAML 代码隐藏于临时编译程序集，
   /// 无法访问 internal 的 NativeMethods，故此处用本地 P/Invoke，与 ToastWindow 保持一致）。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != System.IntPtr.Zero)
        {
            int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
   // 隐藏于 Alt-Tab；WS_EX_NOACTIVATE 让窗口在任何情况下都不被激活——
   // 此前只有类注释里写了“不抢焦点”，实际 Show() 时照样激活，把前台程序的焦点抢了过来。
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
   // 捕获本窗口真实 DPI，供轨迹点物理→DIP 换算
            var s = RotoPad.App.Infrastructure.NativeMethods.GetScale(_hwnd);
            _scaleX = s.sx;
            _scaleY = s.sy;
        }

   // PMv2 下窗口跨屏/拖动时 DPI 会变，实时更新缩放系数
        this.DpiChanged += (_, _) =>
        {
            if (_hwnd != IntPtr.Zero)
            {
                var s = RotoPad.App.Infrastructure.NativeMethods.GetScale(_hwnd);
                _scaleX = s.sx;
                _scaleY = s.sy;
            }
        };
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(System.IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(System.IntPtr hWnd, int nIndex, int dwNewLong);

   /// <summary>开始一次手势：清空旧轨迹与提示。</summary>
    public void Begin()
    {
        _points.Clear();
        StartDot.Visibility = Visibility.Collapsed;
        HintBox.Visibility = Visibility.Collapsed;
        HintDir.Text = string.Empty;
        HintAction.Text = string.Empty;
    }

   /// <summary>追加一个轨迹点（屏幕物理坐标，来自 GetCursorPos）。
   /// 必须换算到本窗口 DIP（物理 / 缩放 − 窗口逻辑原点）才与 Canvas 坐标系一致，
   /// 否则多屏/高 DPI 下轨迹偏移、副屏不跟随。</summary>
    public void AddPoint(double x, double y)
    {
        double lx = x / _scaleX - Left;
        double ly = y / _scaleY - Top;

        if (_points.Count == 0)
        {
            StartDot.Visibility = Visibility.Visible;
            Canvas.SetLeft(StartDot, lx - 5);
            Canvas.SetTop(StartDot, ly - 5);
        }

        _points.Add(new System.Windows.Point(lx, ly));

   // 提示框跟随最后一个点，避免超出右/下边界
        if (HintBox.Visibility == Visibility.Visible)
        {
            double hx = lx + 14;
            double hy = ly + 14;
            if (hx + HintBox.ActualWidth > Width)
            {
                hx = lx - 14 - HintBox.ActualWidth;
            }

            if (hy + HintBox.ActualHeight > Height)
            {
                hy = ly - 14 - HintBox.ActualHeight;
            }

            Canvas.SetLeft(HintBox, hx);
            Canvas.SetTop(HintBox, hy);
        }
    }

   /// <summary>更新提示：当前识别的方向序列 + 命中动作名称（无命中可传 null）。</summary>
    public void SetHint(string direction, string? actionName)
    {
        HintDir.Text = string.IsNullOrEmpty(direction) ? string.Empty : direction;
        HintAction.Text = actionName ?? string.Empty;
        HintBox.Visibility = Visibility.Visible;

        double hx = (_points.Count > 0 ? _points[^1].X : Width / 2) + 14;
        double hy = (_points.Count > 0 ? _points[^1].Y : Height / 2) + 14;
        if (hx + HintBox.ActualWidth > Width)
        {
            hx = (_points.Count > 0 ? _points[^1].X : Width / 2) - 14 - HintBox.ActualWidth;
        }

        if (hy + HintBox.ActualHeight > Height)
        {
            hy = (_points.Count > 0 ? _points[^1].Y : Height / 2) - 14 - HintBox.ActualHeight;
        }

        Canvas.SetLeft(HintBox, hx);
        Canvas.SetTop(HintBox, hy);
    }
}
