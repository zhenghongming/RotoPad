using System;
using System.Windows;
using RotoPad.App.Views;

namespace RotoPad.App.Infrastructure;

/// <summary>Toast 通知类型（决定左侧图标与配色）。</summary>
public enum ToastType
{
   /// <summary>普通信息（蓝）。</summary>
    Info,

   /// <summary>成功（绿）。</summary>
    Success,

   /// <summary>警告（橙）。</summary>
    Warning,

   /// <summary>错误（红）。</summary>
    Error
}

/// <summary>
/// 轻量 Toast 通知服务：非阻塞、不抢焦点、自动消失的瞬时提示。
/// 纯 WPF 实现，零外部依赖。
///
/// 线程安全：可从任意线程调用，内部自动编组到 Application 的 UI 线程创建/操作宿主窗口。
/// 典型用途：取代阻塞式 <see cref="System.Windows.MessageBox"/> 作为动作执行成功/失败反馈、
/// 扩展模式进出提示等。
/// </summary>
public static class ToastService
{
    private static ToastWindow? _host;
    private static readonly object _gate = new();

   /// <summary>显示一条 Toast。message 为空则忽略；Application 未就绪时静默丢弃。</summary>
   /// <param name="message">提示内容（必填）。</param>
   /// <param name="type">通知类型，默认 Info。</param>
   /// <param name="durationMs">停留毫秒数，默认 3000。</param>
    public static void Show(string message, ToastType type = ToastType.Info, int durationMs = 3000)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        var app = System.Windows.Application.Current;
        if (app?.Dispatcher is not { } disp) return; // 极早阶段（App 尚未就绪）丢弃，不阻塞调用方

        if (disp.CheckAccess())
        {
            ShowCore(message, type, durationMs);
        }
        else
        {
            disp.Invoke(() => ShowCore(message, type, durationMs));
        }
    }

    private static void ShowCore(string message, ToastType type, int durationMs)
    {
        lock (_gate)
        {
            if (_host is null)
            {
                try
                {
                    _host = new ToastWindow();
                    _host.Closed += (_, _) =>
                    {
                        lock (_gate) { _host = null; }
                    };
                    _host.Show();
                }
                catch
                {
   // 窗口创建失败（如会话即将退出）时降级为无提示，避免抛异常影响调用方。
                    _host = null;
                    return;
                }
            }
        }

   // Enqueue 必须在 UI 线程执行（ShowCore 已由 dispatcher 保证），直接调用即可。
        _host.Enqueue(message, type, durationMs);
    }
}
