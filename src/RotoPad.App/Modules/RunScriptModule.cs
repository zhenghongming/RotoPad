using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Scripting;
using RotoPad.Storage.Json;

namespace RotoPad.App.Modules;

/// <summary>
/// 暴露给 C# 脚本的全局对象。脚本中可直接使用其成员名：
/// Vars（变量表，脚本可读取/写入，写回会持久化到后续步骤）、Notify（弹提示）、
/// Log（写日志）、Target（目标窗口句柄）、Result（设置后作为脚本结果）、Cancellation。
/// </summary>
public sealed class ScriptGlobals
{
    public Dictionary<string, object?> Vars { get; set; } = new();

    public Action<string>? Notify { get; set; }

    public Action<string>? Log { get; set; }

    public IntPtr Target { get; set; }

    public object? Result { get; set; }

    public CancellationToken Cancellation { get; set; }
}

/// <summary>
/// Roslyn 脚本执行辅助：默认引用/导入、外部 DLL 引用、求值、结果规范化。
/// 「运行 C# 脚本」(RunCSharp) 与「C# 表达式(单步)」(RunCSharpExpr) 共用，避免重复构建 ScriptOptions。
/// </summary>
internal static class RoslynScriptHelper
{
    private static readonly string[] DefaultImports =
    {
        "System", "System.Collections.Generic", "System.Linq", "System.Text", "System.IO",
        "System.Text.RegularExpressions", "System.Threading.Tasks",
        "System.Text.Json", "System.Net.Http", "System.Xml.Linq"
    };

    private static readonly System.Reflection.Assembly[] DefaultReferences =
    {
        typeof(StepContext).Assembly,
   // globals 类型（Vars/Notify/Log/Result）位于 RotoPad.App；单文件模式下 Roslyn 无法自动取到
   // 它的磁盘定位，必须和 Core 一样通过 exe 旁的元数据 DLL 显式加入引用，否则脚本报 CS7012。
        typeof(ScriptGlobals).Assembly,
        typeof(Enumerable).Assembly,
        typeof(System.Text.Json.JsonSerializer).Assembly,
        typeof(System.Net.Http.HttpClient).Assembly,
        typeof(System.Xml.Linq.XDocument).Assembly,
   // 注册表读写（Microsoft.Win32.Registry）：自 .NET Core 3.0 起随 Microsoft.NETCore.App
   // 共享框架自带（Windows 专属），无需额外 NuGet，脚本里 using Microsoft.Win32; 即可用。
        typeof(global::Microsoft.Win32.Registry).Assembly,
   // WinForms（System.Windows.Forms）。RotoPad.App 自身启用了 UseWindowsForms，
   // 该程序集随 Microsoft.WindowsDesktop.App 共享框架加载——这里直接取**当前进程加载的那一份**，
   // 自动匹配运行时补丁版本（如 10.0.15 / 10.0.16），不再需要用户手填带版本号的 DLL 绝对路径。
   // 仅加默认引用（与 Registry 一致），不默认导入命名空间：脚本里 `using System.Windows.Forms;` 即可
   // （避免与用户自己 `using System.Windows;` 时的同名类型冲突）。
        typeof(System.Windows.Forms.Form).Assembly
    };

   /// <summary>默认引用的程序集名（日志/测试断言用）。</summary>
    public static IReadOnlyList<string> DefaultReferenceNames { get; } =
        DefaultReferences.Select(a => a.GetName().Name ?? string.Empty).ToList();

   /// <summary>解析程序集的元数据引用源文件：优先 Location；单文件 bundle 内无定位时回退到 exe 旁同名 dll（publish 时附带复制）。</summary>
    private static string? ResolveReferencePath(System.Reflection.Assembly asm)
    {
        try
        {
            var loc = asm.Location;
            if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
            {
                return loc;
            }
        }
        catch { /* 忽略，走回退 */ }

        try
        {
            var sideBySide = Path.Combine(AppContext.BaseDirectory, asm.GetName().Name + ".dll");
            if (File.Exists(sideBySide))
            {
                return sideBySide;
            }
        }
        catch { /* 忽略 */ }

        return null;
    }

