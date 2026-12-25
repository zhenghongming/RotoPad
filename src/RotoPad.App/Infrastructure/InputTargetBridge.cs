using System;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 「当前应该把输入发到哪里」的静态桥。
/// <para>
/// 背景：组合动作编辑器里点「▶ 运行（调试）」时，前台窗口就是**编辑器自己**，
/// 旧的调试入口把 <c>StepContext.TargetHwnd</c> 写成了 <see cref="IntPtr.Zero"/>，
/// 于是「获取选中文本」的 Ctrl+C、以及各种键入都发给了编辑器 ——
/// 选中文本拿不到（剪贴板是旧内容或空），后面 `@text` 自然搜不出东西。
/// </para>
/// <para>
/// App 在启动时把「最近一个非本进程的前台窗口」（全局鼠标钩子里记录的那份）挂到这个委托上；
/// 编辑器等 UI 层只依赖本类，不反向依赖 App。
/// </para>
/// </summary>
public static class InputTargetBridge
{
   /// <summary>App 注入：取「最后一个非本进程的前台窗口」句柄（拿不到返回 <see cref="IntPtr.Zero"/>）。</summary>
    public static Func<IntPtr>? LastExternalForeground { get; set; }

   /// <summary>取最后一个非本进程的前台窗口；未注入或无有效窗口时返回 <see cref="IntPtr.Zero"/>。</summary>
    public static IntPtr GetLastExternalForeground()
    {
        try
        {
            return LastExternalForeground?.Invoke() ?? IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

   /// <summary>
   /// App 注入：取「**此刻**的前台窗口，且不能是本进程的窗口」（拿不到返回 <see cref="IntPtr.Zero"/>）。
   /// 用于编辑器调试运行在“没记住外部窗口”时的兜底 —— 倒计时结束再问一次。
   /// </summary>
    public static Func<IntPtr>? CurrentExternalForeground { get; set; }

   /// <summary>取此刻的外部前台窗口；未注入 / 前台是本程序时返回 <see cref="IntPtr.Zero"/>。</summary>
    public static IntPtr GetCurrentExternalForeground()
    {
        try
        {
            return CurrentExternalForeground?.Invoke() ?? IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

   /// <summary>
   /// 本程序**自己窗口里**的选区（由编辑器提供：最后获得键盘焦点的文本框的 SelectedText）。
   /// <para>
   /// 为什么需要它：在编辑器里选中文字后点「▶ 运行」，按钮会把焦点抢走，
   /// 选中高亮消失、UIA 的焦点控件变成按钮 → 取词拿不到。
   /// 但 WPF 文本框失焦只是不画高亮，`SelectedText` 仍然保留 —— 由 UI 层直接读最可靠。
   /// </para>
   /// </summary>
    public static Func<string>? OwnWindowSelection { get; set; }

   /// <summary>取本程序窗口内的选区文本；没有时返回空串。</summary>
    public static string GetOwnWindowSelection()
    {
        try
        {
            return OwnWindowSelection?.Invoke() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
