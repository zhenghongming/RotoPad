using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;

namespace RotoPad.App.Views;

/// <summary>
/// 启动时自动检查到新版本后的自定义提醒窗（替代系统托盘气泡）：
/// 显示新版本号与「立即更新」按钮，可手动关闭，或 15 秒倒计时结束自动关闭。
/// 点击立即更新后在同一窗口内显示下载进度并自动完成替换与重启。
/// </summary>
public partial class UpdateNotificationWindow : Window
{
    private const int CountdownSeconds = 15;

    private readonly UpdateInfo _info;
    private readonly string _currentVersion;
    private readonly DispatcherTimer _countdownTimer;
    private int _secondsLeft = CountdownSeconds;
    private CancellationTokenSource? _cts;
    private bool _isUpdating;

    public UpdateNotificationWindow(UpdateInfo info, string currentVersion)
    {
        InitializeComponent();
        UiTheme.Enable(this);
        Icon = AppIcon.WpfIcon;
        _info = info;
        _currentVersion = currentVersion;

        NewVersionText.Text = "v" + info.DisplayVersion;
        CurrentVersionText.Text = $"当前 v{currentVersion}";
        bool hasAsset = !string.IsNullOrWhiteSpace(info.AssetDownloadUrl);
        UpdateButton.Content = hasAsset ? "立即更新" : "前往下载";
        UpdateButton.ToolTip = hasAsset
            ? "下载新版本并自动替换、重启 RotoPad"
            : "该版本未提供自动更新包，点击打开 Release 页面手动下载";

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                _countdownTimer.Stop();
                Close();
                return;
            }
            CountdownText.Text = $"{_secondsLeft} 秒后自动关闭";
        };

        Loaded += (_, _) =>
        {
            // 贴近工作区右下角（任务栏上方），不抢焦点
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 8;
            Top = wa.Bottom - ActualHeight - 8;
            _countdownTimer.Start();
        };

        Closed += (_, _) =>
        {
            _countdownTimer.Stop();
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        };
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdating) return;

        if (string.IsNullOrWhiteSpace(_info.AssetDownloadUrl))
        {
            _countdownTimer.Stop();
            string url = string.IsNullOrWhiteSpace(_info.ReleaseUrl)
                ? UpdateService.RepositoryUrl + "/releases/latest"
                : _info.ReleaseUrl;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
                Close();
            }
            catch (Exception ex)
            {
                Logger.Warn($"打开 Release 页面失败：{ex.Message}");
                ShowError("无法打开浏览器，请手动访问：" + url);
            }
            return;
        }

   // 与设置页「一键更新」一致：先弹出确认框说明替换与重启（并提醒先保存正在编辑的窗口），同意后再下载
   // 确认框是模态的，但 DispatcherTimer 会在其嵌套消息循环中继续 Tick；必须先停表，否则归零 Close 父窗会让 ShowDialog 卡死
        _countdownTimer.Stop();
        var confirm = new UpdateConfirmWindow(_info, _currentVersion) { Owner = this };
        TransientTopmost.Apply(confirm, this);
        bool? confirmed;
        try
        {
            confirmed = confirm.ShowDialog();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "启动更新提醒：打开确认框失败");
            _countdownTimer.Start();
            ShowError("无法打开更新确认框，请稍后重试。");
            return;
        }
        if (confirmed != true)
        {
            _countdownTimer.Start();
            return;
        }

        _isUpdating = true;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        NormalPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBar.Visibility = Visibility.Visible;
        ProgressBar.IsIndeterminate = true;
        ProgressBar.Value = 0;
        ProgressText.Text = "正在下载更新包…";
        if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush neutral)
        {
            ProgressText.Foreground = neutral;
        }
        ButtonPanel.Visibility = Visibility.Collapsed;

        try
        {
            var progress = new Progress<double>(fraction =>
            {
                if (!IsLoaded) return;
                if (fraction < 0)
                {
                    ProgressBar.IsIndeterminate = true;
                    ProgressText.Text = "正在下载更新包…";
                    return;
                }
                int pct = (int)Math.Round(fraction * 100);
                ProgressBar.IsIndeterminate = false;
                ProgressBar.Value = pct;
                ProgressText.Text = $"正在下载更新包… {pct}%";
            });

            var download = await UpdateService.DownloadAsync(_info, progress, ct);
            if (!IsLoaded) return;

            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 100;
            ProgressText.Text = download.ChecksumVerified
                ? "下载并校验完成，正在准备更新并重启…"
                : "下载完成（发布未提供哈希校验值），正在准备更新并重启…";

            if (System.Windows.Application.Current is App updateApp
                && !updateApp.TryCloseDirtyEditorsForUpdate(out string? blockedTitle))
            {
                ShowError($"已取消更新：「{blockedTitle}」有未保存的修改，请先保存并关闭后再点「重试」。");
                return;
            }

            _ = UpdateService.StartUpdater(download.ZipPath);
            Logger.Info($"启动更新提醒：已下载 {download.ZipPath}，准备退出以替换文件");
            (System.Windows.Application.Current as App)?.ShutdownForUpdate();
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded) Close();
        }
        catch (UpdateException ex)
        {
            ShowError("更新失败：" + ex.Message);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "启动更新提醒：一键更新失败");
            ShowError("更新失败，请稍后重试或前往 GitHub 手动下载。");
        }
    }

    private void ShowError(string message)
    {
        _isUpdating = false;
        _cts?.Dispose();
        _cts = null;

        NormalPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBar.Visibility = Visibility.Collapsed;
        ProgressText.Text = message;
        if (TryFindResource("DangerBrush") is System.Windows.Media.Brush danger)
        {
            ProgressText.Foreground = danger;
        }

        ButtonPanel.Visibility = Visibility.Visible;
        DismissButton.Content = "关闭";
        UpdateButton.IsEnabled = true;
        UpdateButton.Content = "重试";
    }
}
