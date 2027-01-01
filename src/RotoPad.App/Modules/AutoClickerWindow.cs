using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;

// WinForms + WPF 共存导致同名类型歧义，此处把常用 WPF 类型显式别名到 WPF 命名空间。
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using Brushes = System.Windows.Media.Brushes;
// WinForms 也有 NumericUpDown，显式指向 RotoPad 自己的控件
using NumericUpDown = RotoPad.App.Controls.NumericUpDown;

namespace RotoPad.App.Modules;

/// <summary>
/// 循环鼠标单击的单一窗口：先显示设置表单（次数 / 间隔 / 鼠标键），用户点「开始」后
/// 切换到右下角运行态（倒计时 + 进度）。不再弹第二个居中窗口。
/// 运行中无取消按钮，按 Esc 或 Q 即时取消（高频轮询 GetAsyncKeyState）。
/// 窗口以 ShowActivated=false 显示，不抢夺焦点，保证用户前台程序持续收到合成单击。
/// </summary>
internal sealed class AutoClickerWindow : Window
{
   /// <summary>用户点击「开始」或「取消」/关闭后由窗口回传给模块的结果。</summary>
    public struct StartResult
    {
        public bool Started;
        public int Count;
        public double Interval;
        public string Button; // left / right / middle
    }

    private readonly StackPanel _settingsPanel;
    private readonly StackPanel _runningPanel;
    private readonly NumericUpDown _countBox;
    private readonly NumericUpDown _intervalBox;
    private readonly ComboBox _buttonCombo;
    private readonly TextBlock _statusTb;
    private readonly TextBlock _errorTb;

    private readonly TaskCompletionSource<StartResult> _startTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool _aborted;

