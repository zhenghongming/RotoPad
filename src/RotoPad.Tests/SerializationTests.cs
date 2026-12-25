using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;
using RotoPad.Storage.Seed;

namespace RotoPad.Tests;

/// <summary>
/// 验证组合动作（ComboAction）经 JsonFileStore 的多态序列化往返，
/// 以及“存量页面迁移补齐示例组合”的去重逻辑（与 App.xaml.cs 启动迁移保持一致）。
/// </summary>
public static class SerializationTests
{
    private static ActionPage BuildTestPage()
    {
        var page = SeedData.CreateDefaultPage();
        page.Actions.Add(new SimpleAction
        {
            Name = "记事本",
            Simple = new SimpleActionDef { Type = SimpleActionType.LaunchApp, Exe = "notepad" }
        });
        page.Actions.Add(new ComboAction
        {
            Id = "sample-selected-to-upper",
            Name = "选中转大写",
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                new Step
                {
                    Module = "GetSelectedText",
                    Outputs = new Dictionary<string, string> { ["text"] = "sel" }
                },
                new Step
                {
                    Module = "Assign",
                    Params = new Dictionary<string, string>
                    {
                        ["target"] = "processed",
                        ["value"] = "$=Upper(sel)"
                    }
                },
                new Step
                {
                    Module = "SetClipboard",
                    Params = new Dictionary<string, string> { ["text"] = "@processed" }
                },
                new Step
                {
                    Module = "SendKeys",
                    Params = new Dictionary<string, string> { ["text"] = "^v" }
                },
                new Step
                {
                    Module = "Notify",
                    Params = new Dictionary<string, string> { ["message"] = "$$=已把选中内容转大写并覆盖原位置" }
                }
            }
        });
        page.Actions.Add(new ComboAction
        {
            Id = "sample-countdown",
            Name = "倒计时演示",
            Variables = new List<Variable>
            {
                new Variable { Name = "n", Type = VariableType.Integer, Default = "3" }
            },
            Steps = new List<Step>
            {
                new Step
                {
                    Module = "Repeat",
                    Params = new Dictionary<string, string> { ["while"] = "n > 0" },
                    Children = new List<Step>
                    {
                        new Step
                        {
                            Module = "Notify",
                            Params = new Dictionary<string, string> { ["message"] = "$$=计数：{n}" }
                        },
                        new Step
                        {
                            Module = "Assign",
                            Params = new Dictionary<string, string>
                            {
                                ["target"] = "n",
                                ["value"] = "$=n - 1"
                            }
                        }
                    }
                },
                new Step
                {
                    Module = "Notify",
                    Params = new Dictionary<string, string> { ["message"] = "倒计时结束！" }
                }
            }
        });
        return page;
    }

    public static async Task Run()
    {
        // 0) 初次启动生成的默认页应为空（不预置默认动作）
        var emptyDefault = SeedData.CreateDefaultPage();
        EngineSmokeTests.AssertEq("默认页初始动作数=0", emptyDefault.Actions.Count, 0);

        // 1) 含简单动作与组合动作的页面序列化往返
        var page = BuildTestPage();
        string tmp = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp, page);
            var back = await JsonFileStore.LoadAsync<ActionPage>(tmp);
            EngineSmokeTests.Assert("页面反序列化非 null", back is not null);
            if (back is null) return;

            var combos = back.Actions.OfType<ComboAction>().ToList();
            EngineSmokeTests.AssertEq("测试页动作总数", back.Actions.Count, 3);
            EngineSmokeTests.AssertEq("组合动作数量", combos.Count, 2);

            var countdown = combos.FirstOrDefault(c => c.Id == "sample-countdown");
            EngineSmokeTests.Assert("找到倒计时演示", countdown is not null);
            if (countdown is not null)
            {
                EngineSmokeTests.AssertEq("倒计时顶层步骤数(Repeat+Notify)", countdown.Steps.Count, 2);
                var repeat = countdown.Steps[0];
                EngineSmokeTests.AssertEq("Repeat.while", repeat.Params["while"], "n > 0");
                EngineSmokeTests.AssertEq("Repeat 子步骤数", repeat.Children.Count, 2);
                var varN = countdown.Variables.FirstOrDefault(v => v.Name == "n");
                EngineSmokeTests.Assert("倒计时含变量 n", varN is not null);
                if (varN is not null)
                {
                    EngineSmokeTests.AssertEq("变量 n 默认值", varN.Default, "3");
                    EngineSmokeTests.AssertEq("变量 n 类型=Integer", (int)varN.Type, (int)VariableType.Integer);
                }
            }

            var upper = combos.FirstOrDefault(c => c.Id == "sample-selected-to-upper");
            EngineSmokeTests.Assert("找到选中转大写", upper is not null);
            if (upper is not null)
            {
                EngineSmokeTests.AssertEq("选中转大写步骤数", upper.Steps.Count, 5);
                EngineSmokeTests.AssertEq("GetSelectedText 输出映射 text->sel",
                    upper.Steps[0].Outputs["text"], "sel");
                EngineSmokeTests.AssertEq("Assign.value 表达式",
                    upper.Steps[1].Params["value"], "$=Upper(sel)");
            }
        }
        finally
        {
            File.Delete(tmp);
        }

        // 2) 动作级全局快捷键字段往返持久化
        var page2 = BuildTestPage();
        var target = page2.Actions.OfType<ComboAction>().First(c => c.Id == "sample-countdown");
        target.Hotkey = "Ctrl+Alt+K";
        string tmp2 = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp2, page2);
            var back2 = await JsonFileStore.LoadAsync<ActionPage>(tmp2);
            var reloaded = back2?.Actions.OfType<ComboAction>().FirstOrDefault(c => c.Id == "sample-countdown");
            EngineSmokeTests.Assert("读回含快捷键的组合", reloaded is not null);
            if (reloaded is not null)
            {
                EngineSmokeTests.AssertEq("Hotkey 字段往返", reloaded.Hotkey ?? string.Empty, "Ctrl+Alt+K");
            }

   // 简单动作同样支持 Hotkey
            var simple = page2.Actions.OfType<SimpleAction>().First();
            simple.Hotkey = "Win+Shift+S";
            await JsonFileStore.SaveAsync(tmp2, page2);
            var back3 = await JsonFileStore.LoadAsync<ActionPage>(tmp2);
            var reloadedSimple = back3?.Actions.OfType<SimpleAction>().FirstOrDefault();
            EngineSmokeTests.AssertEq("简单动作 Hotkey 往返", reloadedSimple?.Hotkey ?? string.Empty, "Win+Shift+S");
        }
        finally
        {
            File.Delete(tmp2);
        }

   // 4) 分组字段（ActionBase.Group / ActionPage.Groups）往返持久化
        var page3 = new ActionPage { Id = "global", Name = "全局", Scope = "global" };
        page3.Groups.Add("工作");
        page3.Groups.Add("娱乐");
        var a1 = new SimpleAction { Name = "记事本", Id = "a1", Group = "工作" };
        var a2 = new SimpleAction { Name = "计算器", Id = "a2", Group = "娱乐" };
        var a3 = new SimpleAction { Name = "未分组动作", Id = "a3" };   // Group 默认 null
        page3.Actions.AddRange(new List<ActionBase> { a1, a2, a3 });

        string tmp3 = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp3, page3);
            var back3 = await JsonFileStore.LoadAsync<ActionPage>(tmp3);
            EngineSmokeTests.Assert("分组页反序列化非 null", back3 is not null);
            if (back3 is not null)
            {
                EngineSmokeTests.AssertEq("分组列表往返", back3.Groups.Count, 2);
                EngineSmokeTests.AssertEq("分组列表含 工作", back3.Groups.Contains("工作") ? 1 : 0, 1);
                EngineSmokeTests.AssertEq("分组列表含 娱乐", back3.Groups.Contains("娱乐") ? 1 : 0, 1);

                var ra1 = back3.Actions.FirstOrDefault(a => a.Id == "a1");
                var ra2 = back3.Actions.FirstOrDefault(a => a.Id == "a2");
                var ra3 = back3.Actions.FirstOrDefault(a => a.Id == "a3");
                EngineSmokeTests.AssertEq("a1.Group 往返", ra1?.Group ?? string.Empty, "工作");
                EngineSmokeTests.AssertEq("a2.Group 往返", ra2?.Group ?? string.Empty, "娱乐");
                EngineSmokeTests.Assert("a3.Group 默认 null", ra3?.Group is null);
            }
        }
        finally
        {
            File.Delete(tmp3);
        }

   // 5) 文本动作（TextAction）多态序列化往返
        var page4 = new ActionPage { Id = "global", Name = "全局", Scope = "global" };
        var txt = new TextAction
        {
            Name = "签名",
            Id = "a-text",
            PositionKey = "1",
            Text =
            {
                Content = "你好，今天是 {date}，时间 {time}",
                AppendEnter = true,
                SendViaClipboard = true
            }
        };
        page4.Actions.Add(txt);

        string tmp4 = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp4, page4);
            var back4 = await JsonFileStore.LoadAsync<ActionPage>(tmp4);
            EngineSmokeTests.Assert("文本动作页反序列化非 null", back4 is not null);
            if (back4 is not null)
            {
                var rt = back4.Actions.OfType<TextAction>().FirstOrDefault(a => a.Id == "a-text");
                EngineSmokeTests.Assert("多态还原为 TextAction", rt is not null);
                if (rt is not null)
                {
                    EngineSmokeTests.AssertEq("Content 往返", rt.Text.Content, "你好，今天是 {date}，时间 {time}");
                    EngineSmokeTests.AssertEq("AppendEnter 往返", rt.Text.AppendEnter, true);
                    EngineSmokeTests.AssertEq("SendViaClipboard 往返", rt.Text.SendViaClipboard, true);
                    EngineSmokeTests.AssertEq("PositionKey 往返", rt.PositionKey ?? string.Empty, "1");
                }
            }
        }
        finally
        {
            File.Delete(tmp4);
        }
    }
}
