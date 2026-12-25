using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;

// WinForms + WPF 共存导致同名类型歧义，此处把常用 WPF 类型显式别名到 WPF 命名空间。
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;

namespace RotoPad.App.Modules;

/// <summary>
/// 进度条窗口：跨多个「显示进度条」步骤共享同一个非模态窗口，逐步更新进度。
/// 首次显示时创建，之后仅更新；用户可手动关闭。
/// </summary>
internal sealed class ProgressWindow : Window
{
    private readonly System.Windows.Controls.ProgressBar _bar;
    private readonly TextBlock _titleTb;
    private readonly TextBlock _msgTb;

    public ProgressWindow()
    {
        Title = "进度";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = AppIcon.WpfIcon;

   // 统一无边框圆角外壳（标题栏含标题 + 关闭按钮；背景/文字随界面深浅主题）
        var content = RoundedDialogChrome.Attach(this, "进度", out _titleTb);

        var stack = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        _bar = new System.Windows.Controls.ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Height = 22
        };
        _msgTb = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 10),
            TextWrapping = TextWrapping.Wrap
        };
        var closeBtn = new Button
        {
            Content = "关闭",
            Width = 80,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        closeBtn.Click += (_, _) => Close();

        stack.Children.Add(_bar);
        stack.Children.Add(_msgTb);
        stack.Children.Add(closeBtn);
        content.Children.Add(stack);

   // 修复程序启动后第一次触发的进度条弹框落到后台。
   // 原因：首次创建 WPF 分层窗口耗时较长，且从热键/轮盘/动作面板等非前台入口触发时
   // 容易撞上 Windows 前台锁，Show() 的激活被拦截；本窗口又 ShowInTaskbar=False，
   // 落到其他程序后面后几乎看不见（之后进程已获得过前台权限就会正常）。
   // 复用统一「临时置顶」：显示时先 Topmost 保证可见，Loaded 后空闲时用 FocusHelper
   // 绕过前台锁可靠置前，抢到前台/用户切走即释放 Topmost，不长期遮挡。
        TransientTopmost.Apply(this);
    }

    public void Update(int value, string title, string message)
    {
        Dispatcher.Invoke(() =>
        {
            _bar.Value = Math.Max(0, Math.Min(100, value));
            if (!string.IsNullOrEmpty(title))
            {
                Title = title;
                _titleTb.Text = title;
            }

            _msgTb.Text = message;
        });
    }
}

/// <summary>进度窗口单例管理：保证多次「显示进度条」步骤共享同一窗口，并更新其值。</summary>
internal static class ProgressWindowHelper
{
    private static ProgressWindow? _win;

    public static void ShowOrUpdate(int value, string title, string message)
    {
        if (Application.Current is null)
        {
            return;
        }

        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_win is null || !_win.IsLoaded)
            {
                var w = new ProgressWindow();
   // 用户手动点关闭后清空单例引用，下次重新创建并重新置前
                w.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_win, w))
                    {
                        _win = null;
                    }
                };
                _win = w;
                w.Show(); // 非模态：不阻塞后续步骤
            }

            _win.Update(value, title, message);
        });
    }

    public static void Close()
    {
        if (_win is null)
        {
            return;
        }

        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (_win.IsLoaded)
            {
                _win.Close();
            }

            _win = null;
        });
    }
}

/// <summary>显示/更新进度条（非阻塞）。value 支持 $= / $$= / @ 变量，便于在循环中驱动。</summary>
internal sealed class ProgressBarModule : IActionModule
{
    public string Type => "ProgressBar";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        string raw = ctx.GetParam("value", "0");
        double d = 0;
        double.TryParse(raw, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out d);
        int value = (int)Math.Round(d);
        string title = ctx.GetParam("title", "进度");
        string message = ctx.GetParam("message");
        ProgressWindowHelper.ShowOrUpdate(value, title, message);
        return Task.FromResult(new ModuleResult { Outputs = { ["ok"] = true } });
    }
}
