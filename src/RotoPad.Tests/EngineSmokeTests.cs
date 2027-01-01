using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 离线引擎冒烟测试：零 Windows/UI 依赖，仅引用 Core，
/// 用“假模块”验证 ExpressionEngine / ValueResolver / ComboEngine 的核心行为。
/// 任何断言失败会抛异常并以非零退出码结束。
/// </summary>
public static class EngineSmokeTests
{
    internal static int _passed;
    internal static int _failed;

    [STAThread]
    public static async Task<int> Main()
    {
        EngineTrace.Sink = m => Console.WriteLine("  [engine] " + m);

        try
        {
            TestExpressionEngine();
            TestValueResolver();
            await TestAssignAndModuleOutput();
            await TestAssignTypedByDeclaration();
            await TestIfElse();
            await TestTopLevelElseEvaluatedOnce();
            await TestEach();
            await FlowRegressionTests.Run();
            await TestRepeatCountWithBreak();
            await TestRepeatWhileWithContinue();
            await TestCancellationStopsLoop();
            await TestDelay();
            await TestStop();
            await TestGroupNesting();
            await SerializationTests.Run();
            DataMaintenanceTests.Run();
            await JsonFileStoreTests.Run();
            AutomationTests.Run();
            FileModuleTests.Run();
            FileOpsTests.Run();
            await TestStepContextLogRouting();
            await TestCSharpRawParam();
            await RunScriptTests.Run();
            ScriptArgsTests.Run();
            NumericInputTests.Run();
            NumericUpDownTests.Run();
            ScriptReferencePathTests.Run();
            ExpressionFunctionCatalogTests.Run();
            RadialMenuCapacityTests.Run();
            ScriptProcessRunnerTests.Run();
            EventSourceTests.Run();
            PanelSearchTests.Run();
            ContextPageMatcherTests.Run();
            TextCommandMatcherTests.Run();
            AppearanceTests.Run();
            GestureRecognizerTests.Run();
            SampleActionLibraryTests.Run();
            ActionSearchTests.Run();
            ActionPackageTests.Run();
            LauncherVmTests.Run();
            ComboVariableUsageTests.Run();
            HotkeyConflictDetectorTests.Run();
            await FloatingButtonConfigTests.Run();
            FloatingGeometryTests.Run();
            FeatureModulesTests.Run();
            ShortcutIconTests.Run();
            await PageVisibilityTests.Run();
            GroupSelectionTests.Run();
            SlotPositionTests.Run();
            RecycleRestoreTests.Run();
            LogRetentionTests.Run();
            FolderListTests.Run();
            TextListTests.Run();
            RadialSlotMoverTests.Run();
            RadialSubActionSelectionTests.Run();
            ConfigDraftTests.Run();
            ActionReferenceCleanerTests.Run();
            StyleCatalogTests.Run();
            Radial3DStyleTests.Run();
            RadialConfigBoundsTests.Run();
            Radial2DVisualTests.Run();
            Radial3DVisualTests.Run();
            TextInputPolicyTests.Run();
            CSharpHighlighterTests.Run();
            P2RegressionTests.Run();
            CoreSemanticsRegressionTests.Run();
            OverlayKeyboardRegressionTests.Run();
            await AppRegressionTests.Run();
            await EventTriggerRegressionTests.Run();
            await PersistenceRegressionTests.Run();
            await ScriptWorkerRegressionTests.Run();
            PackageImportRegressionTests.Run();
        }
        catch (Exception ex)
        {
            Console.WriteLine("致命错误：" + ex);
            _failed++;
        }

        Console.WriteLine();
        Console.WriteLine($"通过 {_passed} 项，失败 {_failed} 项");
        return _failed == 0 ? 0 : 1;
    }

