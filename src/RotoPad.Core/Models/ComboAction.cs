using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>组合动作（顺序执行一系列步骤）。</summary>
public class ComboAction : ActionBase
{
    public override ActionKind Kind => ActionKind.Combo;

    public List<Variable> Variables { get; set; } = new();

    public List<Step> Steps { get; set; } = new();
}
