using System.Windows;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 编辑器关窗时的「未保存修改」确认，所有带工作副本的编辑窗口共用。
/// <para>
/// 这些编辑器都以克隆方式编辑、只有点「保存」才写回：此前点右上角 × 直接关窗，
/// 改动静默丢弃且没有任何提示。现在窗口的 Closing 里检测到脏数据时弹一个
/// 默认「否」的确认框，选「否」保持窗口打开。
/// </para>
/// </summary>
internal static class EditorCloseGuard
{
    /// <summary>询问是否放弃未保存的修改；返回 true 表示可以关闭。</summary>
    public static bool ConfirmDiscard(Window owner, string subject = "修改")
    {
        var r = AppMessageBox.Show(
            owner,
            $"有尚未保存的{subject}，关闭后将丢失。\n\n确定放弃并关闭吗？",
            "RotoPad",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No);
        return r == System.Windows.MessageBoxResult.Yes;
    }
}
