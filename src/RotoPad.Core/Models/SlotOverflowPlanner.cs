using System;
using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 网格缩小时，给“放不进当前分组”的动作挑一个收容分组。
/// <para>
/// 规则：优先复用**不是它原来所在分组**、且仍有空位的分组（按分组顺序取第一个）；
/// 全部满了才返回“需要新建分组”。否则每改一次行列就冒出一个「默认N」，分组会越堆越多。
/// </para>
/// </summary>
public static class SlotOverflowPlanner
{
   /// <summary>挑出来的目标：<see cref="Group"/> 为 null 且 <see cref="NeedsNewGroup"/> 为 true 表示要新建分组。</summary>
    public readonly record struct Target(string? Group, bool NeedsNewGroup);

   /// <summary>
   /// 选一个有空位的分组。
   /// </summary>
   /// <param name="groups">页面上的分组键（null = 默认分组）。</param>
   /// <param name="countOf">查询某分组当前动作数。</param>
   /// <param name="sourceGroup">动作原来所在分组（本身已满，跳过）。</param>
   /// <param name="capacity">单个分组的网格容量。</param>
    public static Target PickTarget(
        IReadOnlyList<string?> groups,
        Func<string?, int> countOf,
        string? sourceGroup,
        int capacity)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(countOf);

        var source = Normalize(sourceGroup);

        foreach (var g in groups)
        {
            if (string.Equals(Normalize(g), source, StringComparison.Ordinal))
            {
                continue; // 原分组已经放不下了，跳过
            }

            if (countOf(g) < capacity)
            {
                return new Target(g, false);
            }
        }

        return new Target(null, true);
    }

    private static string? Normalize(string? group)
        => string.IsNullOrWhiteSpace(group) ? null : group;
}
