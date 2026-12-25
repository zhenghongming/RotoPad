using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RotoPad.Core.Models;
using RotoPad.Core.Text;

namespace RotoPad.Tests;

/// <summary>
/// 「文本列表」多项列表的纯逻辑测试。
/// 覆盖 TextList / Text 的优先级、预览截断、ActionTraits 展开判定与序列化兼容；
/// 不弹任何窗口，可完全离线运行。
/// </summary>
public static class TextListTests
{
    public static void Run()
    {
        Console.WriteLine("文本列表:");
        TestEffectiveItems();
        TestPreview();
        TestTraits();
        TestSerialization();
    }

   // ---------------- 有效项解析 ----------------

    private static void TestEffectiveItems()
    {
   // 1) 旧配置：只有单条 Text → 视为唯一一项（零迁移）
        var legacy = new SimpleActionDef { Type = SimpleActionType.SendText, Text = "你好" };
        var items = TextListResolver.EffectiveItems(legacy);
        EngineSmokeTests.AssertEq("旧配置：单条 Text 视为 1 项", items.Count, 1);
        EngineSmokeTests.AssertEq("旧配置：文本内容", items[0].Text, "你好");
        EngineSmokeTests.Assert("旧配置：不弹列表", !TextListResolver.NeedsPicker(legacy));

   // 2) 多项列表
        var multi = new SimpleActionDef
        {
            Type = SimpleActionType.SendText,
            TextList = new TextListDef
            {
                Items = new List<TextListItem>
                {
                    new() { Text = "第一条" },
                    new() { Text = "第二条" }
                }
            }
        };
        EngineSmokeTests.AssertEq("列表：2 项", TextListResolver.EffectiveItems(multi).Count, 2);
        EngineSmokeTests.Assert("列表：2 项需要弹列表", TextListResolver.NeedsPicker(multi));

   // 3) 列表优先于 Text（两者都有时以列表为准）
        multi.Text = "旧字段";
        var effective = TextListResolver.EffectiveItems(multi);
        EngineSmokeTests.AssertEq("列表优先：仍为 2 项", effective.Count, 2);
        EngineSmokeTests.AssertEq("列表优先：首项来自列表", effective[0].Text, "第一条");

   // 4) 列表里的空白项被过滤
        var withBlank = new SimpleActionDef
        {
            TextList = new TextListDef
            {
                Items = new List<TextListItem>
                {
                    new() { Text = "a" },
                    new() { Text = "   " },
                    new() { Text = string.Empty },
                    new() { Text = "b" }
                }
            }
        };
        EngineSmokeTests.AssertEq("过滤空白项", TextListResolver.EffectiveItems(withBlank).Count, 2);

   // 5) 列表全空 + Text 有值 → 回退单条
        var fallback = new SimpleActionDef
        {
            Text = "回退",
            TextList = new TextListDef { Items = new List<TextListItem> { new() { Text = "  " } } }
        };
        var fallbackItems = TextListResolver.EffectiveItems(fallback);
        EngineSmokeTests.AssertEq("列表全空时回退 Text", fallbackItems.Count, 1);
        EngineSmokeTests.AssertEq("回退内容", fallbackItems[0].Text, "回退");

   // 6) 全空 → 0 项
        EngineSmokeTests.AssertEq("全空返回 0 项",
            TextListResolver.EffectiveItems(new SimpleActionDef()).Count, 0);
        EngineSmokeTests.AssertEq("null 定义返回 0 项", TextListResolver.EffectiveItems(null).Count, 0);
        EngineSmokeTests.Assert("0 项不需要弹列表",
            !TextListResolver.NeedsPicker(new SimpleActionDef()));
    }

   // ---------------- 预览与详情 ----------------

    private static void TestPreview()
    {
   // 显示名优先
        EngineSmokeTests.AssertEq("预览：显示名优先",
            TextListResolver.Preview(new TextListItem { DisplayName = "  签名  ", Text = "实际文本" }), "签名");

   // 多行文本只取第一行
        EngineSmokeTests.AssertEq("预览：多行只取首行",
            TextListResolver.Preview(new TextListItem { Text = "第一行\r\n第二行" }), "第一行");

   // 以换行开头 → 退化成整段单行
        EngineSmokeTests.AssertEq("预览：以换行开头退化为单行",
            TextListResolver.Preview(new TextListItem { Text = "\n实际内容" }), "实际内容");

   // 超长截断到 60 字符 + 省略号
        string longText = new string('字', TextListResolver.MaxPreviewLength + 10);
        string preview = TextListResolver.Preview(new TextListItem { Text = longText });
        EngineSmokeTests.AssertEq("预览：截断长度", preview.Length, TextListResolver.MaxPreviewLength + 1);
        EngineSmokeTests.Assert("预览：截断加省略号", preview.EndsWith("…", StringComparison.Ordinal));

   // 恰好等于上限不截断
        string exact = new string('a', TextListResolver.MaxPreviewLength);
        EngineSmokeTests.AssertEq("预览：等于上限不截断",
            TextListResolver.PreviewOf(exact), exact);

        EngineSmokeTests.AssertEq("预览：空文本", TextListResolver.PreviewOf(null), string.Empty);

   // 详情：单行只有字数，多行带行数
        EngineSmokeTests.AssertEq("详情：单行", TextListResolver.Detail(new TextListItem { Text = "abc" }), "3 字");
        EngineSmokeTests.AssertEq("详情：多行", TextListResolver.Detail(new TextListItem { Text = "a\nb\nc" }), "5 字 · 3 行");
        EngineSmokeTests.AssertEq("详情：空", TextListResolver.Detail(new TextListItem()), string.Empty);
    }

