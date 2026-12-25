using System;

namespace RotoPad.Core.Models;

/// <summary>
/// 回收站条目：记录被删除的动作及其来源（分组 / 槽位 / 删除时间），
/// 便于从回收站还原时回到原位置。
/// </summary>
public class RecycledItem
{
   /// <summary>被删除的动作（保留其完整数据，含组合步骤）。</summary>
    public ActionBase Action { get; set; } = null!;

   /// <summary>删除时所属分组名（null/空 = 默认分组）。</summary>
    public string? OriginalGroup { get; set; }

   /// <summary>删除时在分组内的槽位序号（还原时回到该位置）。</summary>
    public int? OriginalPosition { get; set; }

   /// <summary>删除时间。</summary>
    public DateTime DeletedAt { get; set; } = DateTime.Now;
}
