using System;
using System.Collections.Generic;

namespace RotoPad.Core.Engine;

/// <summary>
/// 内置模块的默认输出变量表。
/// 引擎在步骤没有显式 <see cref="Step.Outputs"/> 映射时，会把模块输出键原样写入变量表；
/// 变量引用地图需要这张表，才能把「上游步骤输出」识别为已定义变量，
/// 避免 <c>{path}</c> 这类引用被误报为悬空。
/// 新增内置模块且会写输出时，请同步补这里（只影响编辑器提示，不影响运行）。
/// </summary>
public static class ModuleOutputCatalog
{
    private static readonly Dictionary<string, string[]> Map = new(StringComparer.Ordinal)
    {
        ["LaunchApp"] = new[] { "ok", "exitCode", "error" },
        ["OpenUrl"] = new[] { "ok", "error" },
        ["RunScript"] = new[] { "ok", "exitCode", "stdOut", "stdErr", "error" },
        ["SetClipboard"] = new[] { "ok", "error" },
        ["GetClipboardText"] = new[] { "text", "ok", "error" },
        ["GetSelectedText"] = new[] { "text", "ok", "error" },
        ["ShowMessage"] = new[] { "result" },
        ["Toast"] = new[] { "ok", "error" },
        ["QrCode"] = new[] { "path", "ok", "error" },
        ["CustomForm"] = new[] { "ok", "error" },
        ["MouseInput"] = new[] { "x", "y", "ok", "error" },
        ["GetSystemPath"] = new[] { "path", "ok", "error" },
        ["GetActiveProcessInfo"] = new[] { "path", "processName", "pid", "success", "ok", "error" },
        ["ImageBase64"] = new[] { "base64", "imagePath", "width", "height", "ok", "error" },
        ["TextProcess"] = new[] { "result", "ok", "error" },
        ["GetClipboardImage"] = new[] { "imagePath", "base64", "width", "height", "ok", "error" },
        ["WaitClipboardChange"] = new[] { "changed", "timedOut", "format", "text", "ok", "error" },
        ["KeyOperation"] = new[] { "isDown", "isLocked", "ok", "error" },
        ["ReportProgress"] = new[] { "ok", "error" },
        ["AutoClicker"] = new[] { "clicked", "cancelled" },
        ["ReadFile"] = new[] { "content", "ok", "error" },
        ["WriteTextFile"] = new[] { "ok", "error" },
        ["FileOperation"] = new[] { "ok", "error" },
        ["CheckPathExists"] = new[] { "exists", "isFile", "isDir" },
        ["GetTempPath"] = new[] { "path", "ok" },
        ["RunCSharp"] = new[] { "result", "ok", "error" },
        ["RunCSharpExpr"] = new[] { "result", "ok", "error" }
    };

   /// <summary>取某模块类型的默认输出键；未登记返回空集合。</summary>
    public static IReadOnlyCollection<string> GetOutputs(string? moduleType)
    {
        if (moduleType is null || !Map.TryGetValue(moduleType, out var keys))
        {
            return Array.Empty<string>();
        }

        return keys;
    }
}
