using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>
/// Toast 通知宿主窗口：右下角堆叠的瞬时提示卡片。
/// - 无边框透明 + Topmost：始终浮于最上层。
/// - IsHitTestVisible=false：整个浮层点击穿透，不拦截用户对下方窗口的操作。
/// - WS_EX_TOOLWINDOW：从 Alt-Tab 与任务栏彻底隐藏。
/// - 显示/隐藏由 **Win32 ShowWindow** 控制，不再切 WPF `Visibility`。
///   原因：XAML 里写 `Visibility="Hidden"`，首次 `Show()` 之后紧接着改成 `Visible` 时，
///   这一次 Hide→Show 转换会被 WPF 吞掉 —— `IsVisible=true` 但 `IsWindowVisible(hwnd)=false`，
///   结果**第一条 Toast 有内容、有位置、z 序也对，却根本没上屏**（后续复用才正常）。
/// </summary>
public partial class ToastWindow : Window
{
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

   /// <summary>
   /// 宿主窗口是否已经渲染过至少一帧。
   /// 首次 <see cref="Window.Show"/> 后同一 dispatcher 操作内就对卡片调 <c>Storyboard.Begin()</c> 时，
   /// 动画时钟不会随渲染推进 → 卡片永远停在起始值，即 <c>Opacity=0</c>：**第一条 Toast 完全看不见**，
   /// 之后复用同一宿主窗口才正常。所以首帧前直接把卡片放到“可见终态”，不做入场动画。
   /// </summary>
    private bool _rendered;

    public ToastWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Reposition();
   // SizeToContent 窗口在卡片增减时尺寸会变，跟随重新贴边（否则会留在旧位置）
        SizeChanged += (_, _) => Reposition();
        ContentRendered += (_, _) => _rendered = true;

