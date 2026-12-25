using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core.Models;

/// <summary>
/// 槽位修正器：把动作的 <see cref="ActionBase.Position"/> 校正到 <c>[0, capacity)</c> 且互不重复。
/// <para>
/// 背景：面板是 <c>Rows × Columns</c> 的**固定网格**，只渲染 0..capacity-1。动作的 Position 是绝对值，
/// 一旦面板列数/行数被调小（如 5×5 → 5×4，容量 25 → 20），就会出现 Position ≥ capacity 的动作：
/// <list type="bullet">
/// <item>面板里**完全看不到**（渲染循环只到 capacity-1，且没有兜底）；</item>
/// <item>分组管理里却被“塞进第一个空位”，于是看起来**往前跳**（两个视图口径不一致）。</item>
/// </list>
/// 这里统一修正位置：优先**就近回填**（保住用户的相对排布直觉），再补本来就缺失位置的动作。
/// </para>
/// </summary>
public static class SlotPositionNormalizer
{
   /// <summary>
   /// 修正这批动作的位置（就地写回 <see cref="ActionBase.Position"/>）。
   /// 返回**容量不足、无法安排到网格里的动作**（Position 被置为 null），
   /// 调用方应把它们溢出到其它分组，否则它们在面板上看不到。
   /// </summary>
   /// <param name="actions">同一分组内的动作集合。</param>
   /// <param name="capacity">网格容量（Rows × Columns）。</param>
    public static List<ActionBase> Normalize(IEnumerable<ActionBase> actions, int capacity)
    {
        var list = actions.ToList();
        if (capacity < 0)
        {
            capacity = 0;
        }

   // 1) 先占住所有合法且不重复的位置；越界/负数/重复的一律清空待分配（记下原位置用于就近回填）
        var used = new HashSet<int>();
        var pending = new List<(ActionBase Action, int? Near)>();
        foreach (var a in list)
        {
            if (a.Position is int p && p >= 0 && p < capacity && used.Add(p))
            {
                continue;
            }

            pending.Add((a, a.Position));
            a.Position = null;
        }

   // 2) 「原来有位置」的动作按原位置从大到小就近回填：容量缩小时，靠后的动作落在靠后的空位，
   //    而不是全部挤到第 0 格（那样看着像“动作被搬到最前面”）。
        foreach (var item in pending.Where(x => x.Near is not null).OrderByDescending(x => x.Near!.Value))
        {
            int slot = FindNearestFree(item.Near!.Value, used, capacity);
            if (slot < 0)
            {
                continue; // 容量不够，留给调用方溢出
            }

            item.Action.Position = slot;
            used.Add(slot);
        }

   // 3) 本来就没有位置的动作（新建/导入）→ 填最小空位
        foreach (var item in pending.Where(x => x.Near is null))
        {
            int slot = FindNearestFree(0, used, capacity, downFirst: false);
            if (slot < 0)
            {
                continue;
            }

            item.Action.Position = slot;
            used.Add(slot);
        }

        return list.Where(a => a.Position is null).ToList();
    }

   /// <summary>
   /// 找离 <paramref name="near"/> 最近的空位：默认先往回找（变小），找不到再往后找。
   /// 返回 -1 表示网格已满。
   /// </summary>
    private static int FindNearestFree(int near, HashSet<int> used, int capacity, bool downFirst = true)
    {
        if (capacity <= 0)
        {
            return -1;
        }

        int start = near < 0 ? 0 : (near >= capacity ? capacity - 1 : near);

        if (downFirst)
        {
            for (int p = start; p >= 0; p--)
            {
                if (!used.Contains(p))
                {
                    return p;
                }
            }
        }

        for (int p = start; p < capacity; p++)
        {
            if (!used.Contains(p))
            {
                return p;
            }
        }

   // 向下优先时，start 之上也试过了，这里无需再扫；仅为对称/兜底
        for (int p = 0; p < start; p++)
        {
            if (!used.Contains(p))
            {
                return p;
            }
        }

        return -1;
    }
}
