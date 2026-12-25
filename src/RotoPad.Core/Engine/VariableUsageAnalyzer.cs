using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RotoPad.Core.Models;

namespace RotoPad.Core.Engine;

/// <summary>参数值中引用变量的方式。</summary>
public enum ReferenceKind
{
   /// <summary>文本插值 <c>$$={变量名}</c>。</summary>
    Interpolate,

   /// <summary>直接引用 <c>@变量名</c>。</summary>
    Direct,

   /// <summary>表达式 <c>$=</c> 中引用的变量（含 <c>Vars["x"]</c> 与已定义的裸标识符）。</summary>
    Expression
}

/// <summary>单个变量引用点（原始数据；UI 层再包装为可读展示）。</summary>
public sealed class RawVariableRef
{
    public RawVariableRef(Step step, string moduleType, string paramKey, string variableName, ReferenceKind kind)
    {
        Step = step;
        ModuleType = moduleType;
        ParamKey = paramKey;
        VariableName = variableName;
        Kind = kind;
    }

   /// <summary>被引用变量所在步骤（用于编辑器跳转）。</summary>
    public Step Step { get; }

    public string ModuleType { get; }

    public string ParamKey { get; }

    public string VariableName { get; }

    public ReferenceKind Kind { get; }
}

/// <summary>变量使用情况报告。</summary>
public sealed class VariableUsageReport
{
   /// <summary>已定义变量的引用点集合（键=变量名）。</summary>
    public Dictionary<string, List<RawVariableRef>> DefinedRefs { get; } = new();

   /// <summary>引用了但变量表中不存在的引用（悬空引用）。</summary>
    public List<RawVariableRef> Dangling { get; } = new();

   /// <summary>定义了但未被任何步骤引用的变量名。</summary>
    public List<string> Unused { get; } = new();
}

/// <summary>
/// 组合动作变量使用分析（纯逻辑可单测）。
/// 扫描所有步骤（含嵌套容器）的参数值，识别变量引用、悬空引用与未使用变量。
/// 引用语法见 <see cref="ValueResolver"/>：
///   <c>$$=模板</c> 内 <c>{变量名}</c> / <c>@变量名</c> / <c>$=表达式</c>（<c>Vars["x"]</c> 与已定义裸标识符）。
/// </summary>
public static class VariableUsageAnalyzer
{
    private static readonly Regex Placeholder =
        new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    private static readonly Regex VarsAccess =
        new(@"Vars\s*\[\s*[""']([^""']+)[""']\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Identifier =
        new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

   /// <summary>表达式/插值里需排除的保留字（常量与内建函数名），避免被误判为变量。区分大小写（与引擎一致）。</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "true", "false", "null",
        "Len", "Count", "Upper", "Lower", "Trim", "Abs", "Int", "Num", "Str", "Now",
        "Replace", "Contains", "StartsWith", "EndsWith", "IndexOf", "IsEmpty", "Substring",
        "Split", "Join", "Keys", "Values", "Type", "And", "Or", "Not", "If"
    };

   /// <summary>
   /// 从一个参数原始值提取引用到的变量（已去重，附带引用方式）。
   /// <paramref name="definedNames"/> 用于判断表达式中裸标识符是否确实引用了已定义变量
   /// （未定义的裸标识符可能是函数名/常量，不当作引用，避免悬空误报）。
   /// </summary>
    public static List<(string Name, ReferenceKind Kind)> ExtractReferences(string? raw, ISet<string> definedNames)
    {
        var result = new List<(string, ReferenceKind)>();
        if (string.IsNullOrEmpty(raw)) return result;
        string s = raw!.Trim();

        if (s.StartsWith("$$="))
        {
            foreach (Match m in Placeholder.Matches(s.Substring(3)))
            {
                result.Add((m.Groups[1].Value, ReferenceKind.Interpolate));
            }

            return result;
        }

        if (s.StartsWith("@"))
        {
            string name = s.Substring(1).Trim();
            if (name.Length > 0)
            {
                result.Add((name, ReferenceKind.Direct));
            }

            return result;
        }

        if (s.StartsWith("$="))
        {
            string expr = s.Substring(2);

   // 1) Vars["x"] / Vars['x'] 形式
            var varsMatches = VarsAccess.Matches(expr).Cast<Match>().ToList();
            foreach (var m in varsMatches)
            {
                result.Add((m.Groups[1].Value, ReferenceKind.Expression));
            }

   // 2) 屏蔽所有 Vars[...] 片段（等长空格），避免引号内的标识符被下方裸标识符扫描重复提取
            var masked = expr;
            for (int i = varsMatches.Count - 1; i >= 0; i--)
            {
                var m = varsMatches[i];
                masked = masked.Remove(m.Index, m.Length).Insert(m.Index, new string(' ', m.Length));
            }

   // 3) 裸标识符：排除保留字，且必须是已定义变量（未定义的裸标识符多为函数名/常量）
            foreach (Match m in Identifier.Matches(masked))
            {
                string id = m.Value;
                if (Reserved.Contains(id)) continue;
                if (id.Length > 0 && definedNames.Contains(id))
                {
                    result.Add((id, ReferenceKind.Expression));
                }
            }

            return result;
        }

        return result;
    }