   // ---------------- 断言工具 ----------------
    internal static void Assert(string name, bool ok, string? detail = null)
    {
        if (ok)
        {
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}" + (detail is not null ? $"  ({detail})" : string.Empty));
        }
    }

    internal static void AssertEq<T>(string name, T actual, T expected)
    {
        bool ok;
        if (actual is null && expected is null)
        {
            ok = true;
        }
        else if (actual is null || expected is null)
        {
            ok = false;
        }
        else if (IsNumeric(actual) && IsNumeric(expected))
        {
            ok = Math.Abs(Convert.ToDouble(actual) - Convert.ToDouble(expected)) < 1e-9;
        }
        else
        {
            ok = Equals(actual, expected);
        }

        Assert(name, ok, $"actual={actual}, expected={expected}");
    }

    private static bool IsNumeric(object? o) =>
        o is not null && Type.GetTypeCode(o.GetType()) is TypeCode.Int32 or TypeCode.Int64
            or TypeCode.Double or TypeCode.Single or TypeCode.Decimal;

   // ---------------- 表达式引擎 ----------------
    private static void TestExpressionEngine()
    {
        Console.WriteLine("ExpressionEngine:");
        AssertEq("算术优先级", ExpressionEngine.Eval("1 + 2 * 3", Vars()), 7d);
        AssertEq("字符串拼接", ExpressionEngine.Eval("\"abc\" + \"def\"", Vars()), "abcdef");
        AssertEq("Len 函数", ExpressionEngine.Eval("Len(\"hello\")", Vars()), 5);
        AssertEq("Upper 函数", ExpressionEngine.Eval("Upper(\"ab\")", Vars()), "AB");
        AssertEq("逻辑与", ExpressionEngine.Eval("3 > 2 && 1 < 2", Vars()), true);
        AssertEq("比较或", ExpressionEngine.Eval("1 == 2 || 2 == 2", Vars()), true);
        AssertEq("Substring", ExpressionEngine.Eval("Substring(\"hello\", 1, 3)", Vars()), "ell");
        AssertEq("Contains", ExpressionEngine.Eval("Contains(\"hello\", \"ll\")", Vars()), true);
        AssertEq("字符串长度成员", ExpressionEngine.Eval("\"hi\".Length", Vars()), 2);
        AssertEq("字符串索引", ExpressionEngine.Eval("\"abc\"[1]", Vars()), "b");
        AssertEq("取反", ExpressionEngine.Eval("!false", Vars()), true);
        AssertEq("变量代入", ExpressionEngine.Eval("x * 2", Vars(("x", 21))), 42d);
        AssertEq("取模", ExpressionEngine.Eval("10 % 3", Vars()), 1d);
        AssertEq("变量比较为真", ExpressionEngine.Eval("x > 5", Vars(("x", 9))), true);
        AssertEq("变量比较为假", ExpressionEngine.Eval("x > 5", Vars(("x", 3))), false);
   // 特殊标识符 Vars：映射回变量表本身，使 $=Vars["x"] 与脚本里 Vars["x"] 一致
        AssertEq("Vars[键] 取值", ExpressionEngine.Eval("Vars[\"greeting\"]", Vars(("greeting", "你好"))), "你好");
        AssertEq("Vars[键] 参与运算", ExpressionEngine.Eval("Vars[\"n\"] + 1", Vars(("n", 41))), 42d);
        AssertEq("Vars 与直接变量等价", ExpressionEngine.Eval("Vars[\"x\"] * 2", Vars(("x", 21))), 42d);

   // 短路求值：左侧已能决定结果时右侧不求值（否则右侧的除零会抛异常，整个条件被判为假）
        AssertEq("|| 短路（右侧除零不执行）",
            ExpressionEngine.Eval("1 == 1 || 1 / zero > 0", Vars(("zero", 0))), true);
        AssertEq("|| 左假时右侧才求值",
            ExpressionEngine.Eval("1 == 2 || 10 / two == 5", Vars(("two", 2))), true);
        AssertEq("&& 短路（右侧除零不执行）",
            ExpressionEngine.Eval("zero == 1 && 1 / zero > 0", Vars(("zero", 0))), false);
        AssertEq("&& 左真时右侧才求值",
            ExpressionEngine.Eval("zero == 0 && 10 / two == 5", Vars(("zero", 0), ("two", 2))), true);

   // 两侧都“像数字”时按数值比较 / 判等，而不是字典序
        AssertEq("数字字符串比较（10 不小于 9）", ExpressionEngine.Eval("count < 9", Vars(("count", "10"))), false);
        AssertEq("数字字符串比较（10 大于 9）", ExpressionEngine.Eval("count > 9", Vars(("count", "10"))), true);
        AssertEq("数字字符串判等", ExpressionEngine.Eval("count == 10", Vars(("count", "10.0"))), true);
        AssertEq("数字与数字字符串相加", ExpressionEngine.Eval("count + 1", Vars(("count", "10"))), 11d);
        AssertEq("两个数字字符串仍按字符串拼接", ExpressionEngine.Eval("a + b", Vars(("a", "010"), ("b", "123"))), "010123");
        AssertEq("非数字字符串仍按字典序", ExpressionEngine.Eval("a < b", Vars(("a", "abc"), ("b", "abd"))), true);
        AssertEq("数字字符串与数字按算术相加（007 + 1）", ExpressionEngine.Eval("a + 1", Vars(("a", "007"))), 8d);
    }

   // ---------------- 参数解析 ----------------
    private static void TestValueResolver()
    {
        Console.WriteLine("ValueResolver:");
        var v = Vars(("name", "World"));
        AssertEq("字面量", ValueResolver.Resolve("plain", v), "plain");
        AssertEq("直接变量 @", ValueResolver.Resolve("@name", v), "World");
        AssertEq("插值 $$=", ValueResolver.Resolve("$$=Hello {name}!", v), "Hello World!");
        AssertEq("表达式 $=", ValueResolver.Resolve("$=1 + 1", v), 2d);
        AssertEq("空串", ValueResolver.Resolve("", v), string.Empty);
        AssertEq("null 输入", ValueResolver.Resolve(null, v), null);

   // 字面量里内联的 @变量 也要替换（"everything.exe" -s @text / 启动程序参数）
        var vars = Vars(("text", "季度报告"), ("name", "World"));
        AssertEq("内联 @变量（空格前）",
            ValueResolver.Resolve("\"D:\\Tools\\everything.exe\" -s @text", vars),
            "\"D:\\Tools\\everything.exe\" -s 季度报告");
        AssertEq("内联 @变量（引号内）", ValueResolver.Resolve("-s \"@text\"", vars), "-s \"季度报告\"");
        AssertEq("内联 @变量（开头）", ValueResolver.Resolve("@name!", vars), "World!");
        AssertEq("多个内联变量", ValueResolver.Resolve("@name-@text", vars), "World-季度报告");
        AssertEq("未知变量原样保留", ValueResolver.Resolve("cmd /c @echo off", vars), "cmd /c @echo off");
        AssertEq("邮箱不被误替换", ValueResolver.Resolve("mail me at a@name.com", vars), "mail me at a@name.com");
        AssertEq("URL 里的 @ 不被误替换", ValueResolver.Resolve("https://x/@name", vars), "https://x/@name");
        AssertEq("整串 @变量 仍返回原对象（不被字符串化）", ValueResolver.Resolve("@name", vars), "World");
    }

   // ---------------- 组合：赋值 + 模块输出映射 ----------------
    private static async Task TestAssignAndModuleOutput()
    {
        Console.WriteLine("Combo: Assign + 模块输出映射:");
        var reg = new ModuleRegistry();
        reg.RegisterModule(new EchoModule());
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "name"), ("value", "$$=World"))),
                Step("Echo", P(("in", "$$=Hello {name}")), O(("out", "greeting")))
            }
        };
        var vars = await Run(combo, reg);
        AssertEq("greeting 值", vars["greeting"], "Hello World");
    }

   // ---------------- 组合：If/Else ----------------
    private static async Task TestIfElse()
    {
        Console.WriteLine("Combo: If/Else:");
        var reg = new ModuleRegistry();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "x"), ("value", "$=10"))),
                Step("If", P(("condition", "x > 5")), children: new List<Step>
                {
                    Step("Assign", P(("target", "branch"), ("value", "high"))),
                    Step("Else", children: new List<Step>
                    {
                        Step("Assign", P(("target", "branch"), ("value", "low")))
                    })
                })
            }
        };
        var vars = await Run(combo, reg);
        AssertEq("高分支", vars["branch"], "high");

   // 反例：把 x 初值改成 0
        var combo2 = CloneWithX(combo, "0");
        var vars2 = await Run(combo2, reg);
        AssertEq("低分支", vars2["branch"], "low");

   // 顶层 Else（与 If 平级）也要能当否则分支跑
        var topElse = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "x"), ("value", "$=0"))),
                Step("If", P(("condition", "x > 5")), children: new List<Step>
                {
                    Step("Assign", P(("target", "branch2"), ("value", "high")))
                }),
                Step("Else", children: new List<Step>
                {
                    Step("Assign", P(("target", "branch2"), ("value", "top-low")))
                })
            }
        };
        var vars3 = await Run(topElse, reg);
        AssertEq("顶层 Else 作为否则分支", vars3["branch2"], "top-low");

   // 真分支时不能误跑顶层 Else
        var topElseTrue = CloneWithX(topElse, "10");
        var vars4 = await Run(topElseTrue, reg);
        AssertEq("真分支不跑顶层 Else", vars4["branch2"], "high");
    }

   // ---------------- 组合：Assign 按变量声明类型强转 ----------------
    private static async Task TestAssignTypedByDeclaration()
    {
        Console.WriteLine("Combo: Assign 按变量声明类型强转:");
        var reg = new ModuleRegistry();
        var combo = new ComboAction
        {
            Variables = new List<Variable>
            {
                new() { Name = "count", Type = VariableType.Number, Default = "0" },
                new() { Name = "flag", Type = VariableType.Boolean, Default = "false" },
                new() { Name = "code", Type = VariableType.Text, Default = "" }
            },
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "count"), ("value", "10"))),
                Step("Assign", P(("target", "flag"), ("value", "true"))),
                Step("Assign", P(("target", "code"), ("value", "007"))),
                Step("Assign", P(("target", "total"), ("value", "$=@count + 1"))),
                Step("Assign", P(("target", "cmp"), ("value", "$=@count > 9"))),
                Step("Assign", P(("target", "plain"), ("value", "20")))   // 未声明的变量：保持字符串字面量
            }
        };
        var vars = await Run(combo, reg);
        Assert("声明为 Number 的变量字面量赋值后是数值", vars["count"] is double d && d == 10d, vars["count"]?.ToString());
        Assert("声明为 Boolean 的变量字面量赋值后是布尔", vars["flag"] is bool b && b, vars["flag"]?.ToString());
        AssertEq("声明为 Text 的变量保留前导零", vars["code"], "007");
        AssertEq("声明为 Number 的变量参与算术", vars["total"], 11d);
        AssertEq("声明为 Number 的变量参与比较", vars["cmp"], true);
        AssertEq("未声明变量保持字符串字面量", vars["plain"], "20");
    }

   // ---------------- 组合：顶层 Else 只求值一次 / 禁用的 If 连带跳过 Else ----------------
    private static async Task TestTopLevelElseEvaluatedOnce()
    {
        Console.WriteLine("Combo: 顶层 Else 只求值一次:");
        var reg = new ModuleRegistry();

   // 真分支里改写了条件变量。旧实现会在分支跑完后重算一次条件（此时为假），把顶层 Else 也执行一遍。
        var mutate = new ComboAction
        {
            Variables = new List<Variable> { new() { Name = "x", Type = VariableType.Number, Default = "0" } },
            Steps = new List<Step>
            {
                Step("If", P(("condition", "x == 0")), children: new List<Step>
                {
                    Step("Assign", P(("target", "x"), ("value", "$=1")))
                }),
                Step("Else", children: new List<Step>
                {
                    Step("Assign", P(("target", "elseRan"), ("value", "yes")))
                })
            }
        };
        var varsM = await Run(mutate, reg);
        AssertEq("真分支改写条件变量后 x=1", varsM["x"], 1d);
        Assert("真分支执行后顶层 Else 不再执行（两个分支不会都跑）", !varsM.ContainsKey("elseRan"),
            $"elseRan={varsM.GetValueOrDefault("elseRan")}");

   // 条件为假：顶层 Else 照常执行
        var falsy = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "x"), ("value", "$=1"))),
                Step("If", P(("condition", "x == 0")), children: new List<Step>
                {
                    Step("Assign", P(("target", "thenRan"), ("value", "yes")))
                }),
                Step("Else", children: new List<Step>
                {
                    Step("Assign", P(("target", "elseRan"), ("value", "yes")))
                })
            }
        };
        var varsF = await Run(falsy, reg);
        AssertEq("条件为假时顶层 Else 执行", varsF["elseRan"], "yes");
        Assert("条件为假时真分支不执行", !varsF.ContainsKey("thenRan"));

   // 禁用的 If：其顶层 Else 一并跳过（旧实现会对禁用的 If 照样求值，条件为假时 Else 照跑）
        var disabledIf = CloneWithX(falsy, "1");
        disabledIf.Steps[1].Enabled = false;
        var varsD = await Run(disabledIf, reg);
        Assert("禁用的 If：其顶层 Else 一并跳过", !varsD.ContainsKey("elseRan"),
            $"elseRan={varsD.GetValueOrDefault("elseRan")}");

   // Else 步骤自身被禁用：不执行
        var disabledElse = CloneWithX(falsy, "1");
        disabledElse.Steps[2].Enabled = false;
        var varsE = await Run(disabledElse, reg);
        Assert("禁用的顶层 Else 不执行", !varsE.ContainsKey("elseRan"),
            $"elseRan={varsE.GetValueOrDefault("elseRan")}");

   // 禁用的 If：其子级 Else 也不执行
        var childElse = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "x"), ("value", "$=1"))),
                Step("If", P(("condition", "x == 0")), children: new List<Step>
                {
                    Step("Assign", P(("target", "thenRan"), ("value", "yes"))),
                    Step("Else", children: new List<Step>
                    {
                        Step("Assign", P(("target", "elseRan"), ("value", "yes")))
                    })
                })
            }
        };
        childElse.Steps[1].Enabled = false;
        var varsC = await Run(childElse, reg);
        Assert("禁用的 If：其子级 Else 一并跳过", !varsC.ContainsKey("elseRan"),
            $"elseRan={varsC.GetValueOrDefault("elseRan")}");

   // 有子级 Else 时，顶层 Else 仍让位给子级 Else（保持既有行为）
        var bothElse = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "x"), ("value", "$=1"))),
                Step("If", P(("condition", "x == 0")), children: new List<Step>
                {
                    Step("Else", children: new List<Step>
                    {
                        Step("Assign", P(("target", "childRan"), ("value", "yes")))
                    })
                }),
                Step("Else", children: new List<Step>
                {
                    Step("Assign", P(("target", "topRan"), ("value", "yes")))
                })
            }
        };
        var varsB = await Run(bothElse, reg);
        AssertEq("子级 Else 优先执行", varsB["childRan"], "yes");
        Assert("有子级 Else 时顶层 Else 不执行", !varsB.ContainsKey("topRan"));
    }

   // ---------------- 组合：循环中途取消 ----------------
    private static async Task TestCancellationStopsLoop()
    {
        Console.WriteLine("Combo: 循环中途取消:");
        var reg = new ModuleRegistry();
        var spy = new SpyModule();
        reg.RegisterModule(spy);
        using var cts = new CancellationTokenSource();
        reg.RegisterModule(new CancelAtModule(cts, 120));

        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Repeat", P(("count", "100000")), children: new List<Step>
                {
                    Step("CancelAt"),
                    Step("Spy", P(("v", "x")))
                })
            }
        };
        var ctx = new StepContext { Variables = new Dictionary<string, object?>(), Cancellation = cts.Token };
        await new ComboEngine(reg).ExecuteAsync(combo, ctx, cts.Token);
        Assert("取消后循环在下一轮立即停止（不会跑满 10 万次）", spy.Seen.Count <= 121, $"Spy 跑了 {spy.Seen.Count} 次");
    }

   // ---------------- 组合：Each ----------------
    private static async Task TestEach()
    {
        Console.WriteLine("Combo: Each 遍历:");
        var spy = new SpyModule();
        var reg = new ModuleRegistry();
        reg.RegisterModule(spy);
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Each", P(("list", "@src"), ("itemVar", "it"), ("indexVar", "i")),
                    children: new List<Step> { Step("Spy", P(("v", "@it"))) })
            }
        };
        var baseVars = Vars(("src", new List<object?> { "a", "b", "c" }));
        var ctx = new StepContext { Variables = baseVars, Cancellation = CancellationToken.None };
        await new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None);
        Assert("遍历顺序 a,b,c",
            spy.Seen.Count == 3 && spy.Seen[0] == "a" && spy.Seen[1] == "b" && spy.Seen[2] == "c",
            string.Join(",", spy.Seen));
    }

   // ---------------- 组合：Repeat(count) + Break ----------------
    private static async Task TestRepeatCountWithBreak()
    {
        Console.WriteLine("Combo: Repeat(count) + Break:");
        var reg = new ModuleRegistry();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "c"), ("value", "$=0"))),
                Step("Repeat", P(("count", "10")), children: new List<Step>
                {
                    Step("Assign", P(("target", "c"), ("value", "$=@c + 1"))),
                    Step("If", P(("condition", "c >= 3")), children: new List<Step> { Step("Break") })
                })
            }
        };
        var vars = await Run(combo, reg);
        AssertEq("break 后 c==3", vars["c"], 3d);
    }

   // ---------------- 组合：Repeat(while) + Continue ----------------
    private static async Task TestRepeatWhileWithContinue()
    {
        Console.WriteLine("Combo: Repeat(while) + Continue:");
        var spy = new SpyModule();
        var reg = new ModuleRegistry();
        reg.RegisterModule(spy);
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "n"), ("value", "$=4"))),
                Step("Repeat", P(("while", "n > 0")), children: new List<Step>
                {
                    Step("Assign", P(("target", "n"), ("value", "$=@n - 1"))),
                    Step("If", P(("condition", "n % 2 == 0")), children: new List<Step> { Step("Continue") }),
                    Step("Spy", P(("v", "@n")))
                })
            }
        };
        var ctx = new StepContext { Variables = new Dictionary<string, object?>(), Cancellation = CancellationToken.None };
        await new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None);
   // n: 4→3(记)→2(偶跳过)→1(记)→0(偶跳过)
        Assert("仅记录奇数剩余 [3,1]",
            spy.Seen.Count == 2 && spy.Seen[0] == "3" && spy.Seen[1] == "1",
            string.Join(",", spy.Seen));
    }

   // ---------------- 组合：Delay ----------------
    private static async Task TestDelay()
    {
        Console.WriteLine("Combo: Delay:");
        var reg = new ModuleRegistry();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("Delay", P(("milliseconds", "30"))) }
        };
        await Run(combo, reg);
        sw.Stop();
        Assert("延迟约 30ms", sw.ElapsedMilliseconds >= 25, $"{sw.ElapsedMilliseconds}ms");
    }

   // ---------------- 组合：Stop ----------------
    private static async Task TestStop()
    {
        Console.WriteLine("Combo: Stop:");
        var reg = new ModuleRegistry();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "a"), ("value", "1"))),
                Step("Stop"),
                Step("Assign", P(("target", "b"), ("value", "2")))
            }
        };
        var vars = await Run(combo, reg);
        Assert("Stop 后 a 已赋值", vars.ContainsKey("a"));
        Assert("Stop 后 b 未赋值", !vars.ContainsKey("b"));
    }

   // ---------------- 组合：Group 嵌套 ----------------
    private static async Task TestGroupNesting()
    {
        Console.WriteLine("Combo: Group 嵌套:");
        var reg = new ModuleRegistry();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Group", children: new List<Step>
                {
                    Step("Assign", P(("target", "g"), ("value", "$$=ok"))),
                    Step("Group", children: new List<Step> { Step("Assign", P(("target", "g2"), ("value", "$=1 + 1"))) })
                })
            }
        };
        var vars = await Run(combo, reg);
        AssertEq("外层组", vars["g"], "ok");
        AssertEq("内层组", vars["g2"], 2d);
    }

   // ---------------- 运行辅助 ----------------
    private static async Task<Dictionary<string, object?>> Run(ComboAction combo, IModuleRegistry reg)
    {
        var ctx = new StepContext { Variables = new Dictionary<string, object?>(), Cancellation = CancellationToken.None };
        await new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None);
        return ctx.Variables;
    }

   // ---------------- StepContext.Log 路由到模块（编辑器试运行接运行日志面板） ----------------
    private static async Task TestStepContextLogRouting()
    {
        Console.WriteLine("StepContext.Log 路由:");
   // 复刻 RunCSharp 模块的 Log 路由逻辑：ctx.Log 存在则调用它（编辑器会接到运行日志面板）。
        var reg = new ModuleRegistry();
        reg.RegisterModule(new LogSpyModule());
        var panel = new List<string>();
        var combo = new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("LogSpy", P(("msg", "hello-from-log"))) }
        };

   // 1) ctx.Log 已设置（编辑器试运行场景）：模块应能调用到它
        var ctxWithLog = new StepContext { Log = m => panel.Add(m), Cancellation = CancellationToken.None };
        await new ComboEngine(reg).ExecuteAsync(combo, ctxWithLog, CancellationToken.None);
        AssertEq("ctx.Log 被模块调用（条数）", panel.Count, 1);
        AssertEq("ctx.Log 被模块调用（内容）", panel[0], "hello-from-log");

   // 2) ctx.Log 为 null（真实运行场景）：模块应安全降级，不抛 NRE
        var ctxNoLog = new StepContext { Cancellation = CancellationToken.None };
        bool threw = false;
        try
        {
            await new ComboEngine(reg).ExecuteAsync(combo, ctxNoLog, CancellationToken.None);
        }
        catch (Exception)
        {
            threw = true;
        }
        Assert("ctx.Log 为 null 时安全降级", !threw);
    }

   // ---------------- C# 代码参数不经 ValueResolver 预处理 ----------------
    private static async Task TestCSharpRawParam()
    {
        Console.WriteLine("C# 代码参数（Language=csharp）原样传递:");
        var reg = new ModuleRegistry();
        reg.Register(new ModuleMeta
        {
            Type = "CodeSpy",
            DisplayName = "代码探针",
            Params = new List<ParamSpec>
            {
                new() { Key = "expr", Language = "csharp" },
                new() { Key = "plain" }
            }
        });
        var spy = new CodeSpyModule();
        reg.RegisterModule(spy);

        const string rawCode = "+=" + "$=\"@name\" + \"@name\"";
        var combo = new ComboAction
        {
            Variables = new List<Variable> { new() { Name = "name", Default = "World" } },
            Steps = new List<Step> { Step("CodeSpy", P(("expr", rawCode), ("plain", "@name"))) }
        };
        var ctx = new StepContext { Variables = new Dictionary<string, object?> { ["name"] = "World" }, Cancellation = CancellationToken.None };
        await new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None);

        AssertEq("csharp 参数原样传递（不解析 $= / 内联 @ 变量）", spy.SeenExpr, rawCode);
        AssertEq("普通文本参数仍正常解析 @变量", spy.SeenPlain, "World");
    }

    private static ComboAction CloneWithX(ComboAction src, string xValue)
    {
        var clone = new ComboAction { Variables = new List<Variable>() };
        foreach (var s in src.Steps)
        {
            clone.Steps.Add(Step(s.Module, new Dictionary<string, string>(s.Params),
                outputs: new Dictionary<string, string>(s.Outputs), children: new List<Step>(s.Children)));
        }

        foreach (var s in clone.Steps)
        {
            if (s.Module == "Assign" && s.Params.TryGetValue("target", out var t) && t == "x")
            {
                s.Params["value"] = "$= " + xValue;
            }
        }

        return clone;
    }

    private static Dictionary<string, object?> Vars(params (string, object?)[] kv)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Dictionary<string, string> P(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Dictionary<string, string> O(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Step Step(string module, Dictionary<string, string>? @params = null,
        Dictionary<string, string>? outputs = null, List<Step>? children = null)
    {
        return new Step
        {
            Module = module,
            Params = @params ?? new Dictionary<string, string>(),
            Outputs = outputs ?? new Dictionary<string, string>(),
            Children = children ?? new List<Step>()
        };
    }
}

// ---------------- 假模块 ----------------
internal sealed class EchoModule : IActionModule
{
    public string Type => "Echo";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        r.Outputs["out"] = ctx.GetParam("in");
        return Task.FromResult(r);
    }
}

