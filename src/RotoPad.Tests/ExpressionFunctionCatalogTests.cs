using System;
using System.Collections.Generic;
using RotoPad.Core.Engine;

namespace RotoPad.Tests;

/// <summary>
/// 表达式函数目录（编辑器函数列表数据源）与引擎实际内置函数一致性校验。
/// </summary>
internal static class ExpressionFunctionCatalogTests
{
    public static void Run()
    {
        Console.WriteLine("表达式函数目录:");

        var fns = ExpressionFunctionCatalog.Functions;
        EngineSmokeTests.Assert("函数目录非空", fns.Count >= 12, fns.Count.ToString());

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fns)
        {
            EngineSmokeTests.Assert($"函数名唯一：{f.Name}", names.Add(f.Name), f.Name);
            EngineSmokeTests.Assert($"复制文本非空：{f.Name}", !string.IsNullOrWhiteSpace(f.CopyText), f.CopyText);
            EngineSmokeTests.Assert($"示例非空：{f.Name}", !string.IsNullOrWhiteSpace(f.Example), f.Example);

   // 每个目录条目的 Sample 必须能被表达式引擎真实求值（目录与引擎不同步时立即暴露）
            bool ok;
            string err = string.Empty;
            try
            {
                var v = ExpressionEngine.Eval(f.Sample, new Dictionary<string, object?>());
                ok = "Now" == f.Name || v is not null;
            }
            catch (Exception ex)
            {
                ok = false;
                err = ex.Message;
            }

            EngineSmokeTests.Assert($"Sample 可求值：{f.Sample}", ok, err);

   // 复制骨架（如 Len()）应能从引擎拿到同名函数结果或抛参数类异常之外的“未知函数”
            if (!f.Name.Equals("Now", StringComparison.OrdinalIgnoreCase))
            {
                bool unknown = false;
                try
                {
                    ExpressionEngine.Eval(f.CopyText, new Dictionary<string, object?>());
                }
                catch (Exception ex)
                {
                    unknown = ex.Message.Contains("未知函数", StringComparison.Ordinal);
                }

                EngineSmokeTests.Assert($"引擎认识函数：{f.Name}", !unknown, f.Name);
            }
        }

        EngineSmokeTests.AssertEq("写法速查条数", ExpressionFunctionCatalog.SyntaxHints.Count, 3);
    }
}
