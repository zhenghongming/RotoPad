using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Models;

namespace RotoPad.Core.Engine;

/// <summary>
/// 组合动作执行引擎。
/// 负责：初始化变量表 → 顺序执行步骤 → 内置流控（If/Else、Each、Repeat、Group、
/// Break、Continue、Stop、Assign、Comment、Delay）→ 模块分发 → 输出映射 → delayAfter。
/// </summary>
public class ComboEngine
{
    private readonly IModuleRegistry _registry;

   /// <summary>当前组合动作声明的变量表（名称 → 声明），供 Assign 按声明类型强转赋值。</summary>
    private readonly Dictionary<string, Variable> _declared = new(StringComparer.Ordinal);

   /// <summary>循环体全是同步步骤时不会自然让出线程，每隔这么多轮让出一次，
   /// 让取消（紧急停止）与界面输入有机会被处理。</summary>
    private const int YieldEveryIterations = 50;

    public ComboEngine(IModuleRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public async Task ExecuteAsync(ComboAction combo, StepContext baseCtx, CancellationToken ct)
    {
   // StepContext.Variables 即“活变量表”：既承载调用方传入的初始值（如动作入参），
        // 也承载执行过程中所有赋值与模块输出的最终结果（出参）。这里仅在调用方未提供
        // 同名变量时填入组合动作声明的默认值，绝不覆盖调用方显式传入的值。
        _declared.Clear();
        foreach (var v in combo.Variables)
        {
            if (v.Name.Length > 0)
            {
                _declared[v.Name] = v;
            }
        }

        foreach (var v in combo.Variables)
        {
            if (!baseCtx.Variables.ContainsKey(v.Name))
            {
                baseCtx.Variables[v.Name] = CoerceDefault(v);
            }
        }

        var ctx = new StepContext
        {
            Variables = baseCtx.Variables,
            TargetHwnd = baseCtx.TargetHwnd,
            Cancellation = ct,
            RequestInput = baseCtx.RequestInput,
            Notify = baseCtx.Notify,
            Log = baseCtx.Log
        };

        EngineTrace.Log($"组合动作「{combo.Name}」开始执行（{combo.Steps.Count} 个顶层步骤）");
        await RunStepsAsync(combo.Steps, ctx, ct);
        EngineTrace.Log($"组合动作「{combo.Name}」执行结束");
    }

   // ---------------- 步骤列表 ----------------
    private async Task<FlowSignal> RunStepsAsync(List<Step> steps, StepContext ctx, CancellationToken ct)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];

   // 兼容「顶层 Else」——编辑器允许把「否则」加成与「如果」平级的步骤，
   // 但 DoIf 原来只在 If.Children 里找 Else，顶层 Else 会落到“未注册的模块”被静默跳过
   //（用户实测：未选中文字时的 Toast 提示一直不弹）。
   // 紧跟在 If 后面的顶层 Else 由下面的分支消费；孤立的 Else 直接跳过并提示。
            if (string.Equals(step.Module, "Else", StringComparison.Ordinal))
            {
                EngineTrace.Warn("「否则」必须放在「如果」下面（作为子步骤），或紧跟在「如果」之后；已跳过孤立的否则");
                continue;
            }

   // 顶层 Else 紧跟 If：交给 DoIf 一并处理——条件只求值一次，且 If 被禁用时 Else 一并跳过。
   // （旧实现在 If 分支执行完后重算一次条件来决定是否跑顶层 Else，分支一旦改写了条件里的变量，
   //   就会出现两个分支都执行；禁用的 If 其 Else 也会照跑。）
            Step? topLevelElse = string.Equals(step.Module, "If", StringComparison.Ordinal)
                                 && i + 1 < steps.Count
                                 && string.Equals(steps[i + 1].Module, "Else", StringComparison.Ordinal)
                ? steps[i + 1]
                : null;

