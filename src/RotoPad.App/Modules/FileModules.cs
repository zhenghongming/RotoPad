using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Text;

namespace RotoPad.App.Modules;

/// <summary>
/// 文件与系统相关模块（模块库扩展）。
/// 全部为纯 .NET 文件操作，无 UI 依赖，可在组合动作编辑器/离线引擎中直接使用。
/// </summary>

/// <summary>读取文本文件内容到变量 content。</summary>
internal sealed class ReadFileModule : IActionModule
{
    public string Type => "ReadFile";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string path = ctx.GetParam("path");
        if (string.IsNullOrWhiteSpace(path))
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = "path 为空";
            return r;
        }

        try
        {
            Encoding enc = FileModuleEncodingHelper.ParseEncoding(ctx.GetParam("encoding", "utf-8"));
            r.Outputs["content"] = await File.ReadAllTextAsync(path, enc, ct).ConfigureAwait(false);
            r.Outputs["ok"] = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"ReadFile 失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>写入/追加文本到文件。</summary>
internal sealed class WriteTextFileModule : IActionModule
{
    public string Type => "WriteTextFile";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string path = ctx.GetParam("path");
        if (string.IsNullOrWhiteSpace(path))
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = "path 为空";
            return r;
        }

        try
        {
            string content = ctx.GetParam("content");
            Encoding enc = FileModuleEncodingHelper.ParseEncoding(ctx.GetParam("encoding", "utf-8"));
            bool append = ctx.GetParam("append").Equals("true", StringComparison.OrdinalIgnoreCase);
            if (append)
            {
                await File.AppendAllTextAsync(path, content, enc, ct).ConfigureAwait(false);
            }
            else
            {
                await File.WriteAllTextAsync(path, content, enc, ct).ConfigureAwait(false);
            }

            r.Outputs["ok"] = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"WriteTextFile 失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>文件/目录操作：copy / move / rename / delete / createdir。</summary>
internal sealed class FileOperationModule : IActionModule
{
    public string Type => "FileOperation";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string op = ctx.GetParam("operation", string.Empty).Trim().ToLowerInvariant();
        string source = ctx.GetParam("source");
        string dest = ctx.GetParam("dest");
        bool overwrite = !ctx.GetParam("overwrite").Equals("false", StringComparison.OrdinalIgnoreCase);

        try
        {
            switch (op)
            {
                case "copy":
                {
                    if (string.IsNullOrWhiteSpace(source))
                    {
                        r.Outputs["ok"] = false;
                        r.Outputs["error"] = "source 为空";
                        return r;
                    }

                    await Task.Run(() => FileOps.Copy(source, dest, overwrite), ct).ConfigureAwait(false);
                    break;
                }

                case "move":
                case "rename":
                {
                    if (string.IsNullOrWhiteSpace(source))
                    {
                        r.Outputs["ok"] = false;
                        r.Outputs["error"] = "source 为空";
                        return r;
                    }

                    await Task.Run(() => FileOps.Move(source, dest, overwrite), ct).ConfigureAwait(false);
                    break;
                }

                case "delete":
                    await Task.Run(() =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (Directory.Exists(source))
                        {
                            Directory.Delete(source, true);
                        }
                        else
                        {
                            File.Delete(source);
                        }
                    }, ct).ConfigureAwait(false);

                    break;

                case "createdir":
                    await Task.Run(() => Directory.CreateDirectory(source), ct).ConfigureAwait(false);
                    break;

                default:
                    r.Outputs["ok"] = false;
                    r.Outputs["error"] = "未知 operation：" + op;
                    return r;
            }

            r.Outputs["ok"] = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"FileOperation({op}) 失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>检查路径是否存在，并区分文件/目录。</summary>
internal sealed class CheckPathExistsModule : IActionModule
{
    public string Type => "CheckPathExists";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string path = ctx.GetParam("path");
        bool fileExists = File.Exists(path);
        bool dirExists = Directory.Exists(path);
        r.Outputs["exists"] = fileExists || dirExists;
        r.Outputs["isFile"] = fileExists;
        r.Outputs["isDir"] = dirExists;
        return Task.FromResult(r);
    }
}

/// <summary>生成一个临时文件路径（不创建文件，除非 extension 为空时返回系统临时文件名）。</summary>
internal sealed class GetTempPathModule : IActionModule
{
    public string Type => "GetTempPath";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string ext = ctx.GetParam("extension").Trim();
        string path;
        if (string.IsNullOrEmpty(ext))
        {
            path = Path.GetTempFileName();
        }
        else
        {
            if (!ext.StartsWith(".", StringComparison.Ordinal))
            {
                ext = "." + ext;
            }

            path = Path.Combine(Path.GetTempPath(), $"rotopad_{Guid.NewGuid():N}{ext}");
        }

        r.Outputs["path"] = path;
        r.Outputs["ok"] = true;
        return Task.FromResult(r);
    }
}

internal static class FileModuleEncodingHelper
{
   /// <summary>按名称解析文本编码，无法识别时回退 UTF-8（无 BOM）。GBK 等代码页编码在取之前会确保已注册。</summary>
    public static Encoding ParseEncoding(string name) =>
        CodePagesEncodings.GetEncoding(name, new UTF8Encoding(false));
}