   // 空宿主不该在屏幕上留一个透明小窗：HWND 建好后就先藏起来，等有卡片再由 Enqueue 显示。
        SourceInitialized += (_, _) => HideHost();
    }

   /// <summary>入队一条 Toast（追加到底部，贴近视角右下角）。</summary>
    public void Enqueue(string message, ToastType type, int durationMs)
    {
        var card = BuildCard(message, type);
        ItemsHost.Children.Add(card); // 追加到底部（最贴近右下角）

   // ★ 必须用 Win32 显示：WPF 的 Visibility 切换在“首次 Show 后的同一拍”里会失效（见类注释）。
        ShowHost();

   // ★ 卡片本身已处于“可见终态”（Opacity=1、无位移）；入场动画只是锦上添花。
   //   这样即便动画时钟没跑起来，提示也不会隐身。
        if (_rendered)
        {
            AnimateIn(card);

   // 兜底：极端情况下（宿主窗口尚未参与合成、动画时钟不推进）入场动画会把卡片按在
   // 起始值 Opacity=0 上。160ms 后若还是几乎透明，就清掉动画直接落到可见终态。
            var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            guard.Tick += (_, _) =>
            {
                guard.Stop();
                if (card.Opacity < 0.35)
                {
                    card.BeginAnimation(UIElement.OpacityProperty, null);
                    card.Opacity = 1;
                    if (card.RenderTransform is TranslateTransform t) t.X = 0;
                }
            };
            guard.Start();
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Dismiss(card);
        };
        timer.Start();

        ScheduleReposition();
    }

    private Border BuildCard(string message, ToastType type)
    {
        var accent = type switch
        {
            ToastType.Success => System.Windows.Media.Color.FromRgb(0x4C, 0xAF, 0x50),
            ToastType.Warning => System.Windows.Media.Color.FromRgb(0xFB, 0x8C, 0x00),
            ToastType.Error   => System.Windows.Media.Color.FromRgb(0xE5, 0x39, 0x35),
            _                 => System.Windows.Media.Color.FromRgb(0x21, 0x96, 0xF3)
        };
        var glyph = type switch
        {
            ToastType.Success => "✓",
            ToastType.Warning => "!",
            ToastType.Error   => "✕",
            _                 => "i"
        };

        var card = new Border
        {
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2B, 0x2B, 0x2B)),
            BorderBrush = new SolidColorBrush(accent),
            BorderThickness = new Thickness(0, 0, 0, 3),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 8),
            MaxWidth = 330,
   // 默认即“可见终态”，入场动画从 0 淡入只是装饰（见 Enqueue 的注释）
            Opacity = 1,
            RenderTransform = new TranslateTransform(0, 0),
            Effect = new DropShadowEffect
            {
                BlurRadius = 14,
                Opacity = 0.35,
                ShadowDepth = 2,
                Color = Colors.Black
            }
        };

        var panel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        panel.Children.Add(new TextBlock
        {
            Text = glyph,
            Foreground = new SolidColorBrush(accent),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = new SolidColorBrush(Colors.White),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 270,
            VerticalAlignment = VerticalAlignment.Center
        });

        card.Child = panel;
        return card;
    }

    private static void AnimateIn(Border card)
    {
        var sb = new Storyboard();
        var op = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var tr = new DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(op, card);
        Storyboard.SetTargetProperty(op, new PropertyPath(UIElement.OpacityProperty));
        Storyboard.SetTarget(tr, card);
        Storyboard.SetTargetProperty(tr, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
        sb.Children.Add(op);
        sb.Children.Add(tr);
        sb.Begin();
    }

    private void Dismiss(Border card)
    {
   // 首帧都没渲染过时动画不会推进，Completed 也永远不会触发 → 直接移除，避免卡片常驻不消失。
        if (!_rendered)
        {
            RemoveCard(card);
            return;
        }

        var sb = new Storyboard();
        var op = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
        var tr = new DoubleAnimation(0, 28, TimeSpan.FromMilliseconds(200));
        Storyboard.SetTarget(op, card);
        Storyboard.SetTargetProperty(op, new PropertyPath(UIElement.OpacityProperty));
        Storyboard.SetTarget(tr, card);
        Storyboard.SetTargetProperty(tr, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
        sb.Children.Add(op);
        sb.Children.Add(tr);
        sb.Completed += (_, _) => RemoveCard(card);
        sb.Begin();

   // 兜底：动画时钟异常时 Completed 可能不触发，按动画时长 + 余量强制移除（RemoveCard 幂等）。
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        guard.Tick += (_, _) =>
        {
            guard.Stop();
            RemoveCard(card);
        };
        guard.Start();
    }

    private void RemoveCard(Border card)
    {
        if (!ItemsHost.Children.Contains(card))
        {
            return;
        }

        ItemsHost.Children.Remove(card);
        if (ItemsHost.Children.Count == 0) HideHost();
        ScheduleReposition();
    }

   /// <summary>Win32 显示宿主窗口（不抢焦点）。每次入队都调一次，保证 HWND 真的在屏幕上。</summary>
    private void ShowHost()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"[Toast] 显示宿主窗口失败：{ex.Message}");
        }
    }

   /// <summary>Win32 隐藏宿主窗口（卡片全部消失后调用）。</summary>
    private void HideHost()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, SW_HIDE);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"[Toast] 隐藏宿主窗口失败：{ex.Message}");
        }
    }

    private void ScheduleReposition()
    {
   // 布局完成后再定位，确保 ActualWidth/ActualHeight 有效。
        Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action)Reposition);
    }

    private void Reposition()
    {
   // 还没测量出尺寸时不要定位：否则会把窗口钉到工作区右下角之外（宽高为 0 时 Left/Top 会算到屏幕外），
   // 之后尺寸变大了位置却是旧的。等 SizeChanged 再来一次即可。
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var wa = SystemParameters.WorkArea; // DPI 感知（进程已声明 DPI 感知）
        Left = wa.Right - ActualWidth - 12;
        Top = wa.Bottom - ActualHeight - 12;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
   // 设为工具窗口：即便可见也绝不出现在 Alt-Tab / 任务栏切换列表。
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
