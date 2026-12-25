using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Storage.Seed;

/// <summary>
/// 首次运行时生成的默认空白动作页（不预置默认动作，用户可按需从示例动作库添加或拖入创建）。
/// </summary>
public static class SeedData
{
    public static ActionPage CreateDefaultPage()
    {
        return new ActionPage
        {
            Name = "全局",
            Scope = "global",
            Actions = new List<ActionBase>()
        };
    }
}
