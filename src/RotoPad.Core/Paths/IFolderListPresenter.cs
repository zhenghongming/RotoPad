using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Models;

namespace RotoPad.Core.Paths;

/// <summary>
/// 浮层锚点（物理像素，与 GetCursorPos / GetWindowRect 同一坐标系）。
/// X/Y 为锚点左上角，Width/Height 为锚定矩形尺寸（0 表示一个点）。
/// </summary>
public readonly record struct PathAnchor(double X, double Y, double Width, double Height, bool PreferRight);

/// <summary>一次列表展示请求。</summary>
public sealed class FolderListRequest
{
   /// <summary>动作名（浮层标题）。</summary>
    public string ActionName { get; init; } = string.Empty;

    public FolderListDef Definition { get; init; } = new();

   /// <summary>已解析的动作级文件管理器；null 表示由宿主用全局默认。</summary>
    public FileManagerProfile? FileManager { get; init; }

   /// <summary>
   /// false 表示非交互入口（自动运行等）：不显示浮层，由 AutoRunIndex 决定直接打开或跳过。
   /// </summary>
    public bool Interactive { get; init; } = true;
}

/// <summary>「一键打开全部」的目标类型（补充）。</summary>
public enum BulkOpenKind
{
   /// <summary>未触发批量打开。</summary>
    None = 0,

   /// <summary>打开列表里所有文件夹。</summary>
    Folders = 1,

   /// <summary>打开列表里所有文件（系统关联程序）。</summary>
    Files = 2
}

/// <summary>浮层选择结果。</summary>
public sealed class FolderListPickResult
{
    public string? Path { get; init; }

   /// <summary>true 表示用户在文件管理器中定位该路径（Shift+点击）。</summary>
    public bool Reveal { get; init; }

   /// <summary>非 None 表示用户点了「一键打开所有文件夹 / 文件」，此时 <see cref="Path"/> 为空。</summary>
    public BulkOpenKind Bulk { get; init; }

    public bool Picked => !string.IsNullOrWhiteSpace(Path);

   /// <summary>本次交互是否产生了动作（选中一项或触发批量打开）。</summary>
    public bool HasAction => Picked || Bulk != BulkOpenKind.None;

    public static FolderListPickResult Cancelled { get; } = new();
}

/// <summary>
/// 路径列表浮层的宿主接口。放在 Core，执行器只依赖接口，
/// 离线测试可注入假实现，避免测试宿主引入 WPF 窗口。
/// </summary>
public interface IFolderListPresenter
{
   /// <summary>为下一次展示指定锚点（一次性，消费后清空）。</summary>
    void SetNextAnchor(PathAnchor anchor);

   /// <summary>展示列表并等待选择；取消返回 <see cref="FolderListPickResult.Cancelled"/>。</summary>
    Task<FolderListPickResult> PickAsync(FolderListRequest request, CancellationToken cancellationToken = default);

   /// <summary>动作级配置为空时回退到全局默认文件管理器。</summary>
    FileManagerProfile GetEffectiveFileManager(FileManagerProfile? actionProfile);
}
