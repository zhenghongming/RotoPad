using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 组合动作的一个步骤（模块实例）。
/// params 支持三种输入：选变量 / 固定值 / $$= 插值 / $= 表达式（引擎后续解析）。
/// children 用于嵌套流控（If 分支 / Each 体 / Repeat 体 / Group）。
/// </summary>
public class Step
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString();

    public string Module { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

   /// <summary>步骤完成后等待毫秒（delayAfter）。</summary>
    public int DelayAfter { get; set; }

    public Dictionary<string, string> Params { get; set; } = new();

    public Dictionary<string, string> Outputs { get; set; } = new();

    public List<Step> Children { get; set; } = new();
}
