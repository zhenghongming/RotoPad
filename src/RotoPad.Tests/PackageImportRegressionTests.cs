using System;
using System.IO;
using RotoPad.App.Services;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>.rpaction 不可信输入入口回归：坏 JSON / 未知版本 / 未知动作类型都返回失败而不是抛异常。</summary>
public static class PackageImportRegressionTests
{
    public static void Run()
    {
        Console.WriteLine("动作包导入回归:");
        string dir = Path.Combine(Path.GetTempPath(), "rotopad-rpaction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string bad = Path.Combine(dir, "bad.rpaction");
            File.WriteAllText(bad, "{ not valid json");
            bool threw = false;
            ActionImportResult? result = null;
            string? error = null;
            try { result = ActionPackageService.ImportFromFile(bad, out error); }
            catch { threw = true; }
            EngineSmokeTests.Assert("损坏动作包：返回失败而不抛出", !threw && result is null && !string.IsNullOrWhiteSpace(error));

            string future = Path.Combine(dir, "future.rpaction");
            File.WriteAllText(future,
                "{\"Version\":999,\"Generator\":\"RotoPad\",\"Action\":{\"$type\":\"simple\",\"Id\":\"x\",\"Name\":\"future\"}}");
            EngineSmokeTests.Assert("未来版本动作包：明确拒绝", ActionPackageService.ImportFromFile(future, out error) is null
                && (error ?? string.Empty).Contains("版本"));

            string valid = Path.Combine(dir, "valid.rpaction");
            var action = new SimpleAction { Id = "old", Name = "valid-action", Icon = "builtin:gear" };
            action.Simple.Type = SimpleActionType.LaunchApp;
            action.Simple.Exe = "notepad.exe";
            ActionPackageService.ExportToFile(action, valid);
            var imported = ActionPackageService.ImportFromFile(valid, out error);
            EngineSmokeTests.Assert("有效动作包：可往返导入并重置 Id",
                imported?.Action is SimpleAction && imported.Action.Name == "valid-action"
                && imported.Action.Id != "old" && error is null);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }
}