   // ---------------- 展开判定 ----------------

    private static void TestTraits()
    {
        var single = new SimpleAction
        {
            Simple = new SimpleActionDef { Type = SimpleActionType.SendText, Text = "只有一条" }
        };
        EngineSmokeTests.Assert("特征：单条文本不展开", !ActionTraits.IsExpandable(single));

        var multi = new SimpleAction
        {
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.SendText,
                TextList = new TextListDef
                {
                    Items = new List<TextListItem> { new() { Text = "a" }, new() { Text = "b" } }
                }
            }
        };
        EngineSmokeTests.Assert("特征：多条文本展开", ActionTraits.IsExpandable(multi));

        var folder = new SimpleAction
        {
            Simple = new SimpleActionDef { Type = SimpleActionType.OpenFolderList }
        };
        EngineSmokeTests.Assert("特征：文件（夹）列表仍展开", ActionTraits.IsExpandable(folder));

        var launch = new SimpleAction
        {
            Simple = new SimpleActionDef { Type = SimpleActionType.LaunchApp, Exe = "notepad.exe" }
        };
        EngineSmokeTests.Assert("特征：启动程序不展开", !ActionTraits.IsExpandable(launch));

   // 文本列表载荷放在非 SendText 动作上也不该展开
        var wrongType = new SimpleAction
        {
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.SendKeys,
                TextList = new TextListDef
                {
                    Items = new List<TextListItem> { new() { Text = "a" }, new() { Text = "b" } }
                }
            }
        };
        EngineSmokeTests.Assert("特征：非文本类型不展开", !ActionTraits.IsExpandable(wrongType));

   // 启动器预览里的类型标签（原「发送文本」→「文本列表」，与编辑器下拉一致）
        var textAction = new SimpleAction
        {
            Name = "文本",
            Simple = new SimpleActionDef { Type = SimpleActionType.SendText, Text = "hi" }
        };
        var textPreview = RotoPad.Core.ViewModels.ActionLauncherPreview.Build(textAction)!;
        EngineSmokeTests.AssertEq("标签：SendText 显示为「文本列表」", textPreview.Operation, "文本列表");

        var folderAction = new SimpleAction
        {
            Name = "文件夹",
            Simple = new SimpleActionDef { Type = SimpleActionType.OpenFolderList }
        };
        var folderPreview = RotoPad.Core.ViewModels.ActionLauncherPreview.Build(folderAction)!;
        EngineSmokeTests.AssertEq("标签：OpenFolderList 显示为「文件（夹）列表」", folderPreview.Operation, "文件（夹）列表");
    }

   // ---------------- 序列化兼容 ----------------

    private static void TestSerialization()
    {
        var def = new SimpleActionDef
        {
            Type = SimpleActionType.SendText,
            TextList = new TextListDef
            {
                Items = new List<TextListItem>
                {
                    new() { Text = "第一", DisplayName = "名一" },
                    new() { Text = "第二" }
                }
            }
        };

        string json = JsonSerializer.Serialize(def);
        var back = JsonSerializer.Deserialize<SimpleActionDef>(json)!;
        EngineSmokeTests.AssertEq("序列化：列表项数", back.TextList!.Items.Count, 2);
        EngineSmokeTests.AssertEq("序列化：文本", back.TextList.Items[0].Text, "第一");
        EngineSmokeTests.AssertEq("序列化：显示名", back.TextList.Items[0].DisplayName, "名一");

   // 旧 JSON 没有 TextList 字段 → null，仍按单条 Text 工作（行为不变）
        var legacy = JsonSerializer.Deserialize<SimpleActionDef>(
            "{\"Type\":3,\"Text\":\"旧文本\"}")!;
        EngineSmokeTests.Assert("旧 JSON：TextList 为 null", legacy.TextList is null);
        EngineSmokeTests.AssertEq("旧 JSON：仍解析为 1 项", TextListResolver.EffectiveItems(legacy).Count, 1);

   // 枚举值不受影响（SendText = 5）
        EngineSmokeTests.AssertEq("枚举：SendText 仍为 3", (int)SimpleActionType.SendText, 3);
    }
}
