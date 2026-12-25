using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 多项文本列表：让「文本列表」简单动作可以保存多条常用文本，
/// 打开时弹列表选择（双击直接输入 / Shift+单击多选 / 回车确认 / 全部输入）。
/// 作为 <see cref="SimpleActionDef.TextList"/> 的可空载荷存在，仅 Type = SendText 时使用，
/// 因此其它简单动作的 JSON 不会多出多余字段。
/// </summary>
public sealed class TextListDef
{
   /// <summary>文本项，按显示顺序排列。</summary>
    public List<TextListItem> Items { get; set; } = new();

   /// <summary>
   /// 注入方式：Auto（默认，长文本自动走剪贴板）/ Type（逐字键入）/ Paste（始终粘贴）。
   /// 旧配置缺该字段即 Auto，行为与完全一致（短文本仍逐字键入）。
   /// </summary>
    public TextInputMode InputMode { get; set; } = TextInputMode.Auto;
}

/// <summary>文本列表中的一项。</summary>
public sealed class TextListItem
{
   /// <summary>要输入的文本（支持与 <see cref="SimpleActionDef.Text"/> 相同的变量）。</summary>
    public string Text { get; set; } = string.Empty;

   /// <summary>列表里显示的名称；留空时用文本首行的截断预览。</summary>
    public string DisplayName { get; set; } = string.Empty;
}
