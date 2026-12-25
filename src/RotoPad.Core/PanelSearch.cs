using RotoPad.Core.Models;

namespace RotoPad.Core;

/// <summary>
/// 面板搜索过滤的纯逻辑。
/// 不依赖 WPF，可在离线测试（RotoPad.Tests）中直接验证。
/// 匹配规则：动作名 / 分组 / 快捷键 任一包含关键字即命中（忽略大小写）。
/// </summary>
public static class PanelSearch
{
   /// <summary>判断动作是否匹配搜索关键字。query 为空/空白表示匹配全部。</summary>
    public static bool Matches(ActionBase? action, string? query)
    {
        if (action is null) return false;
        var q = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (q.Length == 0) return true;
        if ((action.Name ?? "").ToLowerInvariant().Contains(q)) return true;
        if ((action.Group ?? "").ToLowerInvariant().Contains(q)) return true;
        if ((action.Hotkey ?? "").ToLowerInvariant().Contains(q)) return true;
        return false;
    }
}
