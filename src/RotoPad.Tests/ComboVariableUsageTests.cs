using System.Collections.Generic;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>组合动作变量可视化分析器离线测试。</summary>
public static class ComboVariableUsageTests
{
    public static void Run()
    {
        var defined = new HashSet<string>(new[] { "name", "myvar", "x", "count" }, StringComparer.Ordinal);

   // 1) 插值 $$={name}
        var r1 = VariableUsageAnalyzer.ExtractReferences("$$=hello {name}", defined);
        EngineSmokeTests.Assert("变量-插值提取",
            r1.Count == 1 && r1[0].Name == "name" && r1[0].Kind == ReferenceKind.Interpolate,
            string.Join(",", r1));

   // 2) 直接 @myvar
        var r2 = VariableUsageAnalyzer.ExtractReferences("@myvar", defined);
        EngineSmokeTests.Assert("变量-直接引用提取",
            r2.Count == 1 && r2[0].Name == "myvar" && r2[0].Kind == ReferenceKind.Direct,
            string.Join(",", r2));

   // 3) 表达式 Vars["x"]
        var r3 = VariableUsageAnalyzer.ExtractReferences("$=Vars[\"x\"] + 1", defined);
        EngineSmokeTests.Assert("变量-表达式Vars[]提取",
            r3.Count == 1 && r3[0].Name == "x",
            string.Join(",", r3));

   // 4) 表达式裸标识符（已定义变量）
        var r4 = VariableUsageAnalyzer.ExtractReferences("$=count + 1", defined);
        EngineSmokeTests.Assert("变量-表达式裸标识符(已定义)",
            r4.Count == 1 && r4[0].Name == "count",
            string.Join(",", r4));

   // 5) 表达式函数名不应被误判为变量
        var r5 = VariableUsageAnalyzer.ExtractReferences("$=Len(s) + Trim(t)", defined);
        EngineSmokeTests.Assert("变量-函数名不误报",
            r5.Count == 0,
            string.Join(",", r5));

   // 6) 字面量无引用
        var r6 = VariableUsageAnalyzer.ExtractReferences("普通文本 无引用", defined);
        EngineSmokeTests.Assert("变量-字面量无引用",
            r6.Count == 0,
            string.Join(",", r6));

   // 7) Build：未使用 / 悬空 / 嵌套 / 计数
        var combo = new ComboAction
        {
            Variables = new List<Variable>
            {
                new() { Name = "used" },
                new() { Name = "unused" }
            },
            Steps = new List<Step>
            {
                new() { Module = "A", Params = new() { { "p1", "$$=hi {used}" } } },
                new()
                {
                    Module = "B",
                    Children = new List<Step>
                    {
                        new() { Module = "C", Params = new() { { "p2", "@used" } } }
                    }
                },
                new() { Module = "D", Params = new() { { "p3", "$$=value {ghost}" } } }
            }
        };

        var report = VariableUsageAnalyzer.Build(combo);
        EngineSmokeTests.Assert("变量-Build未使用检测",
            report.Unused.Count == 1 && report.Unused.Contains("unused"),
            string.Join(",", report.Unused));
        EngineSmokeTests.Assert("变量-Build悬空检测",
            report.Dangling.Count == 1 && report.Dangling[0].VariableName == "ghost",
            report.Dangling.Count.ToString());
        EngineSmokeTests.Assert("变量-Build嵌套计数",
            report.DefinedRefs.TryGetValue("used", out var refs) && refs.Count == 2,
            refs?.Count.ToString() ?? "null");
        EngineSmokeTests.Assert("变量-Build悬空位置正确",
            report.Dangling[0].ModuleType == "D" && report.Dangling[0].ParamKey == "p3",
            report.Dangling[0].ModuleType + "/" + report.Dangling[0].ParamKey);

   // 8) 空组合不抛异常
        var empty = VariableUsageAnalyzer.Build(new ComboAction());
        EngineSmokeTests.Assert("变量-空组合安全",
            empty.DefinedRefs.Count == 0 && empty.Dangling.Count == 0 && empty.Unused.Count == 0,
            "ok");

   // 9) 用户场景：已定义变量 a/b 在 $$={a} {b} 中必须为已定义引用（非悬空）
        var userCombo = new ComboAction
        {
            Variables = new List<Variable>
            {
                new() { Name = "a", Type = VariableType.Text },
                new() { Name = "b", Type = VariableType.Text }
            },
            Steps = new List<Step>
            {
                new() { Module = "设置变量", Params = new() { { "vars", "a,b" } } },
                new() { Module = "赋值", Params = new() { { "var", "a" }, { "val", "aaaa" } } },
                new() { Module = "复制", Params = new() { { "src", "b" }, { "dst", "bbbb" } } },
                new() { Module = "托盘提示", Params = new() { { "message", "$$={a} {b}" } } }
            }
        };

        var userReport = VariableUsageAnalyzer.Build(userCombo);
        EngineSmokeTests.Assert("变量-用户场景a非悬空",
            userReport.Dangling.Count == 0,
            $"Dangling={string.Join(",", userReport.Dangling.Select(d => d.VariableName))}");
        EngineSmokeTests.Assert("变量-用户场景a已定义",
            userReport.DefinedRefs.TryGetValue("a", out var aRefs) && aRefs.Count == 1
            && aRefs[0].ParamKey == "message",
            $"a refs={aRefs?.Count ?? 0}");
        EngineSmokeTests.Assert("变量-用户场景b已定义",
            userReport.DefinedRefs.TryGetValue("b", out var bRefs) && bRefs.Count == 1
            && bRefs[0].ParamKey == "message",
            $"b refs={bRefs?.Count ?? 0}");

   // 10) 上游步骤的默认输出（GetActiveProcessInfo.path）不应被判悬空
        var outputCombo = new ComboAction
        {
            Steps = new List<Step>
            {
                new() { Module = "GetActiveProcessInfo" },
                new() { Module = "RunScript", Params = new() { { "script", "$$=explorer /select, {path}" } } },
                new() { Module = "RunScript", Params = new() { { "script", "$$=不存在 {notDefined}" } } }
            }
        };

        var outputReport = VariableUsageAnalyzer.Build(outputCombo);
        EngineSmokeTests.Assert("变量-步骤默认输出 path 已定义",
            outputReport.DefinedRefs.TryGetValue("path", out var pathRefs) && pathRefs.Count == 1
            && pathRefs[0].ParamKey == "script",
            $"path refs={pathRefs?.Count ?? 0}");
        EngineSmokeTests.Assert("变量-步骤默认输出不误报，未知变量仍悬空",
            outputReport.Dangling.Count == 1 && outputReport.Dangling[0].VariableName == "notDefined",
            string.Join(",", outputReport.Dangling.Select(d => d.VariableName)));

   // 11) 显式输出映射：path -> targetPath，原键与映射值只认映射值
        var mappedCombo = new ComboAction
        {
            Steps = new List<Step>
            {
                new()
                {
                    Module = "GetActiveProcessInfo",
                    Outputs = new() { { "path", "targetPath" } }
                },
                new() { Module = "RunScript", Params = new() { { "script", "$$={targetPath}" } } }
            }
        };

        var mappedReport = VariableUsageAnalyzer.Build(mappedCombo);
        EngineSmokeTests.Assert("变量-显式输出映射值已定义",
            mappedReport.DefinedRefs.ContainsKey("targetPath") && mappedReport.Dangling.Count == 0,
            $"targetPath refs={mappedReport.DefinedRefs.GetValueOrDefault("targetPath")?.Count ?? 0}, dangling={mappedReport.Dangling.Count}");
        EngineSmokeTests.Assert("变量-显式映射后原键不再视为已定义",
            !VariableUsageAnalyzer.CollectAvailableNames(mappedCombo).Contains("path"),
            string.Join(",", VariableUsageAnalyzer.CollectAvailableNames(mappedCombo)));
    }
}