    public AutoClickerWindow(int defCount, double defInterval, string defButtonLabel)
    {
        Title = "循环鼠标单击";
        Width = 320;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Icon = AppIcon.WpfIcon;

        var root = new StackPanel { Margin = new Thickness(16) };

   // ---------- 设置面板 ----------
        _settingsPanel = new StackPanel();

        _countBox = new NumericUpDown
        {
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            Minimum = 1,
            Maximum = 100000, // 明确业务上限，避免超大 double 转 int 饱和成 int.MaxValue 后绕过校验
            Step = 1,
            Kind = NumericInputKind.PositiveInteger, // 循环次数：正整数，步进 1
            ToolTip = "循环次数（1–100000 的整数，步进 1）",
            Value = defCount
        };
        _intervalBox = new NumericUpDown
        {
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            Minimum = 0.05, // 与启动校验一致：最小 0.05 秒
            Step = 0.05,
            Kind = NumericInputKind.PositiveDecimal, // 点击间隔（秒）：正数，可带小数，步进 0.05
            FormatString = "0.####", // 保留至少 4 位小数，避免 0.125 被显示成 0.13 但按原值运行
            Value = defInterval
        };
        _buttonCombo = new ComboBox();
        _buttonCombo.Items.Add("左键");
        _buttonCombo.Items.Add("右键");
        _buttonCombo.Items.Add("中键");
        _buttonCombo.SelectedItem = defButtonLabel;

        _settingsPanel.Children.Add(MakeRow("循环次数", _countBox));
        _settingsPanel.Children.Add(MakeRow("点击间隔（秒）", _intervalBox));
        _settingsPanel.Children.Add(MakeRow("鼠标键", _buttonCombo));

        _settingsPanel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 10),
            Text = "点击「开始」后将在当前光标处自动单击；运行中按 Esc 或 Q 取消。"
        });

        _errorTb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Brushes.Red,
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        _settingsPanel.Children.Add(_errorTb);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var startBtn = new Button { Content = "开始", Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancelBtn = new Button { Content = "取消", Width = 80 };
        startBtn.Click += OnStartClicked;
        cancelBtn.Click += (_, _) => _startTcs.TrySetResult(new StartResult { Started = false });
        btnRow.Children.Add(startBtn);
        btnRow.Children.Add(cancelBtn);
        _settingsPanel.Children.Add(btnRow);

   // ---------- 运行面板（默认隐藏） ----------
        _runningPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _statusTb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        _runningPanel.Children.Add(_statusTb);

        root.Children.Add(_settingsPanel);
        root.Children.Add(_runningPanel);
        Content = root;

        Closed += (_, _) =>
        {
            _aborted = true;
            Logger.Info("[AutoClicker] 窗口已关闭");
            _startTcs.TrySetResult(new StartResult { Started = false });
        };
    }

   /// <summary>等待用户点击「开始」（true）或「取消」/关闭（false）。由 UI 线程完成。</summary>
    public Task<StartResult> WaitForStartAsync() => _startTcs.Task;

   /// <summary>运行窗口被关闭后置 true，模块循环据此中止。</summary>
    public bool IsAborted() => _aborted;

    private void OnStartClicked(object sender, RoutedEventArgs e)
    {
        double countValue = _countBox.Value;
        if (!double.IsFinite(countValue) || countValue < 1 || countValue > 100000)
        {
            ShowError("循环次数必须为 1–100000 的整数");
            return;
        }
        int count = (int)Math.Round(countValue);
        double interval = _intervalBox.Value;
        if (!double.IsFinite(interval) || interval < 0.05)
        {
            ShowError("点击间隔须 ≥ 0.05 秒");
            return;
        }
        string buttonLabel = _buttonCombo.SelectedItem as string ?? "左键";
        string buttonName = buttonLabel switch { "右键" => "right", "中键" => "middle", _ => "left" };
        _errorTb.Visibility = Visibility.Collapsed;
        _startTcs.TrySetResult(new StartResult { Started = true, Count = count, Interval = interval, Button = buttonName });
    }

    private void ShowError(string msg)
    {
        _errorTb.Text = msg;
        _errorTb.Visibility = Visibility.Visible;
    }

    private static DockPanel MakeRow(string label, UIElement control)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };
        var lbl = new TextBlock { Text = label, Width = 96, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(lbl, Dock.Left);
        row.Children.Add(lbl);
        row.Children.Add(control);
        return row;
    }

   /// <summary>切换到右下角运行态（隐藏表单、显示状态文本）。可跨线程调用。</summary>
    public void EnterRunningMode()
    {
        if (Dispatcher.CheckAccess()) DoEnterRunningMode();
        else Dispatcher.Invoke(DoEnterRunningMode);
    }

    private void DoEnterRunningMode()
    {
        _settingsPanel.Visibility = Visibility.Collapsed;
        _runningPanel.Visibility = Visibility.Visible;
   // 面板高度变化后重新贴右下角
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)PositionBottomRight);
    }

    public void ShowCountdown(int remaining, int total, double interval, string buttonLabel)
    {
        if (Dispatcher.CheckAccess()) SetStatus(CountdownMsg(remaining, total, interval, buttonLabel));
        else Dispatcher.Invoke(() => SetStatus(CountdownMsg(remaining, total, interval, buttonLabel)));
    }

    public void ShowProgress(int done, int total, string buttonLabel)
    {
        if (Dispatcher.CheckAccess()) SetStatus(ProgressMsg(done, total, buttonLabel));
        else Dispatcher.Invoke(() => SetStatus(ProgressMsg(done, total, buttonLabel)));
    }

   /// <summary>显示最终结果并在 3 秒后自动关闭窗口（窗口已被用户关闭则跳过）。</summary>
    public void ShowResult(string message)
    {
        Action a = () =>
        {
            SetStatus(message);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) => { timer.Stop(); if (!_aborted) Close(); };
            timer.Start();
        };
        if (Dispatcher.CheckAccess()) a();
        else Dispatcher.Invoke(a);
    }

    private void SetStatus(string s) => _statusTb.Text = s;
    private static string CountdownMsg(int r, int t, double i, string b) =>
        $"{r} 秒后开始自动单击（共 {t} 次，每 {i:0.##} 秒 {b}；按 Esc 或 Q 取消）";
    private static string ProgressMsg(int d, int t, string b) =>
        $"进行中：{d}/{t} 次 {b}（按 Esc 或 Q 取消）";

    private void PositionBottomRight()
    {
        var wa = SystemParameters.WorkArea;
        double w = ActualWidth > 1 ? ActualWidth : Width;
        double h = ActualHeight > 1 ? ActualHeight : 160;
        Left = wa.Right - w - 16;
        Top = wa.Bottom - h - 16;
    }
}
