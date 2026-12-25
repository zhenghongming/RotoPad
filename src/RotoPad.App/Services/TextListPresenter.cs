using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.App.Views;
using RotoPad.Core;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.Core.Paths;
using RotoPad.Core.Text;

namespace RotoPad.App.Services;

/// <summary>
/// 文本列表浮层宿主。
/// 负责：取锚点 → 显示浮层 → 等待结果。执行器只依赖 <see cref="ITextListPresenter"/>，
/// 因此面板 / 轮盘 / 热键 / 悬浮按钮 / 启动器等入口自动复用。
/// </summary>
public sealed class TextListPresenter : ITextListPresenter
{
    private readonly Func<AppConfig> _configProvider;

    private PathAnchor? _nextAnchor;
    private TextListPopupWindow? _popup;

    public TextListPresenter(Func<AppConfig> configProvider)
    {
        _configProvider = configProvider ?? throw new ArgumentNullException(nameof(configProvider));
    }

    public bool LastPickWasMade { get; private set; }

    public bool IsOpen => _popup is not null;

    public void SetNextAnchor(PathAnchor anchor) => _nextAnchor = anchor;

   /// <summary>关闭当前浮层（主程序退出 / 面板被强制关闭时调用）。</summary>
    public void Close() => _popup?.Cancel();

    public async Task<TextListPickResult> PickAsync(TextListRequest request, CancellationToken cancellationToken = default)
    {
        LastPickWasMade = false;

   // 同一时刻只允许一个文本浮层
        _popup?.Cancel();

        if (request.Items.Count == 0)
        {
            ToastService.Show($"「{request.ActionName}」没有可输入的文本", ToastType.Warning, 3000);
            return TextListPickResult.Cancelled;
        }

        if (!request.Interactive)
        {
   // 非交互入口（自动运行 / 事件触发）：不弹浮层，按顺序输入全部文本
            LastPickWasMade = true;
            return new TextListPickResult { All = true };
        }

        var cfg = _configProvider();
        var anchor = _nextAnchor ?? GetCursorAnchor();
        _nextAnchor = null;

        var popup = new TextListPopupWindow();
        _popup = popup;

        popup.Load(request);
        popup.ApplyTheme(PanelStyles.Resolve(cfg.PanelStyle));
        popup.ShowAt(anchor);

        using var registration = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() => popup.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(popup.Cancel)))
            : default;

        var result = await popup.Result;
        if (ReferenceEquals(_popup, popup))
        {
            _popup = null;
        }

        LastPickWasMade = result.Picked;
        return result;
    }

    private static PathAnchor GetCursorAnchor()
    {
        var p = System.Windows.Forms.Cursor.Position; // 物理像素
        return new PathAnchor(p.X, p.Y, 0, 0, PreferRight: true);
    }
}
