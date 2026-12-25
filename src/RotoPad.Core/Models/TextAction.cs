namespace RotoPad.Core.Models;

/// <summary>
/// 文本动作：向当前前台窗口输入预置文本，支持变量展开。
/// 区别于 SimpleAction 的「输入文本」：本类型是独立动作种类，额外支持
/// {date}/{time}/{datetime}/{clip} 等变量、追加回车、以及通过剪贴板粘贴，
/// 提供文本指令自动展开与替换能力。
/// </summary>
public class TextAction : ActionBase
{
    public override ActionKind Kind => ActionKind.Text;

    public TextActionDef Text { get; set; } = new();
}
