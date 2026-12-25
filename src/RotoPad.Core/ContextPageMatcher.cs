using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;

namespace RotoPad.Core;

/// <summary>
/// 上下文动作页匹配（纯逻辑不依赖 WPF，便于离线测试）。
/// 根据前台进程名匹配规则，返回应切换到的分组名（null = 默认分组）。
/// </summary>
public static class ContextPageMatcher
{
   /// <summary>
   /// 按前台进程名匹配上下文规则，返回目标分组名（null=默认分组）。未命中或输入为空返回 null。
   /// 命中规则取第一个匹配项；进程名支持尾部 * 通配（如 "chrome*" 命中 "chrome"、"chrome_helper"）。
   /// </summary>
    public static string? Match(string? processName, IReadOnlyList<ContextPageRule>? rules)
    {
        if (string.IsNullOrWhiteSpace(processName) || rules is null) return null;
        var lower = processName!.ToLowerInvariant();
        foreach (var rule in rules)
        {
            if (MatchName(rule.ProcessName, lower))
                return NormalizeGroup(rule.Group);
        }
        return null;
    }

   /// <summary>
   /// 解析上下文右键菜单应显示的目标分组（null=默认分组）。
   /// 直接按当前进程名匹配规则（不读取动作面板的当前分组），避免面板停在第二页时串页；
   /// 若命中的分组在动作页中不存在或已隐藏，自动回退到默认分组（null）。
   /// </summary>
    public static string? ResolveContextMenuGroup(
        string? processName,
        IReadOnlyList<ContextPageRule>? rules,
        ActionPage? page)
    {
        var matched = Match(processName, rules);
        if (matched is null || page is null) return matched;
        bool exists = page.Groups.Any(g => string.Equals(NormalizeGroup(g), matched, StringComparison.Ordinal));
        bool hidden = page.IsGroupHidden(matched);
        return exists && !hidden ? matched : null;
    }

   /// <summary>
   /// 筛选上下文右键菜单应展示的动作列表：仅包含目标分组（默认分组即 Group 为空/"默认"）的动作，
   /// 按 Position 升序排列（无槽位的排在末尾）。
   /// </summary>
    public static IReadOnlyList<ActionBase> SelectContextMenuActions(ActionPage page, string? group)
    {
        string? target = NormalizeGroup(group);
        return page.Actions
            .Where(a => NormalizeGroup(a.Group) == target)
            .OrderBy(a => a.Position ?? int.MaxValue)
            .ToList();
    }

   /// <summary>进程名是否匹配模式：尾部 * 表示前缀匹配，否则精确（忽略大小写）匹配。</summary>
    private static bool MatchName(string pattern, string lowerProc)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        var p = pattern.Trim().ToLowerInvariant();
        if (p.EndsWith("*"))
        {
            var prefix = p.TrimEnd('*');
            return prefix.Length == 0 || lowerProc.StartsWith(prefix, StringComparison.Ordinal);
        }
        return p == lowerProc;
    }

   /// <summary>"默认"/空白 → null（默认分组）；否则返回去空格后的分组名。</summary>
    public static string? NormalizeGroup(string? group)
        => string.IsNullOrWhiteSpace(group) || group!.Trim() == "默认"
            ? null
            : group.Trim();
}
