using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;

namespace RotoPad.Core.Text;

/// <summary>一次文本列表展示请求。</summary>
public sealed class TextListRequest
{
   /// <summary>动作名（浮层标题）。</summary>
    public string ActionName { get; init; } = string.Empty;

   /// <summary>已解析的有效文本项（至少 2 项才会走到这里）。</summary>
    public IReadOnlyList<TextListItem> Items { get; init; } = Array.Empty<TextListItem>();

   /// <summary>false 表示非交互入口（自动运行等）：不弹浮层，直接输入全部项。</summary>
    public bool Interactive { get; init; } = true;
}

/// <summary>文本列表的选择结果。</summary>
public sealed class TextListPickResult
{
   /// <summary>选中的项下标（按列表顺序、已去重）。</summary>
    public IReadOnlyList<int> Indices { get; init; } = Array.Empty<int>();

   /// <summary>true 表示用户点了「全部输入」。</summary>
    public bool All { get; init; }

    public bool Picked => All || Indices.Count > 0;

    public static TextListPickResult Cancelled { get; } = new();
}

/// <summary>
/// 文本列表浮层的宿主接口。放在 Core，执行器只依赖接口，
/// 离线测试可注入假实现，避免测试宿主引入 WPF 窗口。
/// </summary>
public interface ITextListPresenter
{
   /// <summary>为下一次展示指定锚点（一次性，消费后清空）。</summary>
    void SetNextAnchor(PathAnchor anchor);

   /// <summary>展示列表并等待选择；取消返回 <see cref="TextListPickResult.Cancelled"/>。</summary>
    Task<TextListPickResult> PickAsync(TextListRequest request, CancellationToken cancellationToken = default);

   /// <summary>最近一次展示是否真的选了内容（面板据此决定选完后是否关闭）。</summary>
    bool LastPickWasMade { get; }
}
