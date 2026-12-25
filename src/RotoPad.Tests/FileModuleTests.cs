using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 文件模块离线集成测试（模块库扩展）。
/// 用与真实文件模块行为一致的“假模块”验证引擎对文件读写/复制/存在性检查的
/// 参数解析（$$= 插值）、输出映射与变量回写；零 Windows/UI 依赖。
/// </summary>
public static class FileModuleTests
{
    public static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rotopad_filetest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var reg = new ModuleRegistry();
            reg.RegisterModule(new FakeWriteFile());
            reg.RegisterModule(new FakeReadFile());
            reg.RegisterModule(new FakeCopyFile());
            reg.RegisterModule(new FakeCheckExists());

            var combo = new ComboAction { Name = "文件IO" };
            combo.Variables.Add(new Variable { Name = "who", Type = VariableType.Text, Default = "世界" });

            string aPath = Path.Combine(dir, "a.txt");
            string bPath = Path.Combine(dir, "b.txt");

   // 1) 写文件（content 用 $$= 插值 who 变量）
            combo.Steps.Add(new Step
            {
                Module = "FakeWriteFile",
                Params = new Dictionary<string, string>
                {
                    ["path"] = "$$=" + aPath,
                    ["content"] = "$$=hello {who}"
                }
            });

   // 2) 读文件 → 输出到变量 content
            combo.Steps.Add(new Step
            {
                Module = "FakeReadFile",
                Params = new Dictionary<string, string> { ["path"] = "$$=" + aPath }
            });

   // 3) 检查 a 是否存在（输出 exists/isFile/isDir）
            combo.Steps.Add(new Step
            {
                Module = "FakeCheckExists",
                Params = new Dictionary<string, string> { ["path"] = "$$=" + aPath }
            });

   // 4) 复制 a -> b
            combo.Steps.Add(new Step
            {
                Module = "FakeCopyFile",
                Params = new Dictionary<string, string>
                {
                    ["source"] = "$$=" + aPath,
                    ["dest"] = "$$=" + bPath
                }
            });

   // 5) 检查 b 是否存在
            combo.Steps.Add(new Step
            {
                Module = "FakeCheckExists",
                Params = new Dictionary<string, string> { ["path"] = "$$=" + bPath }
            });

            var ctx = new StepContext { Variables = new Dictionary<string, object?>() };
            var engine = new ComboEngine(reg);
            engine.ExecuteAsync(combo, ctx, CancellationToken.None).GetAwaiter().GetResult();

            EngineSmokeTests.AssertEq(
                "文件IO-写入并用 $$= 插值读回内容",
                ctx.Variables.TryGetValue("content", out var c) ? (string?)c : null,
                "hello 世界");

            EngineSmokeTests.AssertEq(
                "文件IO-b 存在性检查为真",
                ctx.Variables.TryGetValue("exists", out var e2) ? (bool?)e2 : null,
                true);

            EngineSmokeTests.Assert(
                "文件IO-b 文件实际落盘",
                File.Exists(bPath) && File.ReadAllText(bPath, new UTF8Encoding(false)) == "hello 世界");
        }
        finally
        {
            try { Directory.Delete(dir, true); }
            catch { /* 忽略清理失败 */ }
        }
    }

   // ---------------- 与真实文件模块行为一致的假模块（仅离线验证引擎管线） ----------------

    private sealed class FakeWriteFile : IActionModule
    {
        public string Type => "FakeWriteFile";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            File.WriteAllText(ctx.GetParam("path"), ctx.GetParam("content"), new UTF8Encoding(false));
            return Task.FromResult(new ModuleResult { Outputs = { ["ok"] = true } });
        }
    }

    private sealed class FakeReadFile : IActionModule
    {
        public string Type => "FakeReadFile";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            var r = new ModuleResult();
            r.Outputs["content"] = File.ReadAllText(ctx.GetParam("path"), new UTF8Encoding(false));
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    private sealed class FakeCopyFile : IActionModule
    {
        public string Type => "FakeCopyFile";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            File.Copy(ctx.GetParam("source"), ctx.GetParam("dest"), true);
            return Task.FromResult(new ModuleResult { Outputs = { ["ok"] = true } });
        }
    }

    private sealed class FakeCheckExists : IActionModule
    {
        public string Type => "FakeCheckExists";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            string p = ctx.GetParam("path");
            bool file = File.Exists(p);
            bool dir = Directory.Exists(p);
            return Task.FromResult(new ModuleResult
            {
                Outputs =
                {
                    ["exists"] = file || dir,
                    ["isFile"] = file,
                    ["isDir"] = dir
                }
            });
        }
    }
}
