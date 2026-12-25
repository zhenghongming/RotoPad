using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 组合引擎流控契约回归：失败必须传播、内置步骤遵守 DelayAfter / Enabled，
/// 字符串列表按 docs 的逗号分隔语义遍历。
/// </summary>
public static class FlowRegressionTests
{
    public static async Task Run()
    {
        Console.WriteLine("流控契约回归:");
        await TestStepExceptionPropagates();
        await TestIfConditionErrorPropagates();
        await TestDelayAfterOnBuiltinStep();
        await TestDisabledElseSkipped();
        await TestEachCommaSeparatedString();
        await TestSensitiveParamsRedacted();
    }

    private static Step Step(string module, Dictionary<string, string>? p = null,
        List<Step>? children = null, int delayAfter = 0, bool enabled = true) => new()
    {
        Module = module,
        Params = p ?? new Dictionary<string, string>(),
        Children = children ?? new List<Step>(),
        DelayAfter = delayAfter,
        Enabled = enabled
    };

    private static async Task TestStepExceptionPropagates()
    {
        var reg = new ModuleRegistry();
        reg.RegisterModule(new ThrowingModule());
        var combo = new ComboAction
        {
            Name = "异常传播",
            Steps =
            {
                Step("Thrower"),
                Step("Assign", new() { ["target"] = "after", ["value"] = "should-not-run" })
            }
        };
        var ctx = new StepContext();
        Exception? caught = null;
        try
        {
            await new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        EngineSmokeTests.Assert("步骤异常向调用方传播", caught is InvalidOperationException, caught?.GetType().Name ?? "未抛异常");
        EngineSmokeTests.Assert("步骤异常后不再执行后续步骤", !ctx.Variables.ContainsKey("after"));
    }

    private static async Task TestIfConditionErrorPropagates()
    {
        var combo = new ComboAction
        {
            Name = "条件求值异常",
            Steps =
            {
                Step("If", new() { ["condition"] = "1 / 0 > 0" }, new()
                {
                    Step("Assign", new() { ["target"] = "then", ["value"] = "unexpected" })
                }),
                Step("Assign", new() { ["target"] = "after", ["value"] = "should-not-run" })
            }
        };
        var ctx = new StepContext();
        Exception? caught = null;
        try
        {
            await new ComboEngine(new ModuleRegistry()).ExecuteAsync(combo, ctx, CancellationToken.None);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        EngineSmokeTests.Assert("If 条件求值异常不被当作 false", caught is not null, caught?.Message ?? "未抛异常");
        EngineSmokeTests.Assert("If 条件异常后不执行后续步骤", !ctx.Variables.ContainsKey("after"));
    }

    private static async Task TestDelayAfterOnBuiltinStep()
    {
        var combo = new ComboAction
        {
            Name = "内置步骤等待",
            Steps = { Step("Assign", new() { ["target"] = "x", ["value"] = "1" }, delayAfter: 150) }
        };
        var sw = Stopwatch.StartNew();
        await new ComboEngine(new ModuleRegistry()).ExecuteAsync(combo, new StepContext(), CancellationToken.None);
        sw.Stop();

        EngineSmokeTests.Assert("Assign 的 DelayAfter 生效", sw.ElapsedMilliseconds >= 120,
            $"耗时 {sw.ElapsedMilliseconds}ms");
    }

    private static async Task TestDisabledElseSkipped()
    {
        var combo = new ComboAction
        {
            Name = "禁用否则",
            Steps =
            {
                Step("If", new() { ["condition"] = "false" }, new()
                {
                    Step("Else", children: new()
                    {
                        Step("Assign", new() { ["target"] = "branch", ["value"] = "should-not-run" })
                    }, enabled: false)
                })
            }
        };
        var ctx = new StepContext();
        await new ComboEngine(new ModuleRegistry()).ExecuteAsync(combo, ctx, CancellationToken.None);
        EngineSmokeTests.Assert("已禁用的子级 Else 不执行", !ctx.Variables.ContainsKey("branch"));
    }

    private static async Task TestEachCommaSeparatedString()
    {
        var spy = new SpyModule();
        var reg = new ModuleRegistry();
        reg.RegisterModule(spy);
        var combo = new ComboAction
        {
            Name = "逗号列表",
            Steps =
            {
                Step("Each", new() { ["list"] = "\"a, b , c\"", ["itemVar"] = "it" }, new()
                {
                    Step("Spy", new() { ["v"] = "@it" })
                })
            }
        };
        await new ComboEngine(reg).ExecuteAsync(combo, new StepContext(), CancellationToken.None);
        EngineSmokeTests.Assert("Each 将字符串按逗号拆分并 Trim",
            spy.Seen.Count == 3 && spy.Seen[0] == "a" && spy.Seen[1] == "b" && spy.Seen[2] == "c",
            string.Join("|", spy.Seen));
    }

    private static async Task TestSensitiveParamsRedacted()
    {
        var reg = new ModuleRegistry();
        reg.RegisterModule(new SpyModule());
        var combo = new ComboAction
        {
            Name = "日志脱敏",
            Steps =
            {
                Step("Spy", new() { ["v"] = "ok", ["apiKey"] = "TOP-SECRET-VALUE", ["password"] = "p@ss" })
            }
        };
        var logs = new List<string>();
        using (EngineTrace.PushScope(logs.Add))
        {
            await new ComboEngine(reg).ExecuteAsync(combo, new StepContext(), CancellationToken.None);
        }

        string all = string.Join("\n", logs);
        EngineSmokeTests.Assert("EngineTrace：敏感键值不写入日志",
            all.Contains("apiKey=***", StringComparison.Ordinal)
            && all.Contains("password=***", StringComparison.Ordinal)
            && !all.Contains("TOP-SECRET-VALUE", StringComparison.Ordinal)
            && !all.Contains("p@ss", StringComparison.Ordinal),
            all);
    }

    private sealed class ThrowingModule : IActionModule
    {
        public string Type => "Thrower";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct) =>
            throw new InvalidOperationException("boom");
    }
}
