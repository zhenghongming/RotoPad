using System;
using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core.Models;

/// <summary>
/// 把回收站里的动作放回动作页（还原逻辑的唯一实现，托盘「动作回收站」与分组管理里的回收站共用）。
/// <para>
/// 此前两处入口都是把 <c>OriginalGroup / OriginalPosition</c> 原样写回：
/// 动作进回收站之后原分组若被删除，它会带着一个不存在的分组名回到页面上——面板和分组管理里都看不到，
/// 却仍然占着动作 Id 与快捷键；原槽位被后来的动作占用时，两个动作会挤在同一格。
/// </para>
/// </summary>
public static class RecycleRestore
{
   /// <summary>
   /// 把 <paramref name="action"/> 放回 <paramref name="page"/>：原分组还在就回原分组，否则回默认分组；
   /// 原槽位空着就回原槽位，被占用或越界则就近安排空位；分组已满时按面板的溢出规则另找分组
   /// （默认分组优先，其后先显示中的分组、再隐藏分组，都没有才新建「默认N」）。
   /// </summary>
   /// <param name="capacity">网格容量（行 × 列）。</param>
   /// <returns>动作最终所在的分组名（null = 默认分组）。</returns>
    public static string? PlaceBack(ActionPage page, ActionBase action, string? originalGroup, int? originalPosition, int capacity)
    {
   // 同 Id 的动作已经在页面上（重复点了还原，或入站与删除之间的空档）：不重复添加
        if (!string.IsNullOrEmpty(action.Id))
        {
            var existing = page.Actions.FirstOrDefault(a => string.Equals(a.Id, action.Id, StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing.Group;
            }
        }

        string? group = string.IsNullOrWhiteSpace(originalGroup)
            ? null
            : page.Groups.FirstOrDefault(g => string.Equals(g, originalGroup, StringComparison.OrdinalIgnoreCase));
        action.Group = group;
        action.Position = originalPosition;
        page.Actions.Add(action);

        var overflow = SlotPositionNormalizer.Normalize(InGroup(page, group), capacity);
        if (capacity <= 0 || overflow.Count == 0)
        {
            return action.Group;
        }

   // 分组已满：放不下的动作另找去处
        foreach (var victim in overflow)
        {
            RelocateOverflow(page, victim, capacity);
        }

        return action.Group;
    }

   /// <summary>
   /// 把一个在所在分组里放不下的动作（<see cref="SlotPositionNormalizer.Normalize"/> 回收的溢出项）
   /// 按面板的溢出规则另找分组并排进空位：默认分组优先，其后先显示中的分组、再隐藏分组，
   /// 都没有才新建「默认N」。回收站还原、分组管理里的跨组移动 / 拖入文件共用这一套规则。
   /// </summary>
   /// <returns>动作最终所在的分组名（null = 默认分组）。</returns>
    public static string? RelocateOverflow(ActionPage page, ActionBase victim, int capacity)
    {
        string? target = InGroup(page, null).Count < capacity
            ? null
            : FindNamedGroupWithFreeSlot(page, capacity) ?? NewOverflowGroupName(page);
        victim.Group = target;
        SlotPositionNormalizer.Normalize(InGroup(page, target), capacity);
        return target;
    }

   /// <summary>某分组（null = 默认分组）里的全部动作。</summary>
    private static List<ActionBase> InGroup(ActionPage page, string? group) =>
        page.Actions.Where(a => string.IsNullOrWhiteSpace(group)
            ? string.IsNullOrWhiteSpace(a.Group)
            : string.Equals(a.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();

   /// <summary>找还有空位的命名分组：先显示中的、再隐藏的（顺序同分组列表）。都没有返回 null。</summary>
    private static string? FindNamedGroupWithFreeSlot(ActionPage page, int capacity) =>
        page.Groups
            .Where(g => !string.IsNullOrWhiteSpace(g) && InGroup(page, g).Count < capacity)
            .OrderBy(page.IsGroupHidden)
            .FirstOrDefault();

   /// <summary>生成不重名的溢出分组名（默认2 / 默认3 / …，与面板“默认N”一致）并建组，返回其名。</summary>
    private static string NewOverflowGroupName(ActionPage page)
    {
        int n = page.Groups.Count + 1;
        while (page.Groups.Any(g => string.Equals(g, $"默认{n}", StringComparison.OrdinalIgnoreCase)))
        {
            n++;
        }

        string name = $"默认{n}";
        page.Groups.Add(name);
        page.SetGroupHidden(name, false);
        return name;
    }
}
