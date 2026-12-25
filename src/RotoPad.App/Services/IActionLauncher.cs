using System.Collections.Generic;
using System.Threading.Tasks;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>动作执行器。</summary>
public interface IActionLauncher
{
   /// <param name="targetHwnd">执行键盘类动作时送回的目标窗口；为 0 时由模拟器自行取前台窗口。</param>
    Task ExecuteAsync(ActionBase action, IntPtr targetHwnd = default);

   /// <summary>执行动作，并注入事件输出变量到组合动作的变量上下文（供事件触发/自动运行调用）。</summary>
   /// <param name="eventOutput">事件输出键值对（如 format/text/processName/windowTitle）；null 表示无额外变量。</param>
    Task ExecuteAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput);

   /// <summary>
   /// 执行动作，并显式指定是否为交互式入口。
   /// 非交互入口（自动运行 / 事件触发）遇到文件夹列表动作时不弹浮层，改按 AutoRunIndex 处理。
   /// </summary>
   /// <param name="params">自动运行 / 事件触发里填的「运行参数」：组合动作里以变量 params 引用，「启动程序」类型追加为命令行参数。</param>
    Task ExecuteAsync(ActionBase action, IntPtr targetHwnd, IReadOnlyDictionary<string, object?>? eventOutput, bool interactive, string? @params = null);

   /// <summary>紧急停止：取消所有正在执行的动作，返回被取消的数量（没有动作在执行时返回 0）。</summary>
    int CancelAll();
}
