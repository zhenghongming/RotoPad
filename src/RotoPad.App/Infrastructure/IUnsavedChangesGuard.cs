namespace RotoPad.App.Infrastructure;

/// <summary>
/// 带未保存编辑内容的窗口实现此接口，供一键更新在启动辅助进程前做真实预检。
/// WPF 的 Application.Shutdown 不会因为 Closing 中的 e.Cancel 而中断，因此必须提前显式关闭/确认。
/// </summary>
public interface IUnsavedChangesGuard
{
    bool HasUnsavedChanges { get; }
}
