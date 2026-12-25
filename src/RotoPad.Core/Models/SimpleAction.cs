namespace RotoPad.Core.Models;

/// <summary>简单动作（单一内置操作）。</summary>
public class SimpleAction : ActionBase
{
    public override ActionKind Kind => ActionKind.Simple;

    public SimpleActionDef Simple { get; set; } = new();
}
