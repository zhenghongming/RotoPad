using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 剪贴板变化事件源（设计文档 §23.7 / ）：用 Win32 <c>AddClipboardFormatListener</c>
/// 监听 <c>WM_CLIPBOARDUPDATE</c>。需要一个消息泵窗口，故通过 WPF <see cref="System.Windows.Interop.HwndSource"/>
/// 创建隐藏窗口并挂接 WndProc（须在 UI 线程 Start）。
/// 输出：<c>format</c>（Text/Files/Bitmap/Unknown）、<c>text</c>（仅 Text 时填，便于条件过滤/参数插值）、
/// <c>processName</c>（当前拥有剪贴板的进程名，不含 .exe；无人拥有/进程已退出时为空串，便于按来源程序过滤）。
/// 本程序自己写剪贴板不产生事件（见 <see cref="IsOwnWrite"/>）。
/// 启动失败（如无 UI 线程）会被外层的 EventTriggerEngine 捕获并降级，不会拖垮其它事件源。
/// </summary>
public sealed class ClipboardChangedSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.ClipboardChanged;

    private System.Windows.Interop.HwndSource? _hwndSource;
    private bool _registered;

    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int SW_HIDE = 0;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardOwner();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public override void Start()
    {
        try
        {
            var parameters = new System.Windows.Interop.HwndSourceParameters("RotoPadClipboardListener")
            {
                Width = 1,
                Height = 1
            };
            _hwndSource = new System.Windows.Interop.HwndSource(parameters);
            _hwndSource.AddHook(WndProc);
            _registered = AddClipboardFormatListener(_hwndSource.Handle);
            if (_registered)
            {
                ShowWindow(_hwndSource.Handle, SW_HIDE);
            }
            else
            {
                Logger.Warn("ClipboardChangedSource：AddClipboardFormatListener 返回 false");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "ClipboardChangedSource 启动失败（需要 UI 线程与消息泵）");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            handled = true;
            try
            {
   // 本程序自己写剪贴板（粘贴流程的写入与还原、「设置剪贴板」模块、截图入库等）不算「剪贴板变化」：
   // 否则粘贴一次会触发两次规则，而且「变化 → 处理 → 写回剪贴板」这类规则会无限自触发。
                if (IsOwnWrite())
                {
                    return IntPtr.Zero;
                }

                var format = DetectFormat();
                Raise(ctx =>
                {
                    ctx.Output["format"] = format;
                    if (format == "Text")
                    {
                        try { ctx.Output["text"] = System.Windows.Clipboard.GetText(); }
                        catch { /* 剪贴板被其它进程锁定时读取可能失败，忽略 */ }
                    }
                    ctx.Output["processName"] = GetClipboardOwnerProcessName();
                });
            }
            catch
            {
   // 单个事件处理失败不影响监听
            }
        }

        return IntPtr.Zero;
    }

   /// <summary>探测当前剪贴板内容的主格式（按 文件列表 &gt; 图像 &gt; 文本 的优先级）。</summary>
    private static string DetectFormat()
    {
        try
        {
            if (System.Windows.Clipboard.ContainsFileDropList()) return "Files";
            if (System.Windows.Clipboard.ContainsImage()) return "Bitmap";
            if (System.Windows.Clipboard.ContainsText()) return "Text";
        }
        catch
        {
   // 剪贴板被其它进程锁定/无内容时访问会抛，忽略
        }

        return "Unknown";
    }

   /// <summary>
   /// 这次剪贴板变化是否由本程序写入：剪贴板所有者是本进程的窗口，或正处在刚由本程序写入的时间窗内
   /// （<see cref="ClipboardSelfWrite"/>，兜住所有者窗口不属于本进程的写入方式）。
   /// </summary>
    private static bool IsOwnWrite()
    {
        if (ClipboardSelfWrite.IsRecent)
        {
            return true;
        }

        try
        {
            IntPtr owner = GetClipboardOwner();
            if (owner == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(owner, out uint pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch
        {
            return false;
        }
    }

   /// <summary>取当前拥有剪贴板的进程名（不含 .exe）。无人拥有或进程已退出时返回空串。</summary>
    private static string GetClipboardOwnerProcessName()
    {
        try
        {
            IntPtr owner = GetClipboardOwner();
            if (owner == IntPtr.Zero) return string.Empty;
            GetWindowThreadProcessId(owner, out uint pid);
            if (pid == 0) return string.Empty;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    public override void Dispose()
    {
        if (_hwndSource is not null)
        {
            try
            {
                if (_registered) RemoveClipboardFormatListener(_hwndSource.Handle);
            }
            catch { /* ignore */ }

            try { _hwndSource.Dispose(); }
            catch { /* ignore */ }

            _hwndSource = null;
            _registered = false;
        }

        base.Dispose();
    }
}
