using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 单动作分享包（.rpaction）序列化往返。验证 Simple/Combo/Text 多态、
/// 变量与步骤、文本模板、以及嵌入图标 base64 在序列化后完整还原；非法 JSON 安全返回 null。
/// 纯 Core 逻辑，零 UI 依赖。
/// </summary>
internal static class ActionPackageTests
{
    public static void Run()
    {
        Console.WriteLine("ActionPackage:");

   // 1) 简单动作往返（含内置图标）
        var simple = new SimpleAction { Name = "打开记事本", Group = "工具", Icon = "builtin:text" };
        simple.Simple.Type = SimpleActionType.LaunchApp;
        simple.Simple.Exe = "notepad.exe";
        var pkg1 = new ActionPackage { Action = simple, Generator = "RotoPad" };
        var back1 = ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(pkg1));
        EngineSmokeTests.Assert("简单动作往返非空", back1?.Action is not null);
        EngineSmokeTests.Assert("简单动作保留名称", back1?.Action?.Name == "打开记事本");
        EngineSmokeTests.Assert("简单动作保留内置图标", back1?.Action?.Icon == "builtin:text");
        EngineSmokeTests.Assert("多态 $type=simple", back1?.Action is SimpleAction);

   // 2) 组合动作往返（含变量与步骤）
        var combo = new ComboAction { Name = "我的组合", Group = "自动化", Icon = "builtin:folder" };
        combo.Variables.Add(new Variable { Name = "x", Default = "5" });
        combo.Steps.Add(new Step
        {
            Module = "Assign",
            Params = new Dictionary<string, string> { ["target"] = "y", ["value"] = "$=@x+1" }
        });
        combo.Steps.Add(new Step
        {
            Module = "Echo",
            Params = new Dictionary<string, string> { ["in"] = "$$=ok" },
            Outputs = new Dictionary<string, string> { ["out"] = "r" }
        });
        var back2 = ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(new ActionPackage { Action = combo }));
        EngineSmokeTests.Assert("组合动作多态 $type=combo", back2?.Action is ComboAction);
        var cb = (ComboAction)back2!.Action!;
        EngineSmokeTests.AssertEq("组合变量保留", cb.Variables.Count, 1);
        EngineSmokeTests.AssertEq("组合步骤保留", cb.Steps.Count, 2);
        EngineSmokeTests.AssertEq("组合步骤模块保留", cb.Steps[0].Module, "Assign");
        EngineSmokeTests.AssertEq("组合参数保留", cb.Steps[0].Params["target"], "y");

   // 3) 文本动作往返（含模板）
        var text = new TextAction { Name = "签名", Group = "文本", Icon = "builtin:text" };
        text.Text.Content = "你好，{date}";
        text.Text.AppendEnter = true;
        text.Text.SendViaClipboard = true;
        var back3 = ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(new ActionPackage { Action = text }));
        EngineSmokeTests.Assert("文本动作多态 $type=text", back3?.Action is TextAction);
        var tb = (TextAction)back3!.Action!;
        EngineSmokeTests.AssertEq("文本模板保留", tb.Text.Content, "你好，{date}");
        EngineSmokeTests.Assert("文本追加回车保留", tb.Text.AppendEnter);
        EngineSmokeTests.Assert("文本剪贴板保留", tb.Text.SendViaClipboard);

   // 4) 嵌入图标往返（base64 + 媒体类型）
        var pkg4 = new ActionPackage
        {
            Action = simple,
            IconData = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
            IconMediaType = "png"
        };
        var back4 = ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(pkg4));
        EngineSmokeTests.Assert("嵌入图标数据往返",
            back4?.IconData == Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }));
        EngineSmokeTests.AssertEq("嵌入图标媒体类型", back4?.IconMediaType, "png");

   // 5) 图标原始文件名往返（导入端据此「同名复用」图标库文件）
        var pkg5 = new ActionPackage
        {
            Action = simple,
            IconData = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
            IconMediaType = "png",
            IconFileName = "myicon.png"
        };
        var back5 = ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(pkg5));
        EngineSmokeTests.AssertEq("图标原始文件名往返", back5?.IconFileName, "myicon.png");
        EngineSmokeTests.Assert("老包无 IconFileName 时为 null",
            ActionPackageSerializer.Deserialize(ActionPackageSerializer.Serialize(new ActionPackage { Action = simple }))
                ?.IconFileName is null);

   // 6) 非法 JSON 安全返回 null
        EngineSmokeTests.Assert("非法 JSON 返回 null", ActionPackageSerializer.Deserialize("不是 json") is null);
    }
}
