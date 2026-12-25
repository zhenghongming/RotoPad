using System;
using System.IO;
using RotoPad.Core.Scripting;

namespace RotoPad.Tests;

/// <summary>
/// 脚本 references 相对路径解析 + explorer 退出码 1 白名单 的离线验证。
/// </summary>
internal static class ScriptReferencePathTests
{
    public static void Run()
    {
        Console.WriteLine("脚本引用路径 / 退出码策略:");

        string baseDir = Path.Combine(Path.GetTempPath(), "rotopad-exe-dir");

   // 1) 相对路径按 exe 目录解析（用户示例：.\Data\libs\abc.dll）
        EngineSmokeTests.AssertEq(
            "相对路径 .\\Data\\libs\\abc.dll 按 exe 目录解析",
            ScriptReferenceResolver.Resolve(@".\Data\libs\abc.dll", baseDir),
            Path.Combine(baseDir, "Data", "libs", "abc.dll"));

   // 2) 省略 .\ 的相对路径同样支持
        EngineSmokeTests.AssertEq(
            "相对路径 Data\\libs\\abc.dll 按 exe 目录解析",
            ScriptReferenceResolver.Resolve(@"Data\libs\abc.dll", baseDir),
            Path.Combine(baseDir, "Data", "libs", "abc.dll"));

   // 3) 绝对路径原样返回
        string abs = Path.Combine(baseDir, "libs", "x.dll");
        EngineSmokeTests.AssertEq("绝对路径原样返回", ScriptReferenceResolver.Resolve(abs, baseDir), abs);

   // 4) 带成对引号的路径去掉引号
        EngineSmokeTests.AssertEq(
            "带引号的相对路径可解析",
            ScriptReferenceResolver.Resolve("\".\\Data\\libs\\abc.dll\"", baseDir),
            Path.Combine(baseDir, "Data", "libs", "abc.dll"));

   // 5) 空 / 非法输入返回 null（调用方跳过并记日志）
        EngineSmokeTests.Assert("null 路径返回 null", ScriptReferenceResolver.Resolve(null, baseDir) is null);
        EngineSmokeTests.Assert("空白路径返回 null", ScriptReferenceResolver.Resolve("   ", baseDir) is null);

   // 6) explorer 退出码 1 视为正常（仅 cmd 引擎 + 首命令为 explorer）
        EngineSmokeTests.Assert("cmd + explorer 退出码 1 不视为失败",
            ScriptExitPolicy.IsBenignExplorerExit("cmd", @"explorer /select, ""C:\Windows\notepad.exe""", 1));
        EngineSmokeTests.Assert("cmd + explorer.exe 退出码 1 不视为失败",
            ScriptExitPolicy.IsBenignExplorerExit("CMD", @"explorer.exe /select, ""C:\a b\c.exe""", 1));
        EngineSmokeTests.Assert("cmd + explorer 退出码 1 → IsSuccess 为 true",
            ScriptExitPolicy.IsSuccess("cmd", "explorer /select, C:\\x\\y.exe", 1));
        EngineSmokeTests.Assert("cmd + 非 explorer 退出码 1 仍视为失败",
            !ScriptExitPolicy.IsSuccess("cmd", "notepad.exe", 1));
        EngineSmokeTests.Assert("cmd + explorer 退出码 2 仍视为失败",
            !ScriptExitPolicy.IsSuccess("cmd", "explorer /select, C:\\x\\y.exe", 2));
        EngineSmokeTests.Assert("非 cmd 引擎的 explorer 退出码 1 不适用白名单",
            !ScriptExitPolicy.IsSuccess("powershell", "explorer /select, C:\\x\\y.exe", 1));
        EngineSmokeTests.Assert("exitCode=0 恒为成功",
            ScriptExitPolicy.IsSuccess("cmd", "anything", 0));
    }
}
