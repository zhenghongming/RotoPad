namespace RotoPad.Core.Models;

/// <summary>
/// 文本指令。
/// 用户在任意程序输入框中输入「激活符 + 指令词」再敲终止符（空格/回车/Tab），
/// RotoPad 捕获后删除已输入的指令文本并触发对应的面板动作。
/// </summary>
public class TextCommand
{
   /// <summary>
   /// 指令词（不含激活符，如 "date"、"mail"）。匹配时忽略大小写。
   /// 实际输入需以全局激活符（默认 '/') 开头，例如配置 Command="date" 时输入 "/date "。
   /// </summary>
    public string Command { get; set; } = string.Empty;

   /// <summary>
   /// 触发的面板动作引用：动作 Id 或动作名称（复用 App 的 FindActionByRef 解析）。
   /// 为空表示此指令暂不绑定动作（仅作占位，命中不触发）。
   /// </summary>
    public string? ActionRef { get; set; }

   /// <summary>提交终止符（空格/回车/Tab）。默认空格。</summary>
    public TextCommandTrigger Trigger { get; set; } = TextCommandTrigger.Space;

   /// <summary>
   /// 命中后是否删除已输入的指令文本（激活符 + 指令词；终止符总被抑制不保留）。
   /// 默认 true。设为 false 则仅触发动作、保留已输入的指令文字。
   /// </summary>
    public bool RemoveTyped { get; set; } = true;
}
