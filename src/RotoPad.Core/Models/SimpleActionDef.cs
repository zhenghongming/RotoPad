namespace RotoPad.Core.Models;

/// <summary>
/// 简单动作的具体定义（单一操作）。
/// </summary>
public class SimpleActionDef
{
    public SimpleActionType Type { get; set; } = SimpleActionType.LaunchApp;

   /// <summary>运行程序 / 打开文件 / 打开文件夹 的目标。</summary>
    public string Exe { get; set; } = string.Empty;

    public string Args { get; set; } = string.Empty;

    public string WorkDir { get; set; } = string.Empty;

   /// <summary>打开网址。</summary>
    public string Url { get; set; } = string.Empty;

   /// <summary>发送按键 / 发送文本 的内容。</summary>
    public string Text { get; set; } = string.Empty;

   /// <summary>执行脚本内容（RunScript）。</summary>
    public string Script { get; set; } = string.Empty;

   /// <summary>脚本引擎：PowerShell / cmd / Python。</summary>
    public string Engine { get; set; } = "PowerShell";

   /// <summary>是否捕获标准输出。</summary>
    public bool CaptureOutput { get; set; }

   /// <summary>
   /// 文件夹/文件列表载荷。仅 <see cref="SimpleActionType.OpenFolderList"/> 使用；
   /// 为 null 时按空列表处理（兼容旧配置与手工编辑的 JSON）。
   /// </summary>
    public FolderListDef? FolderList { get; set; }

   /// <summary>
   /// 多项文本列表载荷。仅 <see cref="SimpleActionType.SendText"/> 使用；
   /// 为 null 或列表为空时回退到 <see cref="Text"/>（单条文本，旧配置零迁移）。
   /// </summary>
    public TextListDef? TextList { get; set; }
}
