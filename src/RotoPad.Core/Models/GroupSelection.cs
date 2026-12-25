using System;
using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 「面板当前分组」的有效性校验。
/// 面板会记住用户上次看的分组；如果那个分组随后被删除、改名或设为隐藏，
/// 继续按它过滤就会得到**整页空白**。统一用本方法在重建/弹出前兜正。
/// </summary>
public static class GroupSelection
{
   /// <summary>
   /// 规范化当前分组：空白 → null（默认分组）；
   /// 已隐藏或不在 <paramref name="groups"/> 里（已被删除/改名）→ null；否则原样返回。
   /// </summary>
   /// <param name="current">当前分组名（null/空白表示默认分组）。</param>
   /// <param name="groups">动作页当前登记的分组集合。</param>
   /// <param name="isHidden">分组是否被设为隐藏（可选）。</param>
    public static string? Normalize(
        string? current,
        IReadOnlyCollection<string>? groups,
        Func<string, bool>? isHidden = null)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return null;
        }

        var name = current!.Trim();

        if (isHidden is not null && isHidden(name))
        {
            return null;
        }

        if (groups is null)
        {
            return name;
        }

        foreach (var g in groups)
        {
            if (string.Equals(g, name, StringComparison.Ordinal))
            {
                return name;
            }
        }

   // 分组已不存在（被删除/改名）→ 回退默认分组，避免面板空白
        return null;
    }
}
