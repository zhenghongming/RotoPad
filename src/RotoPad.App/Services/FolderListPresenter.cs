using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using RotoPad.App.Infrastructure;
using RotoPad.App.Views;
using RotoPad.Core;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.Core.Paths;

namespace RotoPad.App.Services;

/// <summary>
/// 路径列表浮层宿主。
/// 负责：解析列表项 → 选定锚点 → 显示浮层 → 等待结果。
/// 执行器只依赖 <see cref="IFolderListPresenter"/>，因此全部入口（面板 / 轮盘 / 热键 / 悬浮 / 启动器）自动复用。
/// </summary>
public sealed class FolderListPresenter : IFolderListPresenter
{
    private readonly Func<AppConfig> _configProvider;

    private PathAnchor? _nextAnchor;
    private PathListPopupWindow? _popup;

    public FolderListPresenter(Func<AppConfig> configProvider)
    {
        _configProvider = configProvider ?? throw new ArgumentNullException(nameof(configProvider));
    }

   /// <summary>最近一次展示是否真的选中了路径（面板据此决定选完后是否关闭）。</summary>
    public bool LastPickWasMade { get; private set; }

    public bool IsOpen => _popup is not null;

    public void SetNextAnchor(PathAnchor anchor) => _nextAnchor = anchor;

    public FileManagerProfile GetEffectiveFileManager(FileManagerProfile? actionProfile)
    {
        return actionProfile ?? _configProvider().DefaultFileManager ?? new FileManagerProfile();
    }

   /// <summary>关闭当前浮层（主程序退出 / 面板被强制关闭时调用）。</summary>
    public void Close() => _popup?.Cancel();

    public async Task<FolderListPickResult> PickAsync(FolderListRequest request, CancellationToken cancellationToken = default)
    {
        LastPickWasMade = false;

   // 同一时刻只允许一个列表浮层
        _popup?.Cancel();

        var def = request.Definition ?? new FolderListDef();
        var items = FolderListResolver.Resolve(def);
        var selectable = items.Where(i => !i.IsSeparator).ToList();

        if (!request.Interactive)
        {
            LastPickWasMade = TryAutoRun(request, def, selectable);
            return LastPickWasMade
                ? new FolderListPickResult { Path = selectable[def.AutoRunIndex].Path }
                : FolderListPickResult.Cancelled;
        }

        if (selectable.Count == 0)
        {
            ToastService.Show($"「{request.ActionName}」的列表为空，请先在动作编辑器里添加路径", ToastType.Warning, 3500);
            return FolderListPickResult.Cancelled;
        }

        var cfg = _configProvider();
        var anchor = _nextAnchor ?? GetCursorAnchor();
        _nextAnchor = null;

        var popup = new PathListPopupWindow();
        _popup = popup;

        popup.Load(request, items);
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

   // 一键打开也算「有动作」：面板据此一起关闭（钉住态除外）
        LastPickWasMade = result.HasAction;
        return result;
    }

   /// <summary>非交互入口：按 AutoRunIndex 直接打开，-1 或越界则跳过并记日志。</summary>
    private static bool TryAutoRun(FolderListRequest request, FolderListDef def, System.Collections.Generic.IReadOnlyList<ResolvedPathItem> selectable)
    {
        int index = def.AutoRunIndex;
        if (index >= 0 && index < selectable.Count)
        {
            return true;
        }

        Logger.Info($"文件夹列表「{request.ActionName}」在非交互入口跳过（AutoRunIndex={index}，可选项={selectable.Count}）");
        return false;
    }

    private static PathAnchor GetCursorAnchor()
    {
        var p = System.Windows.Forms.Cursor.Position; // 物理像素
        return new PathAnchor(p.X, p.Y, 0, 0, PreferRight: true);
    }
}
