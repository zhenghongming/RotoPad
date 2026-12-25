using System;
using System.Linq;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 轮盘扩容——内三圈 8+8+8 ↔ 8+16+24（可选内侧第三圈，默认关闭）；
/// 最外扩展圈固定 8 方向不变（运行时不显示）；动作项子动作（最多7项）。
/// </summary>
internal static class RadialMenuCapacityTests
{
    public static void Run()
    {
        Console.WriteLine("轮盘扩容与子动作配置:");

   // 勾选「外圈显示更多动作」（OuterRing16=true）、轮盘风格深海辉光、外层文字布局开
        var cfg = new RadialMenuConfig();
        EngineSmokeTests.AssertEq("默认勾选外圈显示更多动作", cfg.OuterRing16, true);
        EngineSmokeTests.AssertEq("默认外圈数=16", cfg.EffectiveOuterCount, 16);
        EngineSmokeTests.AssertEq("默认扩展圈数固定8", cfg.EffectiveExtensionCount, 8);
        EngineSmokeTests.AssertEq("默认第三圈关闭", cfg.EffectiveThirdCount, 0);
        EngineSmokeTests.AssertEq("默认轮盘风格=深海辉光", cfg.WheelStyle, "deepglow");
        EngineSmokeTests.AssertEq("默认外层文字布局开", cfg.OuterTextLayout, true);

   // 关闭「外圈显示更多动作」：8+8+8；再勾选后 8+16+24；扩展圈始终 8 不被影响
        cfg.ThirdRingEnabled = true;
        cfg.OuterRing16 = false;
        EngineSmokeTests.AssertEq("8+8+8：第三圈数=8", cfg.EffectiveThirdCount, 8);
        EngineSmokeTests.AssertEq("8+8+8：外圈数=8", cfg.EffectiveOuterCount, 8);

        cfg.OuterRing16 = true;
        EngineSmokeTests.AssertEq("8+16+24：外圈数=16", cfg.EffectiveOuterCount, 16);
        EngineSmokeTests.AssertEq("8+16+24：第三圈数=24", cfg.EffectiveThirdCount, 24);
        EngineSmokeTests.AssertEq("外圈16时扩展圈仍固定8", cfg.EffectiveExtensionCount, 8);
        EngineSmokeTests.AssertEq("扩展圈常量=8", RadialMenuConfig.ExtensionCount, 8);

        cfg.Third[23] = "third-last";
        EngineSmokeTests.AssertEq("第三圈映射可读写", cfg.GetRingMap(RadialRing.Third)[23], "third-last");

   // 界面提示「外圈显示更多动作」后的当前布局文字
        EngineSmokeTests.AssertEq("布局文字：未开第三圈/外圈16 → 8+8", RadialMenuConfig.DescribeRingLayout(false, false), "8+8");
        EngineSmokeTests.AssertEq("布局文字：未开第三圈/外圈16勾选 → 8+16", RadialMenuConfig.DescribeRingLayout(true, false), "8+16");
        EngineSmokeTests.AssertEq("布局文字：开第三圈/外圈8 → 8+8+8", RadialMenuConfig.DescribeRingLayout(false, true), "8+8+8");
        EngineSmokeTests.AssertEq("布局文字：开第三圈/外圈16勾选 → 8+16+24", RadialMenuConfig.DescribeRingLayout(true, true), "8+16+24");

   // 子动作：去空、去重、截断到 7 项；键按圈层+索引隔离
        int saved = cfg.SetSubActionIds(RadialRing.Inner, 0,
            new[] { "a", "b", "a", " ", "c", "d", "e", "f", "g", "h" });
        EngineSmokeTests.AssertEq("子动作最多保存7项", saved, RadialMenuConfig.MaxSubActions);
        EngineSmokeTests.AssertEq("子动作去重后第2项", cfg.GetSubActionIds(RadialRing.Inner, 0)[1], "b");
        EngineSmokeTests.AssertEq("子动作截断后第7项", cfg.GetSubActionIds(RadialRing.Inner, 0)[6], "g");
        EngineSmokeTests.AssertEq("不同槽位子动作互不影响", cfg.GetSubActionIds(RadialRing.Outer, 0).Count, 0);
        EngineSmokeTests.AssertEq("同索引不同圈层互不影响", cfg.GetSubActionIds(RadialRing.Third, 0).Count, 0);

   // 清空后移除键
        cfg.SetSubActionIds(RadialRing.Inner, 0, Array.Empty<string>());
        EngineSmokeTests.Assert("子动作清空后移除键", !cfg.SubActions.ContainsKey(RadialMenuConfig.SlotKey(RadialRing.Inner, 0)));

   // 子动作选择去重校验：同槽位自身不冲突，跨槽位重复返回已占用槽位索引
        var slots = new string?[] { "a", "b", null, "c" };
        EngineSmokeTests.AssertEq("重复检测：其它槽位已存在返回其索引", RadialMenuConfig.FindDuplicateSubActionSlot(slots, 2, "b"), 1);
        EngineSmokeTests.AssertEq("重复检测：多槽位重复返回首匹配索引", RadialMenuConfig.FindDuplicateSubActionSlot(new string?[] { "a", "b", "a" }, 1, "a"), 0);
        EngineSmokeTests.AssertEq("重复检测：同槽位重新选择自身不冲突", RadialMenuConfig.FindDuplicateSubActionSlot(slots, 1, "b"), -1);
        EngineSmokeTests.AssertEq("重复检测：全新动作不冲突", RadialMenuConfig.FindDuplicateSubActionSlot(slots, 2, "d"), -1);
        EngineSmokeTests.AssertEq("重复检测：空值不冲突", RadialMenuConfig.FindDuplicateSubActionSlot(slots, 2, null), -1);

   // 删除动作时：第三圈槽位与子动作引用一并清理；扩展圈独立保留
        var app = new AppConfig();
        app.Radial.Third[3] = "doomed";
        app.Radial.Third[4] = "keep";
        app.Radial.Extension[0] = "ext-keep";
        app.Radial.SetSubActionIds(RadialRing.Inner, 2, new[] { "keep", "doomed", "keep2" });
        app.Radial.SetSubActionIds(RadialRing.Outer, 2, new[] { "doomed" });
        var res = ActionReferenceCleaner.Purge(app, new SimpleAction { Id = "doomed", Name = "将被删除" });

        EngineSmokeTests.Assert("第三圈引用已清", !app.Radial.Third.ContainsKey(3) && app.Radial.Third[4] == "keep");
        EngineSmokeTests.Assert("扩展圈不受影响", app.Radial.Extension[0] == "ext-keep");
        EngineSmokeTests.Assert("子动作引用已清",
            app.Radial.GetSubActionIds(RadialRing.Inner, 2).SequenceEqual(new[] { "keep", "keep2" }));
        EngineSmokeTests.Assert("子动作清空后键移除", !app.Radial.SubActions.ContainsKey(RadialMenuConfig.SlotKey(RadialRing.Outer, 2)));
        EngineSmokeTests.Assert("清理结果记录第三圈与子动作",
            res.RadialSlots.Any(s => s.Contains("第三圈[3]")) && res.RadialSlots.Any(s => s.Contains("子动作")),
            string.Join(" | ", res.RadialSlots));
    }
}
