using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using RotoPad.App.Infrastructure;
using RotoPad.App.ViewModels;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

public partial class ComboEditorWindow : Window, IUnsavedChangesGuard
{
    private readonly ComboEditorViewModel _vm;
    private bool _programmaticSelection;   // 防止循环：VM→View→Event→VM
    public bool HasUnsavedChanges => !_vm.WasSaved && _vm.HasUnsavedChanges;

   // ---------------- 步骤树拖拽 / 快捷键移动状态 ----------------
    private const string StepDragFormat = "RotoPad.StepNode";
    private System.Windows.Point _stepDragStart;
    private StepNode? _stepDragCandidate;
    private StepNode? _stepDragNode;
    private readonly System.Windows.Threading.DispatcherTimer _stepDragScrollTimer =
        new() { Interval = TimeSpan.FromMilliseconds(35) };
    private int _stepDragScrollDir;

    public ComboEditorWindow(ComboEditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;

   // 记住本窗口里**最后获得键盘焦点**的文本框，供「获取选中文本」直接取它的 SelectedText。
   // 原因：点「▶ 运行」时按钮抢走焦点，选中高亮消失，UIA 焦点控件也变成按钮 → 取词必然拿不到；
   // 而 WPF 文本框失焦只是不画高亮，SelectedText 仍在。
        AddHandler(System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler(OnPreviewGotKeyboardFocus), true);

   // ★ 必须用**同一个委托实例**登记与清除：`(Func<string>)ReadOwnSelection` 每次都会新建委托，
   //   ReferenceEquals 永远为 false，导致窗口关闭后这个静态回调还挂着（闭包指着已关闭的窗口）。
        _ownSelectionProvider = ReadOwnSelection;
        RotoPad.App.Infrastructure.InputTargetBridge.OwnWindowSelection = _ownSelectionProvider;
        Closed += (_, _) =>
        {
            if (ReferenceEquals(RotoPad.App.Infrastructure.InputTargetBridge.OwnWindowSelection, _ownSelectionProvider))
            {
                RotoPad.App.Infrastructure.InputTargetBridge.OwnWindowSelection = null;
            }

   // 关窗时停掉还在跑的调试运行
            _vm.CancelRun();
        };

        _vm.RequestClose += (_, _) => Close();

   // 删除含子步骤的容器前确认（用窗口作所有者，确认框不会落到置顶编辑窗后面）
        _vm.ConfirmContainerDelete = (node, descendants) =>
            AppMessageBox.Show(
                this,
                $"「{node.Display}」里包含 {descendants} 个子步骤，删除时会一并移除（可用「撤销删除」或 Ctrl+Z 恢复）。\n\n确定删除吗？",
                "RotoPad",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes;

   // 有未保存的改动时关窗先确认，不再静默丢弃
        Closing += (_, e) =>
        {
            if (_vm.WasSaved || !_vm.HasUnsavedChanges)
            {
                return;
            }

            if (!EditorCloseGuard.ConfirmDiscard(this))
            {
                e.Cancel = true;
            }
        };

   // 拖拽到步骤树上下边缘时自动滚动
        _stepDragScrollTimer.Tick += (_, _) => AutoScrollStepTreeWhileDragging();

   // 监听 VM 属性变化，当 SelectedNode 被外部改变时同步到 TreeView 视觉选择
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_vm.SelectedNode))
            {
                SyncTreeViewSelection();
            }
        };
    }

    private void TreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_programmaticSelection || _vm.IsReorderingTree) return;   // 自己触发 / 上移下移重排中的临时事件，跳过回写
        if (e.NewValue is StepNode node)
        {
            _vm.SelectedNode = node;
        }
    }

   // ---------------- 步骤移动（鼠标拖拽 + Ctrl+方向键） ----------------

    private enum StepDropKind
    {
        Before,
        After,
        Into
    }

    private sealed record StepDropPlan(TreeViewItem Item, FrameworkElement Header, StepDropKind Kind,
        StepNode? NewParent, int InsertIndex);

   /// <summary>
   /// 记录拖拽候选（只记在步骤树内部按下；点展开/折叠箭头等按钮不启动拖拽）。
   /// </summary>
    private void StepsTree_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _stepDragCandidate = null;
        var src = e.OriginalSource as DependencyObject;
        var item = FindStepTreeViewItem(src);
        if (item?.DataContext is not StepNode node) return;
        if (IsInsideButton(src, item)) return;

        _stepDragStart = e.GetPosition(StepsTree);
        _stepDragCandidate = node;
    }

    private void StepsTree_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
        {
            _stepDragCandidate = null;
            return;
        }

        if (_stepDragCandidate is null || _stepDragNode is not null) return;
        var pos = e.GetPosition(StepsTree);
        if (Math.Abs(pos.X - _stepDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _stepDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        StartStepDrag(_stepDragCandidate);
    }

    private void StartStepDrag(StepNode node)
    {
        _stepDragNode = node;
        _stepDragCandidate = null;
        _stepDragScrollDir = 0;
        _stepDragScrollTimer.Start();
        try
        {
            _vm.SelectedNode = node;
            var data = new System.Windows.DataObject(StepDragFormat, "step");
            System.Windows.DragDrop.DoDragDrop(StepsTree, data, System.Windows.DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            Logger.Warn($"步骤拖拽异常：{ex.Message}");
        }
        finally
        {
            _stepDragNode = null;
            _stepDragScrollDir = 0;
            _stepDragScrollTimer.Stop();
            HideStepDropIndicator();
        }
    }

   /// <summary>步骤树获得键盘焦点时：Ctrl+↑/↓ 上下移动，Ctrl+← 移出到上一级，Ctrl+→ 移入上一步骤。</summary>
    private void StepsTree_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;

        switch (e.Key)
        {
            case System.Windows.Input.Key.Up:
                _vm.MoveSelected(-1);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Down:
                _vm.MoveSelected(1);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Left:
                if (!_vm.TryOutdentSelected(out var outReason) && !string.IsNullOrWhiteSpace(outReason))
                {
                    ToastService.Show(outReason!, ToastType.Info, 1600);
                }
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Right:
                if (!_vm.TryIndentSelected(out var inReason) && !string.IsNullOrWhiteSpace(inReason))
                {
                    ToastService.Show(inReason!, ToastType.Info, 1600);
                }
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Z:
   // Ctrl+Z：撤销最近一次删除（文本输入框里仍是文本框自己的撤销，因为这里只处理步骤树焦点）
                if (_vm.UndoDelete())
                {
                    ToastService.Show("已撤销删除", ToastType.Info, 1200);
                }
                e.Handled = true;
                break;
        }
    }

    private void StepsTree_DragOver(object? sender, System.Windows.DragEventArgs e)
    {
        if (_stepDragNode is null)
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(StepsTree);
        UpdateStepDragAutoScroll(pos);
        var plan = ComputeStepDropPlan(_stepDragNode, pos);
        if (plan is null)
        {
            HideStepDropIndicator();
            e.Effects = System.Windows.DragDropEffects.None;
        }
        else
        {
            ShowStepDropIndicator(plan);
            e.Effects = System.Windows.DragDropEffects.Move;
        }

        e.Handled = true;
    }

    private void StepsTree_Drop(object? sender, System.Windows.DragEventArgs e)
    {
        var node = _stepDragNode;
        if (node is null)
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var plan = ComputeStepDropPlan(node, e.GetPosition(StepsTree));
        HideStepDropIndicator();
        _stepDragScrollDir = 0;
        if (plan is not null && _vm.MoveStep(node, plan.NewParent, plan.InsertIndex))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
   // 拖拽改变层级后容器可能重建，待布局完成再同步一次选中并滚入视野
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                SyncTreeViewSelection();
            }));
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void StepsTree_DragLeave(object? sender, System.Windows.DragEventArgs e)
    {
        var p = e.GetPosition(StepsTree);
        if (p.X < 0 || p.Y < 0 || p.X > StepsTree.ActualWidth || p.Y > StepsTree.ActualHeight)
        {
            _stepDragScrollDir = 0;
            HideStepDropIndicator();
        }
    }

    private StepDropPlan? ComputeStepDropPlan(StepNode dragNode, System.Windows.Point pos)
    {
        var hit = StepsTree.InputHitTest(pos) as DependencyObject;
        var item = FindStepTreeViewItem(hit);
        if (item?.DataContext is not StepNode target) return null;

        var header = item.Template.FindName("PART_Header", item) as FrameworkElement ?? item;
        var headerOrigin = header.TranslatePoint(new System.Windows.Point(0, 0), StepsTree);
        double headerH = header.ActualHeight > 0 ? header.ActualHeight : item.ActualHeight;
        if (headerH <= 0) return null;

        double ratio = (pos.Y - headerOrigin.Y) / headerH;
        ratio = Math.Max(0, Math.Min(1, ratio));

        StepDropKind kind;
        StepNode? newParent;
        int insertIndex;
        if (_vm.IsContainerStep(target) && ratio > 0.25 && ratio < 0.75)
        {
   // 悬停容器标题中部：移入该容器子项末尾
            kind = StepDropKind.Into;
            newParent = target;
            insertIndex = target.Children.Count;
        }
        else
        {
            var siblings = target.Parent is null
                ? (System.Collections.IList)_vm.Roots
                : target.Parent.Children;
            int targetIdx = siblings.IndexOf(target);
            if (targetIdx < 0) return null;
            if (ratio < 0.5)
            {
                kind = StepDropKind.Before;
                newParent = target.Parent;
                insertIndex = targetIdx;
            }
            else
            {
                kind = StepDropKind.After;
                newParent = target.Parent;
                insertIndex = targetIdx + 1;
            }
        }

        if (!_vm.CanMoveStep(dragNode, newParent, insertIndex)) return null;
        return new StepDropPlan(item, header, kind, newParent, insertIndex);
    }

    private void ShowStepDropIndicator(StepDropPlan plan)
    {
        var headerOrigin = plan.Header.TranslatePoint(new System.Windows.Point(0, 0), DropOverlay);
        double x = Math.Max(0, headerOrigin.X);
        double w = Math.Max(40, plan.Header.ActualWidth);

        if (plan.Kind == StepDropKind.Into)
        {
            System.Windows.Controls.Canvas.SetLeft(DropIntoBox, Math.Max(0, x - 2));
            System.Windows.Controls.Canvas.SetTop(DropIntoBox, Math.Max(0, headerOrigin.Y - 1));
            DropIntoBox.Width = w + 4;
            DropIntoBox.Height = Math.Max(18, plan.Header.ActualHeight) + 2;
            DropIntoBox.Visibility = Visibility.Visible;
            DropLine.Visibility = Visibility.Collapsed;
            return;
        }

        double y;
        if (plan.Kind == StepDropKind.Before)
        {
            y = headerOrigin.Y - 1;
        }
        else if (plan.Item.DataContext is StepNode target && _vm.IsContainerStep(target))
        {
   // 容器下方：显示在其整个子树底部（落点为父级中该容器之后）
            var bottom = plan.Item.TranslatePoint(new System.Windows.Point(0, plan.Item.ActualHeight), DropOverlay);
            y = bottom.Y - 1;
        }
        else
        {
            y = headerOrigin.Y + plan.Header.ActualHeight - 1;
        }

        System.Windows.Controls.Canvas.SetLeft(DropLine, x);
        System.Windows.Controls.Canvas.SetTop(DropLine, Math.Max(0, y));
        DropLine.Width = w;
        DropLine.Visibility = Visibility.Visible;
        DropIntoBox.Visibility = Visibility.Collapsed;
    }

    private void HideStepDropIndicator()
    {
        DropLine.Visibility = Visibility.Collapsed;
        DropIntoBox.Visibility = Visibility.Collapsed;
    }

    private void UpdateStepDragAutoScroll(System.Windows.Point pos)
    {
        const double edge = 26;
        if (pos.Y < edge) _stepDragScrollDir = -1;
        else if (pos.Y > StepsTree.ActualHeight - edge) _stepDragScrollDir = 1;
        else _stepDragScrollDir = 0;
    }

    private void AutoScrollStepTreeWhileDragging()
    {
        if (_stepDragNode is null || _stepDragScrollDir == 0) return;
        var sv = FindVisualChild<ScrollViewer>(StepsTree);
        if (sv is null || sv.ScrollableHeight <= 0.5) return;
        double target = Math.Max(0, Math.Min(sv.ScrollableHeight, sv.VerticalOffset + _stepDragScrollDir * 14));
        if (Math.Abs(target - sv.VerticalOffset) < 0.5) return;
        sv.ScrollToVerticalOffset(target);
   // 滚动后原落点指示位置失效，等下一次 DragOver 重新计算
        HideStepDropIndicator();
    }

    private static TreeViewItem? FindStepTreeViewItem(DependencyObject? source)
    {
        var cur = source;
        while (cur is not null)
        {
            if (cur is TreeViewItem tvi) return tvi;
            cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private static bool IsInsideButton(DependencyObject? source, DependencyObject stopAt)
    {
        var cur = source;
        while (cur is not null && !ReferenceEquals(cur, stopAt))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
            cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

   // ---------------- 无边框圆角窗体：拖动 / 最小化 / 最大化 / 关闭 ----------------

    private bool _pendingRestoreDrag;
    private System.Windows.Point _dragStartPoint;

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
   // 双击标题栏：最大化 / 还原
        if (e.ClickCount == 2)
        {
            _pendingRestoreDrag = false;
            if (sender is UIElement bar0 && bar0.IsMouseCaptured)
            {
                bar0.ReleaseMouseCapture();
            }
            ToggleMaximize();
            return;
        }

   // 点在标题栏里的按钮/文本输入等交互控件上不触发拖动
        if (IsInteractiveElement(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            if (_isMaximized)
            {
   // 最大化状态下：单击不还原（否则双击最大化后轻轻一点就弹回普通窗口）；
   // 只有按住并实际拖动超过系统阈值时才还原并随鼠标移动。
                _pendingRestoreDrag = true;
                _dragStartPoint = e.GetPosition((IInputElement)sender);
                (sender as UIElement)?.CaptureMouse();
                return;
            }

            try
            {
                DragMove();
            }
            catch
            {
   // 极少数状态下（如窗口正在关闭）DragMove 可能抛异常，忽略
            }
        }
    }

    private void TitleBar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pendingRestoreDrag || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition((IInputElement)sender);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _pendingRestoreDrag = false;
        if (sender is UIElement bar && bar.IsMouseCaptured)
        {
            bar.ReleaseMouseCapture();
        }

        RestoreFromMaximized();
        try
        {
            DragMove();
        }
        catch
        {
   // 忽略
        }
    }

    private void TitleBar_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _pendingRestoreDrag = false;
        if (sender is UIElement bar && bar.IsMouseCaptured)
        {
            bar.ReleaseMouseCapture();
        }
    }

    private void TitleBar_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _pendingRestoreDrag = false;
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase ||
                source is System.Windows.Controls.Primitives.TextBoxBase ||
                source is System.Windows.Controls.ComboBox ||
                source is System.Windows.Controls.CheckBox ||
                source is System.Windows.Controls.Primitives.ScrollBar)
            {
                return true;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseWindow_Click(object? sender, RoutedEventArgs e) => Close();

    private bool _isMaximized;
    private bool _hasRestoreRect;
    private RECT _restoreRect;

    private void ToggleMaximize()
    {
        if (_isMaximized)
        {
            RestoreFromMaximized();
        }
        else
        {
            MaximizeToWorkArea();
        }
    }

   /// <summary>
   /// 自管最大化：不用 WindowState.Maximized（无边框 + AllowsTransparency 下 WPF 按整屏算尺寸，
   /// 会盖住任务栏、底部内容被裁；多显示器/不同 DPI 还容易算偏），改为用 Win32 物理像素坐标
   /// 直接把窗口摆到当前显示器的工作区（MonitorFromWindow 取所在屏的 rcWork），主屏/副屏一致生效。
   /// </summary>
    private void MaximizeToWorkArea()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!_isMaximized && GetWindowRect(hwnd, out RECT cur))
        {
            _restoreRect = cur;
            _hasRestoreRect = true;
        }

        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
        {
            return;
        }

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi))
        {
            return;
        }

        RECT work = mi.rcWork;
        SetWindowPos(hwnd, IntPtr.Zero, work.Left, work.Top,
            Math.Max(1, work.Right - work.Left), Math.Max(1, work.Bottom - work.Top),
            SWP_NOZORDER | SWP_NOACTIVATE);

        _isMaximized = true;
        ApplyMaximizedVisuals(true);
    }

    private void RestoreFromMaximized()
    {
        _isMaximized = false;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && _hasRestoreRect)
        {
            SetWindowPos(hwnd, IntPtr.Zero, _restoreRect.Left, _restoreRect.Top,
                Math.Max(1, _restoreRect.Right - _restoreRect.Left),
                Math.Max(1, _restoreRect.Bottom - _restoreRect.Top),
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        ApplyMaximizedVisuals(false);
    }

    private void ApplyMaximizedVisuals(bool maximized)
    {
        if (FindName("FrameBorder") is Border frame)
        {
            frame.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(12);
        }

        if (FindName("HeaderCard") is Border header)
        {
            header.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(12, 12, 0, 0);
        }

        if (FindName("LogCard") is Border log)
        {
            log.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(0, 0, 10, 10);
        }

        if (FindName("MaxRestoreButton") is System.Windows.Controls.Button maxBtn)
        {
   // 与系统标题栏一致的 Segoe MDL2 图标：E922 最大化（单层方框）/ E923 还原（双层方框）
            maxBtn.Content = maximized ? "\uE923" : "\uE922";
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
   // 系统级最大化（Win+↑ / 拖到屏幕顶部 / 系统菜单）也转成自管工作区最大化，避免落回 WPF 默认整屏尺寸。
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isMaximized)
                {
                    MaximizeToWorkArea();
                }
            }));
        }
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);

   /// <summary>“图标…”按钮：选图片或程序（exe/dll/lnk），提取其图标并存入图标库（Data/icons）。</summary>
    private void BrowseIcon_Click(object? sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.OpenFileDialog
        {
            Filter = "图片/SVG/程序|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.gif;*.webp;*.svg;*.exe;*.dll;*.lnk|图片/SVG 文件|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.gif;*.webp;*.svg|可执行文件|*.exe;*.dll;*.lnk|所有文件|*.*",
            Title = "选择图标（图片 / SVG / 程序，将导入或提取图标）"
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            var saved = IconStore.ImportFromFile(dlg.FileName);
            if (saved is not null)
            {
                _vm.Icon = saved;
            }
        }
    }

   /// <summary>"图标库"按钮：打开图标管理面板（单选模式），把选中的库内图标路径写回 VM。</summary>
    private void PickFromLibrary_Click(object? sender, RoutedEventArgs e)
    {
        var dlg = new IconManagerWindow(pickMode: true);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && dlg.SelectedRelativePath is not null)
        {
            _vm.Icon = dlg.SelectedRelativePath;
        }
    }

   /// <summary>
   /// 将 VM.SelectedNode 同步到 TreeView 的视觉选择。
   /// 当 SelectedNode 被 VM 内部逻辑（如删除后自动选中）改变时调用，
   /// 确保 TreeView 选中对应节点，避免"VM 有选择但视图没选"导致按钮禁用。
   /// </summary>
   /// <summary>本窗口里最后获得键盘焦点的文本框（取词时读它的选区）。</summary>
    private System.Windows.Controls.TextBox? _lastFocusedTextBox;

   /// <summary>登记到 InputTargetBridge 的委托实例（关闭时要按同一个实例清除）。</summary>
    private readonly Func<string>? _ownSelectionProvider;

    private void OnPreviewGotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is System.Windows.Controls.TextBox tb)
        {
            _lastFocusedTextBox = tb;
        }
    }

   /// <summary>读本窗口内选中的文字（没有就返回空串）。</summary>
    private string ReadOwnSelection()
    {
   // **只有本窗口真的是前台窗口**时才用它的选区。
   // WPF 的 `SelectedText` 在失焦后会一直留着，`IsActive` 又可能滞后；
   // 不判断的话：在编辑器里选过一次（如“搜索”），之后在别的程序选中新文字再跑动作，仍会返回那条旧文字。
        if (!IsVisible)
        {
            return string.Empty;
        }

        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || RotoPad.App.Infrastructure.NativeMethods.GetForegroundWindow() != hwnd)
            {
                return string.Empty;
            }
        }
        catch
        {
            return string.Empty;
        }

        var tb = _lastFocusedTextBox;
        return tb is not null && !string.IsNullOrEmpty(tb.SelectedText) ? tb.SelectedText : string.Empty;
    }

    private void SyncTreeViewSelection()
    {
        var tree = FindName("StepsTree") as System.Windows.Controls.TreeView;
        if (tree is null || _vm.SelectedNode is null) return;

        _programmaticSelection = true;
        try
        {
   // 上移/下移会 Remove+Insert 重建容器，先强制布局，保证新位置的 TreeViewItem 已生成。
            tree.UpdateLayout();
   // 遍历 TreeViewItems 找到匹配的节点并选中
            SelectTreeViewItem(tree, _vm.SelectedNode);
        }
        finally
        {
            _programmaticSelection = false;
        }
    }

   /// <summary>
   /// 参数行「ƒ」按钮：弹出表达式引擎函数列表，点击某一项复制到剪贴板。
   /// 列表来自 Core 的 ExpressionFunctionCatalog（与引擎内置函数同源）。
   /// </summary>
    private void ExpressionHelp_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;

   // 函数列表较长，按按钮所在屏幕位置选择向上/向下弹出并限制最大高度，
   // 配合 ContextMenu 模板内的 ScrollViewer，避免贴近屏幕边缘时被截断。
        var placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        double maxHeight = 420;
        try
        {
            var p = fe.PointToScreen(new System.Windows.Point(0, 0));
            var bottomPx = p.Y + fe.ActualHeight * System.Windows.Media.VisualTreeHelper.GetDpi(fe).DpiScaleY;
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)p.X, (int)bottomPx));
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(fe);
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            double workTop = screen.WorkingArea.Top / scaleY;
            double workBottom = screen.WorkingArea.Bottom / scaleY;
            double topDip = p.Y / scaleY;
            double bottomDip = bottomPx / scaleY;
            double spaceBelow = workBottom - bottomDip - 8;
            double spaceAbove = topDip - workTop - 8;
            if (spaceBelow < 260 && spaceAbove > spaceBelow)
            {
                placement = System.Windows.Controls.Primitives.PlacementMode.Top;
                maxHeight = spaceAbove;
            }
            else
            {
                maxHeight = spaceBelow;
            }
        }
        catch
        {
   // 取屏幕信息失败时退回默认高度，模板内滚动仍生效
        }

        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = fe,
            Placement = placement,
            MaxHeight = Math.Max(180, Math.Min(440, maxHeight))
        };

        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "表达式函数（点击复制）", IsEnabled = false });

        foreach (var (title, copy) in ExpressionFunctionCatalog.SyntaxHints)
        {
            string snippet = copy;
            var mi = new System.Windows.Controls.MenuItem { Header = title, ToolTip = $"点击复制：{snippet}" };
            mi.Click += (_, _) => CopySnippet(snippet, title);
            menu.Items.Add(mi);
        }

        menu.Items.Add(new System.Windows.Controls.Separator());

        foreach (var f in ExpressionFunctionCatalog.Functions)
        {
            var info = f;
            var mi = new System.Windows.Controls.MenuItem
            {
                Header = $"{info.Signature}  —  {info.Description}",
                ToolTip = $"示例：{info.Example}\n点击复制：{info.CopyText}"
            };
            ToolTipService.SetInitialShowDelay(mi, 300);
            ToolTipService.SetShowDuration(mi, 60000);
            mi.Click += (_, _) => CopySnippet(info.CopyText, info.Signature);
            menu.Items.Add(mi);
        }

        menu.IsOpen = true;
    }

    private static void CopySnippet(string text, string display)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            ToastService.Show($"已复制：{display}", ToastType.Success, 1600);
        }
        catch (Exception ex)
        {
            ToastService.Show($"复制失败：{ex.Message}", ToastType.Warning, 2200);
        }
    }

    private static bool SelectTreeViewItem(ItemsControl parent, object target)
    {
        foreach (var item in parent.Items)
        {
            var tvi = parent.ItemContainerGenerator.ContainerFromItem(item) as System.Windows.Controls.TreeViewItem;
            if (tvi is null) continue;

            if (ReferenceEquals(item, target))
            {
                tvi.IsSelected = true;
                tvi.BringIntoView();
                return true;
            }

            if (SelectTreeViewItem(tvi, target))
                return true;
        }
        return false;
    }

   // ---------------- 变量表交互 ----------------

    private void QueueVariablesRefresh()
    {
   // CellEditEnding / RowEditEnding 触发时绑定尚未写回数据源，延后到提交完成后再同步变量表
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => _vm.RefreshVariablesFromEditor()));
    }

    private void VariablesGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        QueueVariablesRefresh();
    }

    private void VariablesGrid_RowEditEnding(object? sender, DataGridRowEditEndingEventArgs e)
    {
        QueueVariablesRefresh();
    }

   /// <summary>
   /// 鼠标落在变量表格区域时也能滚动属性区外层滚动条：
   /// 表格自身纵向可滚动且未到边界时由 DataGrid 滚动；否则把滚轮转发给外层 ScrollViewer。
   /// （原 DataGrid 内部 ScrollViewer 位于整个属性面板内，会吞掉滚轮导致“变量区域滚不动”。）
   /// </summary>
    private void VariablesGrid_PreviewMouseWheel(object? sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (e.Handled) return;

        var inner = FindVisualChild<ScrollViewer>(VariablesGrid);
        bool innerCanScroll = inner is not null && inner.ScrollableHeight > 0.5 &&
            ((e.Delta < 0 && inner.VerticalOffset < inner.ScrollableHeight - 0.5) ||
             (e.Delta > 0 && inner.VerticalOffset > 0.5));
        if (innerCanScroll) return;

        var outer = FindVisualParent<ScrollViewer>(VariablesGrid);
        if (outer is null || outer.ScrollableHeight <= 0.5) return;

        double delta = -e.Delta / 3.0;   // 120 → 40px
        outer.ScrollToVerticalOffset(Math.Clamp(outer.VerticalOffset + delta, 0, outer.ScrollableHeight));
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) return t;
            var found = FindVisualChild<T>(child);
            if (found is not null) return found;
        }
        return null;
    }

    private static T? FindVisualParent<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            node = System.Windows.Media.VisualTreeHelper.GetParent(node);
            if (node is T t) return t;
        }
        return null;
    }
}