/// <summary>第 N 次执行时取消外部令牌的测试模块（验证循环对取消的响应）。</summary>
internal sealed class CancelAtModule : IActionModule
{
    private readonly CancellationTokenSource _cts;
    private readonly int _cancelAt;
    private int _calls;

    public CancelAtModule(CancellationTokenSource cts, int cancelAt)
    {
        _cts = cts;
        _cancelAt = cancelAt;
    }

    public string Type => "CancelAt";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        if (++_calls >= _cancelAt)
        {
            _cts.Cancel();
        }

        return Task.FromResult(new ModuleResult());
    }
}

internal sealed class SpyModule : IActionModule
{
    public string Type => "Spy";

    public List<string> Seen { get; } = new();

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        Seen.Add(ctx.GetParam("v"));
        return Task.FromResult(new ModuleResult());
    }
}

internal sealed class CodeSpyModule : IActionModule
{
    public string Type => "CodeSpy";

    public string SeenExpr { get; private set; } = string.Empty;

    public string SeenPlain { get; private set; } = string.Empty;

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        SeenExpr = ctx.GetParam("expr");
        SeenPlain = ctx.GetParam("plain");
        return Task.FromResult(new ModuleResult());
    }
}

internal sealed class LogSpyModule : IActionModule
{
    public string Type => "LogSpy";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var msg = ctx.GetParam("msg");
   // 复刻 RunCSharp 模块的 Log 路由逻辑：ctx.Log 存在则调用，否则安全降级（无操作）。
        var log = ctx.Log is not null
            ? (Action<string>)(m => ctx.Log(m))
            : (Action<string>)(_ => { });
        log(msg);
        return Task.FromResult(new ModuleResult());
    }
}