   /// <summary>
   /// 收集组合动作中可用的变量名：用户声明的变量 + 各步骤的默认输出/显式输出映射。
   /// 上游步骤输出（如 GetActiveProcessInfo 的 path）也是合法引用目标，
   /// 变量地图不能再把它判成悬空；顺序/作用域暂不建模（与原实现一致，只做全量集合判断）。
   /// </summary>
    public static HashSet<string> CollectAvailableNames(ComboAction combo)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in combo.Variables)
        {
            if (!string.IsNullOrWhiteSpace(v.Name))
            {
                names.Add(v.Name);
            }
        }

        void Visit(Step step)
        {
   // 显式映射：值才是写回变量表的名称；值为空时引擎回退用模块输出键。
            foreach (var kv in step.Outputs)
            {
                if (string.IsNullOrWhiteSpace(kv.Value))
                {
                    names.Add(kv.Key);
                }
                else
                {
                    names.Add(kv.Value);
                }
            }

   // 未显式映射的默认输出键也会被引擎原样写入变量表。
            foreach (var key in ModuleOutputCatalog.GetOutputs(step.Module))
            {
                if (step.Outputs.TryGetValue(key, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
                {
                    continue;   // 已改名为 mapped，原键不会再写入
                }

                names.Add(key);
            }

            foreach (var child in step.Children)
            {
                Visit(child);
            }
        }

        foreach (var step in combo.Steps)
        {
            Visit(step);
        }

        return names;
    }

   /// <summary>构建整个组合动作的变量使用报告。</summary>
    public static VariableUsageReport Build(ComboAction combo)
    {
        var definedNames = CollectAvailableNames(combo);
        var report = new VariableUsageReport();

        void Visit(Step step)
        {
            foreach (var kv in step.Params)
            {
                var refs = ExtractReferences(kv.Value, definedNames);
                foreach (var (name, kind) in refs)
                {
                    var raw = new RawVariableRef(step, step.Module, kv.Key, name, kind);
                    if (definedNames.Contains(name))
                    {
                        if (!report.DefinedRefs.TryGetValue(name, out var list))
                        {
                            list = new List<RawVariableRef>();
                            report.DefinedRefs[name] = list;
                        }

                        list.Add(raw);
                    }
                    else
                    {
                        report.Dangling.Add(raw);
                    }
                }
            }

            foreach (var c in step.Children) Visit(c);
        }

        foreach (var st in combo.Steps) Visit(st);

   // 安全网：交叉校验——防止因定义集构造时序或大小写差异导致已定义变量被误判为悬空。
   // 直接从 combo.Variables（事实来源）重建判定集，将误判的悬空引用纠正回 DefinedRefs。
        if (report.Dangling.Count > 0)
        {
   // 用独立于上面逻辑的方式重新收集（含步骤输出），防止构造时序/大小写差异造成误判
            var factNames = CollectAvailableNames(combo);

            var trulyDangling = new List<RawVariableRef>();
            foreach (var d in report.Dangling)
            {
                if (factNames.Contains(d.VariableName))
                {
                    if (!report.DefinedRefs.TryGetValue(d.VariableName, out var list))
                    {
                        list = new List<RawVariableRef>();
                        report.DefinedRefs[d.VariableName] = list;
                    }

                    list.Add(d);
                }
                else
                {
                    trulyDangling.Add(d);
                }
            }

            report.Dangling.Clear();
            foreach (var d in trulyDangling)
                report.Dangling.Add(d);
        }

        foreach (var v in combo.Variables)
        {
            if (!report.DefinedRefs.ContainsKey(v.Name))
            {
                report.Unused.Add(v.Name);
            }
        }

        return report;
    }
}
