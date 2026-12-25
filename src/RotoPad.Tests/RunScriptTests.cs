using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using RotoPad.Core.Engine;
using RotoPad.Tests;

namespace RotoPad.Tests;

/// <summary>
/// 供 Roslyn 脚本使用的全局对象（顶层 public 类，等价于生产代码的 ScriptGlobals）。
/// 脚本中可直接使用其成员名：Vars / N / Result。
/// </summary>
public sealed class RoslynTestGlobals
{
    public Dictionary<string, object?> Vars { get; set; } = new();
    public Action<string>? N { get; set; }
    public object? Result { get; set; }
}

/// <summary>
/// RunCSharp 模块依赖 Roslyn 动态编译，这里离线验证其使用的脚本 API 机制：
/// 1) globals 类型的成员可在脚本中按名直接访问（Vars / N）；
/// 2) AddReferences / AddImports 生效（可引用外部程序集与 using）；
/// 3) 返回值与显式 Result 均可捕获；
/// 4) 编译错误抛出 CompilationErrorException 且可读取诊断。
/// 注：真正的模块在 App 工程中，这里只验证其所依赖的 Roslyn 行为。
/// </summary>
internal static class RunScriptTests
{
    public static async Task Run()
    {
   // 1) 变量表读写 + 直接成员名访问 + 返回值
        var g1 = new RoslynTestGlobals { Vars = new Dictionary<string, object?> { ["a"] = 2, ["b"] = 3 }, N = _ => { } };
        var state1 = await CSharpScript.RunAsync(
            "Vars[\"sum\"] = (int)Vars[\"a\"] + (int)Vars[\"b\"]; N(\"done\"); return Vars[\"sum\"];",
            ScriptOptions.Default
                .AddImports("System.Collections.Generic")
                .AddReferences(typeof(Dictionary<,>).Assembly),
            g1,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("C# 脚本返回值", state1.ReturnValue, 5);
        EngineSmokeTests.AssertEq("C# 脚本写入变量表", g1.Vars["sum"], 5);

   // 2) 显式 Result 也可捕获
        var g2 = new RoslynTestGlobals();
        await CSharpScript.RunAsync(
            "Result = 42;",
            ScriptOptions.Default,
            g2,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("C# 脚本显式 Result", g2.Result, 42);

   // 3) Linq 可用（验证 AddImports 生效）
        var g3 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "Vars[\"c\"] = new[] { 1, 2, 3, 4 }.Where(x => x > 2).Sum();",
            ScriptOptions.Default
                .AddImports("System.Linq")
                .AddReferences(typeof(Enumerable).Assembly),
            g3,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("C# 脚本 Linq 求和", g3.Vars["c"], 7);

   // 4) 编译错误应抛出 CompilationErrorException
        bool threw = false;
        try
        {
            await CSharpScript.RunAsync("int x = ;", ScriptOptions.Default, new RoslynTestGlobals(), typeof(RoslynTestGlobals));
        }
        catch (CompilationErrorException)
        {
            threw = true;
        }

        EngineSmokeTests.Assert("编译错误应抛 CompilationErrorException", threw);

   // 5) AddReferences(MetadataReference.CreateFromFile) 可按 DLL 文件路径加载外部程序集
   //    （验证 RunCSharp 模块 references 参数的底层机制：用真实 DLL 路径 + using 命名空间）
        string coreDll = typeof(StepContext).Assembly.Location;
        var g5 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "using RotoPad.Core.Engine; var c = new StepContext(); c.Variables[\"x\"] = 1; Vars[\"count\"] = c.Variables.Count;",
            ScriptOptions.Default
                .AddImports("RotoPad.Core.Engine")
                .AddReferences(MetadataReference.CreateFromFile(coreDll)),
            g5,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("外部 DLL 路径引用(StepContext)", g5.Vars["count"], 1);

   // 6) 顶层 await 支持（验证模块示例中的 await 写法可编译运行）
        var g6 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "var s = await System.Threading.Tasks.Task.FromResult(\"hello\"); Vars[\"len\"] = s.Length; Vars[\"done\"] = true;",
            ScriptOptions.Default,
            g6,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("顶层 await 返回值", g6.Vars["len"], 5);
        EngineSmokeTests.AssertEq("顶层 await 执行", g6.Vars["done"], true);

   // 6b) 复现用户报错场景：把 int(text.Length) 传给需要 string 的参数（Notify/Log 等）
   //     应得到 CS1503，证明错误来自“参数类型不匹配”而非 await 本身。
        bool cs1503 = false;
        try
        {
            await CSharpScript.RunAsync(
                "using System; var n = 5; Action<string> f = _ => { }; f(n);",
                ScriptOptions.Default,
                new RoslynTestGlobals(),
                typeof(RoslynTestGlobals));
        }
        catch (CompilationErrorException cex)
        {
            cs1503 = cex.Diagnostics.Any(d => d.Id == "CS1503");
        }
        EngineSmokeTests.Assert("int 传给 string 参数触发 CS1503", cs1503);

   // 7) 默认引用生效：等价于生产 RunCSharp 的默认 ScriptOptions（System.Text.Json /
   //    System.Net.Http / System.Xml.Linq 已 AddReferences + AddImports），
   //    脚本无需 #r / using 即可使用这些类型（直接靠 AddImports 导入）。
        var g7 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "Vars[\"json\"] = JsonSerializer.Serialize(new[] { 1, 2, 3 });" +
            "Vars[\"hasClient\"] = typeof(HttpClient) != null;" +
            "var x = XDocument.Parse(\"<r>ok</r>\"); Vars[\"xml\"] = x.Root!.Value;",
            ScriptOptions.Default
                .AddImports("System", "System.Collections.Generic", "System.Linq", "System.Text",
                    "System.IO", "System.Text.RegularExpressions", "System.Threading.Tasks",
                    "System.Text.Json", "System.Net.Http", "System.Xml.Linq")
                .AddReferences(
                    typeof(Dictionary<,>).Assembly,
                    typeof(Enumerable).Assembly,
                    typeof(System.Text.Json.JsonSerializer).Assembly,
                    typeof(System.Net.Http.HttpClient).Assembly,
                    typeof(System.Xml.Linq.XDocument).Assembly),
            g7,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("默认引用：JsonSerializer 可用", g7.Vars["json"], "[1,2,3]");
        EngineSmokeTests.AssertEq("默认引用：XDocument 解析", g7.Vars["xml"], "ok");
        EngineSmokeTests.Assert("默认引用：HttpClient 类型可见", (bool)g7.Vars["hasClient"]!);

   // 8) 复杂对象返回：List/Dictionary 等非标量应序列化为 JSON 字符串（便于下游消费）。
   //    模拟生产 NormalizeResult 行为：标量原样、其余 JsonSerializer.Serialize。
        static object? Normalize(object? v)
        {
            if (v is null || v is string) return v;
            var t = v.GetType();
            if (t.IsPrimitive || t.IsEnum || v is decimal || v is DateTime ||
                v is DateTimeOffset || v is TimeSpan || v is Guid || v is IntPtr) return v;
            return System.Text.Json.JsonSerializer.Serialize(v);
        }

        var list = new List<int> { 1, 2, 3 };
        EngineSmokeTests.AssertEq("复杂对象序列化(List)", Normalize(list), "[1,2,3]");

        var dict = new Dictionary<string, object?> { ["name"] = "Mini", ["v"] = 2 };
        EngineSmokeTests.AssertEq("复杂对象序列化(Dictionary)", Normalize(dict), "{\"name\":\"Mini\",\"v\":2}");

   // 标量原样保留（不被序列化），便于后续算术/插值
        EngineSmokeTests.AssertEq("标量原样(int)", Normalize(42), 42);
        EngineSmokeTests.AssertEq("标量原样(string)", Normalize("hi"), "hi");
        EngineSmokeTests.Assert("标量原样(null)", Normalize(null) is null);

   // 9) 单步表达式求值（验证 RunCSharpExpr 的底层机制）：单表达式的返回值即结果。
        var g9 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        var st9 = await CSharpScript.RunAsync(
            "1 + 2 * 3",
            ScriptOptions.Default
                .AddImports("System", "System.Collections.Generic", "System.Linq", "System.Text",
                    "System.IO", "System.Text.RegularExpressions", "System.Threading.Tasks",
                    "System.Text.Json", "System.Net.Http", "System.Xml.Linq")
                .AddReferences(
                    typeof(Dictionary<,>).Assembly,
                    typeof(Enumerable).Assembly,
                    typeof(System.Text.Json.JsonSerializer).Assembly,
                    typeof(System.Net.Http.HttpClient).Assembly,
                    typeof(System.Xml.Linq.XDocument).Assembly),
            g9,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("单步表达式返回值", st9.ReturnValue, 7);

   // 9b) 单步表达式内可访问变量表 Vars（赋值与读取）
        var g9b = new RoslynTestGlobals { Vars = new Dictionary<string, object?> { ["a"] = 10, ["b"] = 4 } };
        var st9b = await CSharpScript.RunAsync(
            "(int)Vars[\"a\"] * (int)Vars[\"b\"]",
            ScriptOptions.Default
                .AddImports("System.Collections.Generic")
                .AddReferences(typeof(Dictionary<,>).Assembly),
            g9b,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("单步表达式读 Vars", st9b.ReturnValue, 40);

   // 9c) 单步表达式可调用默认引用（JsonSerializer 拼 JSON），无需 #r/using
        var g9c = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        var st9c = await CSharpScript.RunAsync(
            "JsonSerializer.Serialize(new { name = \"x\", v = 1 })",
            ScriptOptions.Default
                .AddImports("System", "System.Collections.Generic", "System.Linq", "System.Text",
                    "System.IO", "System.Text.RegularExpressions", "System.Threading.Tasks",
                    "System.Text.Json", "System.Net.Http", "System.Xml.Linq")
                .AddReferences(
                    typeof(Dictionary<,>).Assembly,
                    typeof(Enumerable).Assembly,
                    typeof(System.Text.Json.JsonSerializer).Assembly,
                    typeof(System.Net.Http.HttpClient).Assembly,
                    typeof(System.Xml.Linq.XDocument).Assembly),
            g9c,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.AssertEq("单步表达式默认引用", st9c.ReturnValue, "{\"name\":\"x\",\"v\":1}");

   // 10) 默认引用含 Microsoft.Win32.Registry：脚本写 using Microsoft.Win32; 即可读写注册表，
   //     无需在「引用 DLL（可选）」里填绝对路径（该程序集随共享框架自带）。
        var g10 = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "using Microsoft.Win32;" +
            "Vars[\"hasCu\"] = Registry.CurrentUser != null;" +
            "Vars[\"typeName\"] = typeof(RegistryKey).FullName;",
            ScriptOptions.Default
                .AddImports("System", "System.Collections.Generic", "System.Linq", "System.Text",
                    "System.IO", "System.Text.RegularExpressions", "System.Threading.Tasks",
                    "System.Text.Json", "System.Net.Http", "System.Xml.Linq")
                .AddReferences(
                    typeof(Dictionary<,>).Assembly,
                    typeof(Enumerable).Assembly,
                    typeof(System.Text.Json.JsonSerializer).Assembly,
                    typeof(System.Net.Http.HttpClient).Assembly,
                    typeof(System.Xml.Linq.XDocument).Assembly,
                    typeof(Microsoft.Win32.Registry).Assembly),
            g10,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.Assert("默认引用：Registry.CurrentUser 可见", (bool)g10.Vars["hasCu"]!);
        EngineSmokeTests.AssertEq("默认引用：RegistryKey 类型可见", g10.Vars["typeName"], "Microsoft.Win32.RegistryKey");

   // 10b) 运行时真加载验证（只读，不写用户注册表）：OpenSubKey 走真实的
   //     Microsoft.Win32.Registry 实现，能打开 HKCU\Software 即证明程序集可用。
        var g10b = new RoslynTestGlobals { Vars = new Dictionary<string, object?>() };
        await CSharpScript.RunAsync(
            "using Microsoft.Win32;" +
            "using (var k = Registry.CurrentUser.OpenSubKey(@\"Software\")) " +
            "{ Vars[\"opened\"] = k != null; }",
            ScriptOptions.Default
                .AddImports("System", "System.Collections.Generic", "System.Linq", "System.Text",
                    "System.IO", "System.Text.RegularExpressions", "System.Threading.Tasks",
                    "System.Text.Json", "System.Net.Http", "System.Xml.Linq")
                .AddReferences(
                    typeof(Dictionary<,>).Assembly,
                    typeof(Enumerable).Assembly,
                    typeof(System.Text.Json.JsonSerializer).Assembly,
                    typeof(System.Net.Http.HttpClient).Assembly,
                    typeof(System.Xml.Linq.XDocument).Assembly,
                    typeof(Microsoft.Win32.Registry).Assembly),
            g10b,
            typeof(RoslynTestGlobals));
        EngineSmokeTests.Assert("注册表：HKCU\\Software 可打开", (bool)g10b.Vars["opened"]!);
    }
}
