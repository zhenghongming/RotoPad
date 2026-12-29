using System;
using System.Windows;
using RotoPad.App.Infrastructure;

namespace RotoPad.App;

/// <summary>
/// 快捷动作面板在“钉住 / 打开其它窗口 / 弹出对话框”时的生命周期与层级协调。
/// <para>
/// 约定：
/// 1. 面板钉住（IsPinned）且可见时，打开设置/分组管理/动作编辑器/快捷键捕获等都不再隐藏面板，
///    只临时让出置顶位，让新窗口/对话框显示在面板之上；关闭后自动恢复面板置顶。
/// 2. 面板未钉住时保持旧行为：打开这些窗口/对话框前先隐藏面板。
/// 3. 面板始终是置顶工具窗，但任何临时置顶的对话框（如删除确认）都必须盖在它上面。
/// </para>
/// </summary>
public partial class App
{
    /// <summary>当前由面板发起、仍处于模态中的对话框层数（用于延后恢复面板置顶）。</summary>
    private int _panelDialogDepth;

    private sealed class PanelDialogScope : IDisposable
    {
        private App? _owner;

        public PanelDialogScope(App owner) => _owner = owner;

        public void Dispose()
        {
            var owner = _owner;
            _owner = null;
            owner?.EndPanelDialogScope();
        }
    }

    /// <summary>
    /// 从面板发起模态对话框时使用：
    /// 未钉住且 <paramref name="hideWhenUnpinned"/> 为 true 时先隐藏面板（保持旧行为）；
    /// 钉住时保留面板可见，但临时取消置顶，避免对话框被置顶面板压在后面。
    /// </summary>
    private PanelDialogScope BeginPanelDialogScope(bool hideWhenUnpinned = true)
    {
        if (_panel is { IsVisible: true } panel && !panel.IsPinned && hideWhenUnpinned)
        {
            panel.Hide();
        }

        _panelDialogDepth++;
        UpdatePanelTopmostForOtherWindows();
        return new PanelDialogScope(this);
    }

    private void EndPanelDialogScope()
    {
        if (_panelDialogDepth > 0) _panelDialogDepth--;
        UpdatePanelTopmostForOtherWindows();
    }

    /// <summary>
    /// 打开二级管理窗口（设置 / 分组管理 / 图标管理等）前的面板处理：
    /// 未钉住 → 隐藏；钉住 → 保持可见，由 <see cref="UpdatePanelTopmostForOtherWindows"/> 临时让出置顶。
    /// </summary>
    private void HidePanelForExternalWindow()
    {
        if (_panel is null) return;
        if (!_panel.IsPinned)
        {
            _panel.Hide();
        }
    }

    /// <summary>
    /// 根据当前是否存在其它 RotoPad 窗口/面板模态框，决定面板是否保持置顶。
    /// 有其它窗口时取消置顶（让其显示在面板之上），全部关闭后恢复置顶。
    /// </summary>
    private void UpdatePanelTopmostForOtherWindows()
    {
        if (_panel is null || !_panel.IsVisible) return;

        bool suppressed = _panelDialogDepth > 0 || _activeSecondaryWindow is not null;
        bool wantTopmost = !suppressed;

        if (_panel.Topmost != wantTopmost)
        {
            _panel.Topmost = wantTopmost;
        }

        if (wantTopmost)
        {
            // Topmost 属性已是 true 时 WPF 不会重复下发 SetWindowPos；显式补一次，
            // 确保被临时取消过的置顶位能够真正恢复。
            var hwnd = new System.Windows.Interop.WindowInteropHelper(_panel).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd, new IntPtr(NativeMethods.HWND_TOPMOST), 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }
    }

    /// <summary>面板可见时就地刷新其视图模型（供分组管理窗口实时改动时调用）。</summary>
    private void RefreshPanelIfVisible()
    {
        if (_panel is { IsVisible: true })
        {
            RefreshPanel();
        }
    }

    /// <summary>面板发起的对话框（动作编辑器 / 快捷键捕获等）的 Owner：优先已打开的二级窗口，其次面板。</summary>
    private Window? GetPanelActionDialogOwner()
        => _activeSecondaryWindow ?? (Window?)_panel ?? System.Windows.Application.Current?.MainWindow;

    /// <summary>当前是否有其它 RotoPad 窗口（设置/分组管理/浮层/对话框等）处于激活态。</summary>
    private bool IsOtherRotoPadWindowActive()
    {
        var app = System.Windows.Application.Current;
        if (app is null) return false;
        foreach (Window w in app.Windows)
        {
            if (w.IsActive && !ReferenceEquals(w, _panel)) return true;
        }
        return false;
    }
}
