using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Modules;

/// <summary>
/// C# 脚本的进程级执行宿主：父进程把请求写到临时 JSON，重新启动 RotoPad.exe
/// 以 --csharp-worker 运行 Roslyn，并把结果/变量/日志写回。取消时直接结束整个子进程，
/// 因而脚本里的同步死循环也能被紧急停止。该隔离只解决可取消性，不是安全沙箱。
/// </summary>
internal static class CSharpScriptWorker
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool IsWorkerInvocation(string[] args) =>
        args.Length >= 3 && string.Equals(args[0], "--csharp-worker", StringComparison.Ordinal);

    /// <summary>worker 模式入口（由 App.OnStartup 在单实例锁之前调用）。</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        string requestPath = args[1];
        string responsePath = args[2];
        try
        {
            string requestJson = await File.ReadAllTextAsync(requestPath);
            var request = JsonSerializer.Deserialize<CSharpWorkerRequest>(requestJson, JsonOptions)
                          ?? throw new InvalidDataException("脚本宿主请求为空");
            var vars = DecodeVars(request.Vars);
            var logs = new List<string>();
            var notifications = new List<string>();
            var (result, error) = await RoslynScriptHelper.EvaluateInProcessAsync(
                request.Code, vars, m => notifications.Add(m), m => logs.Add(m),
                new IntPtr(request.Target), request.References, CancellationToken.None);

            var response = new CSharpWorkerResponse
            {
                Ok = error is null,
                Error = error,
                HasResult = true,
                Result = JsonSerializer.SerializeToElement(RoslynScriptHelper.NormalizeResult(result), JsonOptions),
                Vars = EncodeVars(vars),
                Logs = logs,
                Notifications = notifications
            };
            await File.WriteAllTextAsync(responsePath, JsonSerializer.Serialize(response, JsonOptions));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                var response = new CSharpWorkerResponse { Ok = false, Error = "脚本宿主异常：" + ex.Message };
                await File.WriteAllTextAsync(responsePath, JsonSerializer.Serialize(response, JsonOptions));
            }
            catch
            {
                // 连错误响应都写不出时，父进程会用退出码/超时兜底。
            }

            return 1;
        }
    }

    /// <summary>当前进程是否适合作为父进程启动独立脚本宿主（测试宿主/未知宿主回退进程内）。</summary>
    public static string? TryResolveHostExecutable()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return null;

        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string candidate = Path.Combine(AppContext.BaseDirectory, "RotoPad.exe");
            if (!File.Exists(candidate)) return null;
            exe = candidate;
        }

        return string.Equals(Path.GetFileNameWithoutExtension(exe), "RotoPad", StringComparison.OrdinalIgnoreCase)
               && File.Exists(exe)
            ? exe
            : null;
    }

    /// <summary>在当前进程内执行请求（仅供 worker 自身使用）。</summary>
    public static bool TryEncodeVars(IDictionary<string, object?> vars, out Dictionary<string, JsonElement> encoded)
    {
        try
        {
            encoded = vars.ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value, JsonOptions));
            return true;
        }
        catch
        {
            encoded = new Dictionary<string, JsonElement>();
            return false;
        }
    }

    public static Dictionary<string, JsonElement> EncodeVars(IDictionary<string, object?> vars) =>
        vars.ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value, JsonOptions));

    public static Dictionary<string, object?> DecodeVars(Dictionary<string, JsonElement>? vars)
    {
        var result = new Dictionary<string, object?>();
        if (vars is null) return result;
        foreach (var kv in vars) result[kv.Key] = DecodeElement(kv.Value);
        return result;
    }

    public static object? DecodeElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt32(out int i) ? i
            : element.TryGetInt64(out long l) ? l
            : element.TryGetDecimal(out decimal m) ? m
            : element.GetDouble(),
        JsonValueKind.Array => element.EnumerateArray().Select(DecodeElement).ToList(),
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => DecodeElement(p.Value)),
        _ => element.GetRawText()
    };

    public static async Task<(object? Result, string? Error)> InvokeAsync(
        string hostExecutable, string code, Dictionary<string, object?> vars,
        Action<string>? notify, Action<string>? log, IntPtr target, string? references, CancellationToken ct)
    {
        if (!TryEncodeVars(vars, out var encodedVars))
        {
            return await RoslynScriptHelper.EvaluateInProcessAsync(code, vars, notify, log, target, references, ct);
        }

        string requestPath = Path.Combine(Path.GetTempPath(), "rotopad-script-" + Guid.NewGuid().ToString("N") + ".req");
        string responsePath = requestPath + ".resp";
        try
        {
            var request = new CSharpWorkerRequest
            {
                Code = code,
                References = references,
                Target = target.ToInt64(),
                Vars = encodedVars
            };
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, JsonOptions), ct)
                .ConfigureAwait(false);

            var psi = new ProcessStartInfo(hostExecutable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            psi.ArgumentList.Add("--csharp-worker");
            psi.ArgumentList.Add(requestPath);
            psi.ArgumentList.Add(responsePath);

            using var process = Process.Start(psi)
                                ?? throw new InvalidOperationException("无法启动 C# 脚本宿主");
            using var cancelRegistration = ct.Register(() =>
            {
                try { process.Kill(entireProcessTree: true); }
                catch { /* 已退出/无权限 */ }
            });

            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { /* 已终止 */ }
                throw;
            }

            if (!File.Exists(responsePath))
            {
                return (null, $"C# 脚本宿主异常退出（退出码 {process.ExitCode}），未返回结果");
            }

            var response = JsonSerializer.Deserialize<CSharpWorkerResponse>(
                await File.ReadAllTextAsync(responsePath, ct).ConfigureAwait(false), JsonOptions);
            if (response is null) return (null, "C# 脚本宿主返回了空响应");

            // 日志/提示在宿主进程里不能直接回到 UI，脚本结束后按原顺序回放。
            foreach (string line in response.Logs)
            {
                if (log is not null)
                {
                    log(line);
                    Logger.Info($"[脚本] {line}");
                }
                else
                {
                    Logger.Info($"[脚本] {line}");
                }
            }

            foreach (string line in response.Notifications) notify?.Invoke(line);

            if (response.Vars is not null)
            {
                var newVars = DecodeVars(response.Vars);
                vars.Clear();
                foreach (var kv in newVars) vars[kv.Key] = kv.Value;
            }

            object? result = response.HasResult ? DecodeElement(response.Result) : null;
            return (result, response.Ok ? null : response.Error);
        }
        finally
        {
            try { if (File.Exists(requestPath)) File.Delete(requestPath); } catch { /* 临时文件 */ }
            try { if (File.Exists(responsePath)) File.Delete(responsePath); } catch { /* 临时文件 */ }
        }
    }

    private sealed class CSharpWorkerRequest
    {
        public string Code { get; set; } = string.Empty;
        public string? References { get; set; }
        public long Target { get; set; }
        public Dictionary<string, JsonElement>? Vars { get; set; }
    }

    private sealed class CSharpWorkerResponse
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public bool HasResult { get; set; }
        public JsonElement Result { get; set; }
        public Dictionary<string, JsonElement>? Vars { get; set; }
        public List<string> Logs { get; set; } = new();
        public List<string> Notifications { get; set; } = new();
    }
}
