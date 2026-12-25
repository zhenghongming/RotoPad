using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RotoPad.Core.Engine;

/// <summary>流控信号（break / continue / stop）。</summary>
public enum FlowSignal
{
    None,
    Break,
    Continue,
    Stop
}

/// <summary>模块执行结果。</summary>
public class ModuleResult
{
    public Dictionary<string, object?> Outputs { get; set; } = new();

    public FlowSignal Signal { get; set; } = FlowSignal.None;
}

/// <summary>
/// 步骤执行上下文：已解析的参数、变量表读写、取消令牌、用户交互回调。
/// 引擎填充并在步骤间传递。
/// </summary>
public class StepContext
{
   /// <summary>变量表（步骤间传值）。</summary>
    public Dictionary<string, object?> Variables { get; set; } = new();

   /// <summary>已解析的当前步骤参数（键 → 值，可能为字符串/数字/列表等）。</summary>
    public Dictionary<string, object?> Params { get; set; } = new();

   /// <summary>输出映射：模块输出的键 → 变量名（引擎据此写回变量表）。</summary>
    public Dictionary<string, string> OutputMap { get; set; } = new();

   /// <summary>动作触发时的目标窗口（SendKeys/SendText/获取选中文本 用）。</summary>
    public IntPtr TargetHwnd { get; set; }

    public CancellationToken Cancellation { get; set; }

   /// <summary>请求用户输入（供编辑器与运行时请求输入）。</summary>
    public Func<string, Task<string?>>? RequestInput { get; set; }

   /// <summary>弹出提示（Toast / 气泡）。</summary>
    public Action<string>? Notify { get; set; }

   /// <summary>写日志。为 null 时模块自行决定输出目标（默认写日志文件）。编辑器试运行会接运行日志面板。</summary>
    public Action<string>? Log { get; set; }

   /// <summary>按字符串读取参数（缺失或 null 时返回空字符串）。</summary>
    public string GetParam(string key) =>
        Params.TryGetValue(key, out object? v) && v is not null
            ? ExpressionEngine.Stringify(v)
            : string.Empty;

   /// <summary>按字符串读取参数（缺失时返回默认值）。</summary>
    public string GetParam(string key, string fallback) =>
        Params.TryGetValue(key, out object? v) && v is not null
            ? ExpressionEngine.Stringify(v)
            : fallback;
}

/// <summary>
/// 动作模块执行契约。新增模块只需实现此接口并在 ModuleRegistry 注册。
/// </summary>
public interface IActionModule
{
    string Type { get; }

    Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct);
}
