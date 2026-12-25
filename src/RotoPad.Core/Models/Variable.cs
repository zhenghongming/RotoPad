namespace RotoPad.Core.Models;

/// <summary>
/// 组合动作中的变量（步骤间传值的“盒子”）。
/// </summary>
public class Variable
{
    public string Name { get; set; } = string.Empty;

    public VariableType Type { get; set; } = VariableType.Text;

    public string Default { get; set; } = string.Empty;

    public string Remark { get; set; } = string.Empty;

   /// <summary>是否作为“状态”跨多次运行保持。</summary>
    public bool IsState { get; set; }
}
