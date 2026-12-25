using System;
using System.Windows.Forms;

namespace RotoPad.App.Services;

/// <summary>
/// 基于 System.Windows.Forms.NotifyIcon 的托盘（零 NuGet 依赖）。
/// 后续如需更现代的 WPF 原生托盘，可替换为 H.NotifyIcon.Wpf。
/// </summary>
public class WinFormsTrayService : ITrayService, IDisposable
{
    private readonly NotifyIcon _icon;

    public event EventHandler? SettingsClicked;

    public event EventHandler? ExitClicked;

    public event EventHandler? ExportClicked;

    public event EventHandler? ImportClicked;

    public event EventHandler? RecycleBinClicked;

    public event EventHandler? BackupClicked;

    public event EventHandler? RestoreClicked;

    public event EventHandler? FloatingButtonsClicked;

    public event EventHandler? StopActionsClicked;

    public WinFormsTrayService()
    {
        System.Drawing.Icon? trayIcon = null;
        try
        {
   // 优先使用本程序嵌入的图标。
            var exe = Environment.ProcessPath;
            if (exe is not null && System.IO.File.Exists(exe))
            {
                trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch
        {
            trayIcon = null;
        }

        _icon = new NotifyIcon
        {
            Icon = trayIcon ?? System.Drawing.SystemIcons.Application,
            Text = "RotoPad",
            Visible = true
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("设置", null, (_, _) => SettingsClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("停止所有动作", null, (_, _) => StopActionsClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("导出动作…", null, (_, _) => ExportClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("导入动作…", null, (_, _) => ImportClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("动作回收站…", null, (_, _) => RecycleBinClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("备份配置…", null, (_, _) => BackupClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("恢复配置…", null, (_, _) => RestoreClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("悬浮按钮管理…", null, (_, _) => FloatingButtonsClicked?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitClicked?.Invoke(this, EventArgs.Empty));
        _icon.ContextMenuStrip = menu;

        _icon.DoubleClick += (_, _) => SettingsClicked?.Invoke(this, EventArgs.Empty);
    }

    public void Show() => _icon.Visible = true;

    public void Hide() => _icon.Visible = false;

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = message;
            _icon.BalloonTipIcon = icon;
            _icon.ShowBalloonTip(3000);
        }
        catch
        {
   // 气泡提示失败不应影响主程序（某些环境不支持托盘气泡）
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
