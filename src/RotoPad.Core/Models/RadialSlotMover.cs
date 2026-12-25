using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>轮盘扇区搬运结果。</summary>
public enum RadialSlotMoveKind
{
   /// <summary>未发生改动：源位置为空 / 落在原位 / 配置缺失。</summary>
    Ignored,

   /// <summary>目标位置原本为空 → 移动到目标，源位置留空。</summary>
    Moved,

   /// <summary>目标位置已有动作 → 两者互换。</summary>
    Swapped
}

/// <summary>轮盘扇区搬运的结果详情（供日志与界面提示使用）。</summary>
public sealed class RadialSlotMoveResult
{
    public RadialSlotMoveKind Kind { get; init; }

   /// <summary>被搬走的动作 Id。</summary>
    public string? ActionId { get; init; }

   /// <summary>被换回源位置的动作 Id（仅 <see cref="RadialSlotMoveKind.Swapped"/> 时非空）。</summary>
    public string? SwappedActionId { get; init; }

    public bool Changed => Kind != RadialSlotMoveKind.Ignored;

   /// <summary>未发生改动的结果（单例）。</summary>
    public static RadialSlotMoveResult Ignored { get; } = new();
}

/// <summary>
/// 轮盘扇区的搬运规则：把某位置的动作拖到另一个位置，
/// **目标已有动作则互换、目标为空则移动**；跨圈层同样适用（内外圈 / 扩展圈互通）。
/// 槽位上配置的子动作跟着动作一起走（互换时两边对调，移动时随动作到目标位置）。
/// 纯字典操作，放 Core 以便离线测试——界面只负责重绘。
/// </summary>
public static class RadialSlotMover
{
    public static RadialSlotMoveResult Move(
        RadialMenuConfig? config,
        RadialRing fromRing, int fromIndex,
        RadialRing toRing, int toIndex)
    {
        if (config is null) return RadialSlotMoveResult.Ignored;
        if (fromRing == toRing && fromIndex == toIndex) return RadialSlotMoveResult.Ignored;
        if (fromIndex < 0 || toIndex < 0) return RadialSlotMoveResult.Ignored;

        var sourceMap = config.GetRingMap(fromRing);
        var targetMap = config.GetRingMap(toRing);

   // 源位置必须真有动作；空位不能拖走
        if (!sourceMap.TryGetValue(fromIndex, out var sourceId) || string.IsNullOrWhiteSpace(sourceId))
        {
            return RadialSlotMoveResult.Ignored;
        }

        bool targetOccupied = targetMap.TryGetValue(toIndex, out var targetId)
                              && !string.IsNullOrWhiteSpace(targetId);

        targetMap[toIndex] = sourceId;
        if (targetOccupied)
        {
            sourceMap[fromIndex] = targetId;   // 互换：目标动作回到源位置
        }
        else
        {
            sourceMap.Remove(fromIndex);   // 移动：源位置留空
        }

   // 子动作配置随动作走：此前这里不搬，由界面层手工补写，Core 的调用方漏补一次就会丢子动作
        string fromKey = RadialMenuConfig.SlotKey(fromRing, fromIndex);
        string toKey = RadialMenuConfig.SlotKey(toRing, toIndex);
        bool hasSourceSubs = config.SubActions.TryGetValue(fromKey, out var sourceSubs);
        bool hasTargetSubs = config.SubActions.TryGetValue(toKey, out var targetSubs);
        if (hasSourceSubs)
        {
            config.SubActions[toKey] = sourceSubs!;
        }
        else
        {
            config.SubActions.Remove(toKey);
        }

        if (targetOccupied)
        {
            if (hasTargetSubs)
            {
                config.SubActions[fromKey] = targetSubs!;
            }
            else
            {
                config.SubActions.Remove(fromKey);
            }
        }
        else
        {
            config.SubActions.Remove(fromKey);
        }

        return new RadialSlotMoveResult
        {
            Kind = targetOccupied ? RadialSlotMoveKind.Swapped : RadialSlotMoveKind.Moved,
            ActionId = sourceId,
            SwappedActionId = targetOccupied ? targetId : null
        };
    }
}
