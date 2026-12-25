using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Services;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>事件触发引擎的 single-flight 合并与取消行为。</summary>
public static class EventTriggerRegressionTests
{
    public static async Task Run()
    {
        Console.WriteLine("事件触发合并回归:");
        await TestBurstCoalescesToLatest();
        await TestDelayedDispatchCancelledByDispose();
    }

    private static EventTriggerRule NewRule(int delaySeconds = 0) => new()
    {
        Id = "event-regression",
        EventType = "TestEvent",
        ActionRef = "target",
        Description = "回归规则",
        Enabled = true,
        DelaySeconds = delaySeconds
    };

    private static async Task TestBurstCoalescesToLatest()
    {
        var rule = NewRule();
        var seen = new List<int>();
        var firstGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;

        Task Execute(string _, string? __, IReadOnlyDictionary<string, object?>? output)
        {
            int no = Convert.ToInt32(output?["n"] ?? -1);
            seen.Add(no);
            int call = calls++;
            if (call == 0) return firstGate.Task;
            if (call == 1) secondDone.TrySetResult(true);
            return Task.CompletedTask;
        }

        var engine = new EventTriggerEngine(
            new[] { rule },
            _ => new SimpleAction { Id = "target", Name = "target" },
            Execute);
        using var cts = new CancellationTokenSource();

        engine.HandleEvent("TestEvent", new Dictionary<string, object?> { ["n"] = 0 }, cts.Token);
        for (int i = 1; i <= 19; i++)
        {
            engine.HandleEvent("TestEvent", new Dictionary<string, object?> { ["n"] = i }, cts.Token);
        }

        EngineSmokeTests.AssertEq("事件风暴：运行中只保留一条待执行，不堆任务", seen.Count, 1);
        firstGate.TrySetResult(true);
        await Task.WhenAny(secondDone.Task, Task.Delay(2000));
        await Task.Delay(150);
        EngineSmokeTests.Assert("事件风暴：合并为首次 + 最新一条",
            seen.Count == 2 && seen[0] == 0 && seen[1] == 19,
            string.Join(",", seen));

        cts.Cancel();
        engine.Dispose();
    }

    private static async Task TestDelayedDispatchCancelledByDispose()
    {
        var rule = NewRule(delaySeconds: 1);
        int runs = 0;
        var engine = new EventTriggerEngine(
            new[] { rule },
            _ => new SimpleAction { Id = "target", Name = "target" },
            (_, __, ___) => { runs++; return Task.CompletedTask; });

        engine.Start();
        engine.HandleEvent("TestEvent", new Dictionary<string, object?>());
        engine.Dispose();
        await Task.Delay(1200);
        EngineSmokeTests.AssertEq("事件延迟触发：Dispose 后取消待执行任务", runs, 0);
    }
}
