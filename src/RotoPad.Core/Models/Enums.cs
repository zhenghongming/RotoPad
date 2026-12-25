namespace RotoPad.Core.Models;

/// <summary>动作种类：简单动作 / 组合动作 / 文本动作。</summary>
public enum ActionKind
{
    Simple,
    Combo,
    Text
}

/// <summary>简单动作的内置类型。</summary>
public enum SimpleActionType
{
    LaunchApp = 0,
    OpenUrl = 1,
    SendKeys = 2,
    SendText = 3,

   /// <summary>
   /// 文件（夹）列表（改名）：执行时弹出路径选择浮层，选中后再打开。
   /// 按类型下拉顺序重排：<see cref="OpenFolderList"/> = 4、<see cref="RunScript"/> = 5。
   /// 历史 JSON 按数值序列化，本次为个人配置手动迁移（旧 4=运行脚本 → 新 5，旧 5=文件夹列表 → 新 4）。
   /// </summary>
    OpenFolderList = 4,

    RunScript = 5
}

/// <summary>变量类型。</summary>
public enum VariableType
{
    Text,
    Number,
    Integer,
    Boolean,
    DateTime,
    List,
    Dictionary,
    Dynamic,
    Image
}

/// <summary>面板触发方式。</summary>
public enum TriggerType
{
    MiddleButton,
    Hotkey,
    Both
}

/// <summary>上下文右键菜单的触发方式。</summary>
public enum ContextMenuTriggerType
{
   /// <summary>指定全局热键弹出（默认），如 Ctrl+Alt+M。</summary>
    Hotkey,
   /// <summary>右键纯点击弹出；右键拖动仍交给轮盘菜单（若启用）。</summary>
    RightButton
}

/// <summary>
/// 文本指令的触发终止符（文本指令）。
/// 用户在某程序输入框内输入「激活符 + 指令词」后，敲下下列按键之一即提交并触发对应动作。
/// </summary>
public enum TextCommandTrigger
{
   /// <summary>空格：最常用，输入「/date 」后空格触发（空格本身不保留）。</summary>
    Space,
   /// <summary>回车：输入「/mail」后回车触发（回车本身不保留）。</summary>
    Enter,
   /// <summary>Tab：输入「/run」后 Tab 触发（Tab 本身不保留）。</summary>
    Tab
}

/// <summary>
/// 文本注入方式。
/// 逐字键入（SendInput Unicode，10ms/字）兼容性最好但长文本慢；
/// 剪贴板粘贴（写剪贴板 → Ctrl+V → 还原旧剪贴板）几乎瞬时完成，但目标程序必须支持 Ctrl+V。
/// </summary>
public enum TextInputMode
{
   /// <summary>自动（默认）：短文本逐字键入，长文本走剪贴板粘贴。</summary>
    Auto,
   /// <summary>始终逐字键入（终端、游戏等不认 Ctrl+V 的程序用这个）。</summary>
    Type,
   /// <summary>始终走剪贴板粘贴（最快，结束后还原原剪贴板内容）。</summary>
    Paste
}
