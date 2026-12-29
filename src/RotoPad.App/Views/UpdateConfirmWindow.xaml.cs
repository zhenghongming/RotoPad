using System;
using System.Linq;
using System.Windows;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;

namespace RotoPad.App.Views;

/// <summary>
/// 一键更新确认框：展示当前版本 → 新版本、发布时间、安装包大小与更新说明；
/// 点「立即更新」返回 true，由设置窗口继续下载、校验并重启更新。
/// </summary>
public partial class UpdateConfirmWindow : Window
{
    public UpdateConfirmWindow(UpdateInfo info, string currentVersion)
    {
        InitializeComponent();
        Icon = AppIcon.WpfIcon;

        NewVersionText.Text = "v" + info.DisplayVersion;
        CurrentVersionText.Text = $"当前 v{currentVersion}";

        string published = info.PublishedAt.HasValue
            ? "发布于 " + info.PublishedAt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
            : string.Empty;
        string size = info.AssetSize > 0
            ? $"安装包 {FormatSize(info.AssetSize)}"
            : string.Empty;
        MetaText.Text = string.Join("  ·  ", new[] { published, size }.Where(s => s.Length > 0));
        MetaText.Visibility = MetaText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? "（该版本暂无更新说明）"
            : info.ReleaseNotes;

        if (string.IsNullOrWhiteSpace(info.AssetDownloadUrl))
        {
            ConfirmButton.IsEnabled = false;
            ConfirmButton.Content = "无自动更新包";
            ConfirmButton.ToolTip = "该版本未提供 Windows 更新压缩包，请前往 GitHub 手动下载";
        }
    }

    private static string FormatSize(long bytes)
    {
        double mb = bytes / 1024.0 / 1024.0;
        return mb >= 1 ? $"{mb:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