   /// <summary>
   /// 构建默认 ScriptOptions（含默认引用/导入），并按 references 追加外部 DLL：
   /// 分号 / 换行分隔的 DLL 路径，支持绝对路径或相对 exe 所在目录的路径
   /// （如 .\Data\libs\abc.dll）；存在才加入，避免单条坏路径导致整体编译失败。
   /// </summary>
   /// <remarks>
   /// 单文件发布兼容：共享框架程序集（System.Linq/Json/Http/Xml/Registry）从磁盘加载、有 Location，直接引用；
   /// RotoPad.Core/App 打进 bundle 后 Location 为空，回退用 exe 旁同名 dll（由
   /// csproj 的 CopyScriptMetadataAssemblies 目标在 publish 时复制，仅供 Roslyn 编译取元数据，
   /// 运行时仍绑定 bundle 内程序集）；两者都没有则跳过并写日志。
   /// </remarks>
    public static ScriptOptions BuildOptions(string? references)
    {
        var opts = ScriptOptions.Default
            .AddImports(DefaultImports);

        var addedNames = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asm in DefaultReferences)
        {
            var src = ResolveReferencePath(asm);
            if (src is not null)
            {
                try
                {
                    opts = opts.AddReferences(MetadataReference.CreateFromFile(src));
                    var n = asm.GetName().Name;
                    if (!string.IsNullOrEmpty(n)) addedNames.Add(n);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"[脚本] 引用程序集 {asm.GetName().Name} 失败，已跳过：{ex.Message}");
                }
            }
            else
            {
                Logger.Warn($"[脚本] 程序集 {asm.GetName().Name} 无磁盘位置（单文件 bundle 内且 exe 旁无同名 dll），已跳过默认引用");
            }
        }

        if (!string.IsNullOrWhiteSpace(references))
        {
            string baseDir = AppDataLocations.BaseDir;
            foreach (var raw in references.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string rawPath = raw.Trim();
                if (rawPath.Length == 0)
                {
                    continue;
                }

   // 相对路径（.\Data\libs\abc.dll / Data\libs\abc.dll）基于 exe 所在目录解析；
   // 绝对路径原样使用。解析失败（非法字符等）时返回 null，记日志并跳过。
                string? path = ScriptReferenceResolver.Resolve(rawPath, baseDir);
                if (path is null)
                {
                    Logger.Warn($"[脚本] 引用路径无效，已跳过：{rawPath}");
                    continue;
                }

                try
                {
                    if (!string.Equals(path, rawPath, StringComparison.OrdinalIgnoreCase))
                    {
                        Logger.Info($"[脚本] 引用相对路径按 exe 目录解析：{rawPath} → {path}");
                    }

                    if (File.Exists(path))
                    {
   // 旧动作里可能手填过 System.Windows.Forms.dll（或其它已内置的默认引用）的完整路径，
   // 不同电脑补丁版本不同（如 10.0.15 / 10.0.16）。已由默认引用提供的同名程序集直接跳过，
   // 避免同一程序集以两个版本/重复身份加入 Roslyn 造成冲突。
                        string? asmName = null;
                        try { asmName = System.Reflection.AssemblyName.GetAssemblyName(path).Name; }
                        catch { /* 不是托管程序集或损坏：交给 Roslyn 报错 */ }
                        if (asmName is not null && addedNames.Contains(asmName))
                        {
                            Logger.Info($"[脚本] 引用的 {asmName} 已由默认引用提供，跳过：{path}");
                            continue;
                        }

                        opts = opts.AddReferences(MetadataReference.CreateFromFile(path));
                        Logger.Info($"[脚本] 已引用外部程序集：{path}");
                    }
                    else
                    {
                        Logger.Info($"[脚本] 引用的 DLL 不存在，已跳过：{path}");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"[脚本] 引用 DLL 失败，已跳过：{path}（{ex.Message}）");
                }
            }
        }

        return opts;
    }

   /// <summary>
   /// 执行一段 C# 脚本/表达式。返回 (结果, 错误信息)；错误为 null 表示成功。
   /// 脚本异常或编译错误均被捕获并转为 error 文本（编译错误含诊断明细）。
   /// </summary>
    public static async Task<(object? Result, string? Error)> EvaluateAsync(
        string code,
        Dictionary<string, object?> vars,
        Action<string>? notify,
        Action<string>? log,
        IntPtr target,
        string? references,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string? host = CSharpScriptWorker.TryResolveHostExecutable();
        if (host is not null)
        {
            return await CSharpScriptWorker.InvokeAsync(
                host, code, vars, notify, log, target, references, ct);
        }

        // 测试宿主或未知宿主没有 RotoPad.exe 可重启时退回进程内执行。
        return await EvaluateInProcessAsync(code, vars, notify, log, target, references, ct);
    }

    /// <summary>当前进程内执行（供脚本 worker 自身与无独立宿主的测试宿主使用）。</summary>
    public static async Task<(object? Result, string? Error)> EvaluateInProcessAsync(
        string code,
        Dictionary<string, object?> vars,
        Action<string>? notify,
        Action<string>? log,
        IntPtr target,
        string? references,
        CancellationToken ct)
    {
        var globals = new ScriptGlobals
        {
            Vars = vars,
   // 避免脚本调用 N(...) 时 Notify 为 null 抛 NRE
            Notify = notify ?? (_ => { }),
   // 试运行模式下 ctx.Log 已接到运行日志面板；有则面板+文件双写，无则只写日志文件
            Log = log is not null
                ? (Action<string>)(msg => { log(msg); Logger.Info($"[脚本] {msg}"); })
                : msg => Logger.Info($"[脚本] {msg}"),
            Target = target,
            Cancellation = ct
        };

        try
        {
            ct.ThrowIfCancellationRequested();
            var state = await CSharpScript.RunAsync(code, BuildOptions(references), globals, typeof(ScriptGlobals),
                cancellationToken: ct);
            object? result = state.ReturnValue;
            if (globals.Result is not null)
            {
                result = globals.Result;
            }

            return (result, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 交给 ComboEngine 按“用户取消”处理，不伪装成脚本编译/运行失败。
            throw;
        }
        catch (CompilationErrorException cex)
        {
            string msg = string.Join(Environment.NewLine, cex.Diagnostics.Select(d => d.ToString()));
            Logger.Warn($"C# 脚本编译错误：{msg}");
            return (null, msg);
        }
        catch (Exception ex)
        {
            Logger.Warn($"C# 脚本运行异常：{ex.Message}");
            return (null, ex.Message);
        }
    }

   /// <summary>
   /// 规范化脚本结果以便下游步骤消费：
   /// - null / 字符串 / 标量（数值、bool、char、enum、decimal、DateTime、Guid、IntPtr 等）原样保留，便于算术与文本插值；
   /// - 其余对象（List/Dictionary/匿名类型/自定义对象/数组等）序列化为 JSON 字符串，
   ///   避免下游取用时只得到无用的 ToString()（如 "System.Collections.Generic.List`1[System.Int32]"）。
   /// 序列化失败则退化为 ToString()，保证不丢值。
   /// </summary>
    public static object? NormalizeResult(object? value)
    {
        if (value is null || value is string)
        {
            return value;
        }

        Type t = value.GetType();
        if (t.IsPrimitive || t.IsEnum || value is decimal || value is DateTime ||
            value is DateTimeOffset || value is TimeSpan || value is Guid || value is IntPtr)
        {
            return value;
        }

        try
        {
            return System.Text.Json.JsonSerializer.Serialize(value);
        }
        catch
        {
            return value.ToString();
        }
    }
}