            FlowSignal sig;
            if (topLevelElse is not null)
            {
                i++; // 这个 Else 归前一个 If 管，别再当独立步骤跑
                if (!step.Enabled)
                {
                    continue;
                }

                if (ct.IsCancellationRequested)
                {
                    return FlowSignal.Stop;
                }

                sig = await RunStepCoreAsync(step, ctx, ct, topLevelElse.Enabled ? topLevelElse : null);
            }
            else
            {
                sig = await RunStepAsync(step, ctx, ct);
            }

            if (sig == FlowSignal.Stop)
            {
                return FlowSignal.Stop;
            }

            if (sig == FlowSignal.Break || sig == FlowSignal.Continue)
            {
                return sig; // 交由外层循环处理
            }
        }

        return FlowSignal.None;
    }

    /// <summary>只算 If 的条件真假；供 DoIf 与顶层 Else 兼容逻辑共用。</summary>
    private static bool EvaluateIfCondition(Step step, StepContext ctx)
    {
        object? cond = ExpressionEngine.Eval(
            step.Params.TryGetValue("condition", out var c) ? c : string.Empty, ctx.Variables);
        return ExpressionEngine.Truthy(cond);
    }

    private async Task<FlowSignal> RunStepAsync(Step step, StepContext ctx, CancellationToken ct)
    {
        if (!step.Enabled)
        {
            return FlowSignal.None;
        }

        if (ct.IsCancellationRequested)
        {
            return FlowSignal.Stop;
        }

        return await RunStepCoreAsync(step, ctx, ct, null);
    }

   /// <summary>执行单个步骤（启用与取消检查已由调用方完成）。
   /// <paramref name="topLevelElse"/> 为紧跟在该 If 之后的顶层「否则」步骤（仅 If 步骤使用）。</summary>
    private async Task<FlowSignal> RunStepCoreAsync(Step step, StepContext ctx, CancellationToken ct, Step? topLevelElse)
    {
        try
        {
            FlowSignal signal;
            switch (step.Module)
            {
                case "Comment":
                    signal = FlowSignal.None;
                    break;
                case "Assign":
                    DoAssign(step, ctx);
                    signal = FlowSignal.None;
                    break;
                case "Delay":
                    await DoDelay(step, ctx, ct);
                    signal = FlowSignal.None;
                    break;
                case "Group":
                    signal = await RunStepsAsync(step.Children, ctx, ct);
                    break;
                case "If":
                    signal = await DoIf(step, ctx, ct, topLevelElse);
                    break;
                case "Each":
                    signal = await DoEach(step, ctx, ct);
                    break;
                case "Repeat":
                    signal = await DoRepeat(step, ctx, ct);
                    break;
                case "Break":
                    signal = FlowSignal.Break;
                    break;
                case "Continue":
                    signal = FlowSignal.Continue;
                    break;
                case "Stop":
                    signal = FlowSignal.Stop;
                    break;
                default:
                    signal = await RunModuleAsync(step, ctx, ct);
                    break;
            }

            // 「完成后等待」属于所有步骤的统一语义（编辑器对内置流控步骤也展示该字段）。
            // Stop 是立即终止动作，不再等待；其余信号（含 Break/Continue）按用户配置等待后再交给外层。
            if (signal != FlowSignal.Stop && step.DelayAfter > 0)
            {
                await Task.Delay(step.DelayAfter, ct);
            }

            return signal;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
   // 用户取消（紧急停止）不是执行错误：按 Stop 处理，不再记成“执行异常”。
            EngineTrace.Log("执行已取消");
            return FlowSignal.Stop;
        }
        catch (Exception ex)
        {
            EngineTrace.Warn($"步骤「{step.Module}」执行异常：{ex.Message}");
            // 失败不能伪装成「正常结束」：调用方需要据此阻止后续动作并提示用户。
            throw;
        }
    }

   // ---------------- 模块分发 ----------------
    private async Task<FlowSignal> RunModuleAsync(Step step, StepContext ctx, CancellationToken ct)
    {
        var module = _registry.GetModule(step.Module);
        if (module is null)
        {
            EngineTrace.Warn($"未注册的模块：{step.Module}");
            return FlowSignal.None;
        }

   // 解析当前步骤参数
   // 语言标记为 csharp 的参数（RunCSharp.script / RunCSharpExpr.expr）按原始 C# 代码
   // 直接传给模块，不经过 ValueResolver 的 $= / $$= / @ 预处理——避免 C# 字符串/逐字标识符里的
   // @name 被当作变量替换，也避免与参数提示里的「$= 表达式」写法混淆；C# 里读写变量请用 Vars["名称"]。
        var meta = _registry.GetMeta(step.Module);
        var resolved = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in step.Params)
        {
            bool rawCode = meta is not null && meta.Params.Any(p =>
                p.Key == kv.Key && string.Equals(p.Language, "csharp", StringComparison.OrdinalIgnoreCase));
            resolved[kv.Key] = rawCode ? kv.Value : ValueResolver.Resolve(kv.Value, ctx.Variables);
        }

        ctx.Params = resolved;

   // 把「实际传进去的参数」和「返回的输出」写进引擎日志。
   // 编辑器「运行日志」就是 EngineTrace 的 Sink，用户能直接看到 @text 被替换成了什么、
   // 上一步的输出是不是空的 —— 以前这类问题只能靠猜。
        EngineTrace.Log($"[{step.Module}] 参数：{DescribeParams(resolved, step.Module)}");

        var result = await module.ExecuteAsync(ctx, ct);
        ApplyOutputs(step, result, ctx.Variables);

        EngineTrace.Log($"[{step.Module}] 输出：{DescribeParams(result?.Outputs, step.Module)}");

        return result?.Signal ?? FlowSignal.None;
    }

   /// <summary>
   /// 把参数字典渲染成一行日志：值截断到 80 字，避免把长文本/大对象刷进日志面板。
   /// </summary>
    private static string DescribeParams(IDictionary<string, object?>? values, string? module = null)
    {
        if (values is null || values.Count == 0)
        {
            return "（无）";
        }

        var parts = new List<string>(values.Count);
        foreach (var kv in values)
        {
            if (IsSensitiveParam(kv.Key, module))
            {
                parts.Add($"{kv.Key}=***");
                continue;
            }

            string text = kv.Value switch
            {
                null => "null",
                string s when s.Length > 80 => s[..80] + $"…（共 {s.Length} 字）",
                string s => s.Replace("\r", "\\r").Replace("\n", "\\n"),
                bool b => b ? "true" : "false",
                _ => ExpressionEngine.Stringify(kv.Value)
            };

            parts.Add($"{kv.Key}={text}");
        }

        return string.Join("，", parts);
    }

    private static bool IsSensitiveParam(string key, string? module)
    {
        string k = key.ToLowerInvariant();
        if (k.Contains("password", StringComparison.Ordinal)
            || k.Contains("passwd", StringComparison.Ordinal)
            || k.Equals("pwd", StringComparison.Ordinal)
            || k.Contains("secret", StringComparison.Ordinal)
            || k.Contains("token", StringComparison.Ordinal)
            || k.Contains("apikey", StringComparison.Ordinal)
            || k.Contains("api_key", StringComparison.Ordinal)
            || k.Contains("authorization", StringComparison.Ordinal)
            || k.Contains("cookie", StringComparison.Ordinal)
            || k.Contains("credential", StringComparison.Ordinal))
        {
            return true;
        }

        if (k == "text" && module is "SetClipboard" or "GetClipboardText" or "GetSelectedText")
        {
            return true;
        }

        return false;
    }

    private static void ApplyOutputs(Step step, ModuleResult? result, Dictionary<string, object?> vars)
    {
        if (result?.Outputs is null)
        {
            return;
        }

        foreach (var kv in result.Outputs)
        {
            string varName = step.Outputs.TryGetValue(kv.Key, out var mapped) && !string.IsNullOrEmpty(mapped)
                ? mapped
                : kv.Key;
            vars[varName] = kv.Value;
        }
    }

   // ---------------- 流控：Assign ----------------
    private void DoAssign(Step step, StepContext ctx)
    {
        if (!step.Params.TryGetValue("target", out var target) || string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        string name = target!.TrimStart('@').Trim();
        if (name.Length == 0)
        {
            return;
        }

        object? value = ValueResolver.Resolve(
            step.Params.TryGetValue("value", out var v) ? v : string.Empty, ctx.Variables);
        ctx.Variables[name] = CoerceAssigned(name, value);
    }

   /// <summary>
   /// Assign 写回时按变量的声明类型强转。字面量赋值（如 `Assign count 10`）经 ValueResolver 得到的是字符串，
   /// 若该变量在变量表里声明为 Number / Integer / Boolean，则转成对应类型，保证后续
   /// `@count + 1`、`@count < 9` 是数值语义。未声明或声明为其它类型时原样写入；
   /// 解析不了的值也原样写入，让问题在运行日志里可见。
   /// </summary>
    private object? CoerceAssigned(string name, object? value)
    {
        if (value is not string s || !_declared.TryGetValue(name, out var decl))
        {
            return value;
        }

        switch (decl.Type)
        {
            case VariableType.Number:
            case VariableType.Integer:
                return double.TryParse(s, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : value;
            case VariableType.Boolean:
                return bool.TryParse(s, out bool b) ? b : value;
            default:
                return value;
        }
    }

   // ---------------- 流控：Delay ----------------
    private async Task DoDelay(Step step, StepContext ctx, CancellationToken ct)
    {
        object? ms = ValueResolver.Resolve(
            step.Params.TryGetValue("milliseconds", out var v) ? v : string.Empty, ctx.Variables);
        int delay = (int)Math.Round(ExpressionEngine.ToNum(ms));
        if (delay > 0)
        {
            await Task.Delay(delay, ct);
        }
    }

   // ---------------- 流控：If / Else ----------------
    private async Task<FlowSignal> DoIf(Step step, StepContext ctx, CancellationToken ct, Step? topLevelElse = null)
    {
   // 条件只在这里求值一次：分支执行可能改写条件里的变量，不能等分支跑完再重算。
        bool truthy = EvaluateIfCondition(step, ctx);

        if (truthy)
        {
            var thenSteps = step.Children.Where(c => c.Module != "Else").ToList();
            return await RunStepsAsync(thenSteps, ctx, ct);
        }

        var elseSteps = step.Children.Where(c => c.Module == "Else" && c.Enabled).ToList();
        if (elseSteps.Count == 0 && topLevelElse is not null)
        {
            elseSteps.Add(topLevelElse);   // 没有子级 Else 时才轮到紧跟其后的顶层 Else
        }

        if (elseSteps.Count == 0)
        {
            return FlowSignal.None;
        }

        foreach (var e in elseSteps)
        {
            FlowSignal sig = await RunStepsAsync(e.Children, ctx, ct);
            if (sig == FlowSignal.Stop)
            {
                return FlowSignal.Stop;
            }

            if (sig == FlowSignal.Break || sig == FlowSignal.Continue)
            {
                return sig;
            }
        }

        return FlowSignal.None;
    }

   // ---------------- 流控：Each ----------------
    private async Task<FlowSignal> DoEach(Step step, StepContext ctx, CancellationToken ct)
    {
        object? listObj = ValueResolver.Resolve(
            step.Params.TryGetValue("list", out var v) ? v : string.Empty, ctx.Variables);
        string itemVar = (step.Params.TryGetValue("itemVar", out var iv) ? iv : string.Empty)?.Trim() ?? string.Empty;
        if (itemVar.Length == 0)
        {
            itemVar = "item";   // 缺省循环变量名（与参数提示一致；此前缺省值是永不生效的死代码）
        }

        string indexVar = (step.Params.TryGetValue("indexVar", out var ix) ? ix : string.Empty)?.Trim() ?? string.Empty;

        var items = ToList(listObj);
        int idx = 0;
        int sinceYield = 0;
        foreach (var item in items)
        {
            if (ct.IsCancellationRequested)
            {
                return FlowSignal.Stop;
            }

            if (++sinceYield >= YieldEveryIterations)
            {
                sinceYield = 0;
                await Task.Yield();
            }

            ctx.Variables[itemVar] = item;
            if (indexVar.Length > 0)
            {
                ctx.Variables[indexVar] = idx;
            }

            FlowSignal sig = await RunStepsAsync(step.Children, ctx, ct);
            if (sig == FlowSignal.Stop)
            {
                return FlowSignal.Stop;
            }

            if (sig == FlowSignal.Break)
            {
                break;
            }

            idx++;
        }

        return FlowSignal.None;
    }

   // ---------------- 流控：Repeat ----------------
    private async Task<FlowSignal> DoRepeat(Step step, StepContext ctx, CancellationToken ct)
    {
        const int maxIter = 100000;
        string whileRaw = (step.Params.TryGetValue("while", out var w) ? w : string.Empty)?.Trim() ?? string.Empty;
        string countRaw = (step.Params.TryGetValue("count", out var c) ? c : string.Empty)?.Trim() ?? string.Empty;

        if (whileRaw.Length > 0)
        {
            int guard = 0;
            int sinceYield = 0;
            while (guard++ < maxIter)
            {
                if (ct.IsCancellationRequested)
                {
                    return FlowSignal.Stop;
                }

                if (++sinceYield >= YieldEveryIterations)
                {
                    sinceYield = 0;
                    await Task.Yield();
                }

                bool go = ExpressionEngine.Truthy(ExpressionEngine.Eval(whileRaw, ctx.Variables));

                if (!go)
                {
                    break;
                }

                FlowSignal sig = await RunStepsAsync(step.Children, ctx, ct);
                if (sig == FlowSignal.Stop)
                {
                    return FlowSignal.Stop;
                }

                if (sig == FlowSignal.Break)
                {
                    break;
                }
            }
        }
        else
        {
            int count = (int)Math.Round(ExpressionEngine.ToNum(
                ValueResolver.Resolve(countRaw, ctx.Variables)));
            int sinceYield = 0;
            for (int k = 0; k < count && k < maxIter; k++)
            {
                if (ct.IsCancellationRequested)
                {
                    return FlowSignal.Stop;
                }

                if (++sinceYield >= YieldEveryIterations)
                {
                    sinceYield = 0;
                    await Task.Yield();
                }

                FlowSignal sig = await RunStepsAsync(step.Children, ctx, ct);
                if (sig == FlowSignal.Stop)
                {
                    return FlowSignal.Stop;
                }

                if (sig == FlowSignal.Break)
                {
                    break;
                }
            }
        }

        return FlowSignal.None;
    }

   // ---------------- 工具 ----------------
    private static object? CoerceDefault(Variable v)
    {
        switch (v.Type)
        {
            case VariableType.List:
                return new List<object?>();
            case VariableType.Dictionary:
                return new Dictionary<string, object?>();
            case VariableType.Number:
            case VariableType.Integer:
                return double.TryParse(v.Default, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : 0d;
            case VariableType.Boolean:
                return bool.TryParse(v.Default, out bool b) && b;
            default:
                return v.Default;
        }
    }

    private static List<object?> ToList(object? obj)
    {
        if (obj is null)
        {
            return new List<object?>();
        }

        if (obj is string s)
        {
            // 界面与手册约定的字符串列表写法：a,b,c（也接受带一层引号的 "a,b,c"）。
            s = s.Trim();
            if (s.Length >= 2
                && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
            {
                s = s[1..^1];
            }

            if (s.Length == 0)
            {
                return new List<object?>();
            }

            return s.Split(',')
                .Select(part => part.Trim())
                .Where(part => part.Length > 0)
                .Select(part => (object?)part)
                .ToList();
        }

        if (obj is IEnumerable enumerable)
        {
            var list = new List<object?>();
            foreach (var item in enumerable)
            {
                list.Add(item);
            }

            return list;
        }

        return new List<object?> { obj };
    }
}
