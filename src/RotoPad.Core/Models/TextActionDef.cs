namespace RotoPad.Core.Models;

/// <summary>文本动作的具体定义。</summary>
public class TextActionDef
{
   /// <summary>
   /// 文本内容模板，支持变量：
   /// {date}=当前日期(yyyy-MM-dd)、{time}=当前时间(HH:mm:ss)、{datetime}=日期时间、
   /// {clip}/{clipboard}=当前剪贴板文本；也支持自定义 .NET 日期格式，如 {yyyy-MM-dd HH:mm}。
   /// </summary>
    public string Content { get; set; } = string.Empty;

   /// <summary>输入完成后是否追加一次回车（相当于在末尾输入换行并确认）。</summary>
    public bool AppendEnter { get; set; }

   /// <summary>
   /// 是否通过剪贴板粘贴（Ctrl+V）代替逐字符键入。
   /// 适合大段文本或含特殊/不可键入字符的场景，可避免输入法(IME)干扰。
   /// 执行时会临时覆盖剪贴板并在结束后还原。
   /// </summary>
    public bool SendViaClipboard { get; set; }
}