/// <summary>
/// 运行 C# 脚本模块：用 Roslyn 动态编译并执行 script 参数中的 C# 代码。
/// 脚本可读取/修改变量表（Vars）、弹提示（Notify）、写日志（Log）；其返回值或显式设置的
/// Result 写入输出变量 result（可在步骤的输出映射里改名）。编译/运行异常写入 error + ok=false。
/// </summary>
internal sealed class RunCSharpModule : IActionModule
{
    public string Type => "RunCSharp";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string code = ctx.GetParam("script");

        if (string.IsNullOrWhiteSpace(code))
        {
            r.Outputs["ok"] = false;
            r.Outputs["result"] = null;
            r.Outputs["error"] = "script 为空";
            ctx.Notify?.Invoke("运行 C# 脚本：script 参数为空");
            return r;
        }

        var (result, error) = await RoslynScriptHelper.EvaluateAsync(
            code, ctx.Variables, ctx.Notify, ctx.Log, ctx.TargetHwnd, ctx.GetParam("references"), ct);

        if (error is not null)
        {
            r.Outputs["ok"] = false;
            r.Outputs["result"] = null;
            r.Outputs["error"] = error;
            ctx.Notify?.Invoke("运行 C# 脚本：" + (error.Contains("编译") ? "编译错误" : error));
            return r;
        }

        r.Outputs["result"] = RoslynScriptHelper.NormalizeResult(result);
        r.Outputs["ok"] = true;
        return r;
    }
}

/// <summary>
/// C# 表达式(单步) 模块：轻量执行一段 C# 表达式/单行代码（Roslyn），结果写入指定变量（默认 result）。
/// 与「运行 C# 脚本」共享默认引用与 Vars/Notify/Log/Result 全局对象；适合在组合里做单步计算、
/// 取当前时间、拼 JSON、调用一行 Linq 等。expr 可以是单表达式（其求值结果作为 result），
/// 也可以是赋值时语句（如 Vars["x"]=1;，结果走变量表）。编译/运行异常写入 error + ok=false。
/// </summary>
internal sealed class RunCSharpExprModule : IActionModule
{
    public string Type => "RunCSharpExpr";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string code = ctx.GetParam("expr");

        if (string.IsNullOrWhiteSpace(code))
        {
            r.Outputs["ok"] = false;
            r.Outputs["result"] = null;
            r.Outputs["error"] = "expr 为空";
            ctx.Notify?.Invoke("C# 表达式：expr 参数为空");
            return r;
        }

        var (result, error) = await RoslynScriptHelper.EvaluateAsync(
            code, ctx.Variables, ctx.Notify, ctx.Log, ctx.TargetHwnd, ctx.GetParam("references"), ct);

        if (error is not null)
        {
            r.Outputs["ok"] = false;
            r.Outputs["result"] = null;
            r.Outputs["error"] = error;
            ctx.Notify?.Invoke("C# 表达式：" + (error.Contains("编译") ? "编译错误" : error));
            return r;
        }

        string outName = ctx.GetParam("output", "result");
        if (string.IsNullOrWhiteSpace(outName))
        {
            outName = "result";
        }

        r.Outputs[outName] = RoslynScriptHelper.NormalizeResult(result);
        r.Outputs["ok"] = true;
        return r;
    }
}
