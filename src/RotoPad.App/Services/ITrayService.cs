using System;
using System.Windows.Forms;

namespace RotoPad.App.Services;

/// <summary>托盘常驻服务。</summary>
public interface ITrayService
{
    event EventHandler? SettingsClicked;

    event EventHandler? ExitClicked;

   /// <summary>导出动作。</summary>
    event EventHandler? ExportClicked;

   /// <summary>导入动作。</summary>
    event EventHandler? ImportClicked;

   /// <summary>打开动作回收站。</summary>
    event EventHandler? RecycleBinClicked;

   /// <summary>备份配置。</summary>
    event EventHandler? BackupClicked;

   /// <summary>恢复配置。</summary>
    event EventHandler? RestoreClicked;

   /// <summary>打开悬浮按钮管理。</summary>
    event EventHandler? FloatingButtonsClicked;

   /// <summary>紧急停止：取消所有正在执行的动作。</summary>
    event EventHandler? StopActionsClicked;

    void Show();

    void Hide();

   /// <summary>在托盘区弹出一个气泡提示（用于组合动作的 Notify 模块）。</summary>
    void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info);
}
