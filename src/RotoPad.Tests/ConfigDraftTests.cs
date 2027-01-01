using System.Collections.Generic;
using System.Linq;
using RotoPad.App.ViewModels;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 分组管理窗口「工作副本」提交/取消所依赖的配置深拷贝测试：
/// Clone 与原对象完全隔离（改副本不影响运行配置）；CopyFrom 一次性把草稿字段写回运行配置，
/// 且写入的是独立集合（之后再改草稿不会反向污染运行配置）。
/// </summary>
public static class ConfigDraftTests
{
    public static void Run()
    {
        System.Console.WriteLine("分组管理: 轮盘/手势草稿拷贝与提交");
        TestDefaultOptionValues();
        TestRadialCloneIsolation();
        TestRadialCopyFromCommit();
        TestGestureCloneAndCommit();
        TestUpdateVersionComparison();
        TestAutoCheckThrottle();
        TestDraftReferenceCleanerIsolation();
        TestSetGroupShownNotifiesPageChanged();
        TestSha256ChecksumParsing();
    }

    private static void TestAutoCheckThrottle()
    {
        var now = new System.DateTimeOffset(2026, 12, 29, 0, 0, 0, System.TimeSpan.Zero);
        EngineSmokeTests.Assert("自动检查节流：从未检查过 → 需要检查", UpdateCheckPolicy.IsAutoCheckDue(null, now));
        EngineSmokeTests.Assert("自动检查节流：23 小时 59 分前检查过 → 跳过",
            !UpdateCheckPolicy.IsAutoCheckDue(now.AddHours(-23).AddMinutes(-59), now));
        EngineSmokeTests.Assert("自动检查节流：刚好 24 小时前 → 检查",
            UpdateCheckPolicy.IsAutoCheckDue(now.AddHours(-24), now));
        EngineSmokeTests.Assert("自动检查节流：超过 24 小时 → 检查",
            UpdateCheckPolicy.IsAutoCheckDue(now.AddHours(-25), now));
        EngineSmokeTests.Assert("自动检查节流：上次时间在时钟回拨后比当前晚 → 允许检查",
            UpdateCheckPolicy.IsAutoCheckDue(now.AddHours(2), now));
    }

    private static void TestUpdateVersionComparison()
    {
        EngineSmokeTests.Assert("版本：v 前缀与同版本不算更新", !UpdateVersion.IsNewer("0.1.0", "v0.1.0"));
        EngineSmokeTests.Assert("版本：旧版不算更新", !UpdateVersion.IsNewer("0.2.0", "v0.1.9"));
        EngineSmokeTests.Assert("版本：主版本更高算更新", UpdateVersion.IsNewer("0.1.0", "v1.0.0"));
        EngineSmokeTests.Assert("版本：次版本更高算更新", UpdateVersion.IsNewer("0.1.0", "v0.2.0"));
        EngineSmokeTests.Assert("版本：修订号更高算更新", UpdateVersion.IsNewer("0.1.0", "v0.1.1"));
        EngineSmokeTests.Assert("版本：当前带预发布后缀时正式版更新", UpdateVersion.IsNewer("0.2.0-beta.1", "v0.2.0"));
        EngineSmokeTests.Assert("版本：同核心预发布候选不覆盖正式版", !UpdateVersion.IsNewer("0.2.0", "v0.2.0-beta.1"));
        EngineSmokeTests.Assert("版本：核心更高时预发布也更新", UpdateVersion.IsNewer("0.1.0", "v0.2.0-beta.1"));
        EngineSmokeTests.Assert("版本：非法版本不误报", !UpdateVersion.IsNewer("0.1.0", "not-a-version"));
        EngineSmokeTests.AssertEq("版本：规整显示", UpdateVersion.Normalize("v0.2.0+abc123"), "0.2.0");
        EngineSmokeTests.AssertEq("版本：规整显示保留预发布后缀（与 BuildStamp.Version 一致）",
            UpdateVersion.Normalize("0.2.0-beta.1+abc123"), "0.2.0-beta.1");
        EngineSmokeTests.Assert("版本：BuildStamp 同规则规整后 beta 能检测到正式版更新",
            UpdateVersion.IsNewer(UpdateVersion.Normalize("0.2.0-beta.1+abc123"), "0.2.0"));
        EngineSmokeTests.Assert("版本：四段版本可解析", UpdateVersion.TryParse("0.1.0.5", out var v4, out _) && v4.Revision == 5);
        EngineSmokeTests.Assert("版本：空值拒绝", !UpdateVersion.TryParse("", out _, out _));
    }

    private static void TestDefaultOptionValues()
    {
        var app = new AppConfig();
        EngineSmokeTests.Assert("常规配置默认：单击 Ctrl 激活面板不勾选", !app.CtrlActivatePanel);
        EngineSmokeTests.Assert("轮盘配置默认：有图标时隐藏文字不勾选", !app.Radial.HideLabelIfIcon);

        // 旧 config.json 缺少这两个字段时按新默认（关）取值；显式 true 仍被尊重
        var legacy = System.Text.Json.JsonSerializer.Deserialize<AppConfig>("{\"Radial\":{\"RingSize\":480}}")!;
        EngineSmokeTests.Assert("旧 JSON 缺字段默认不勾选（Ctrl 激活面板 / 有图标隐藏文字）",
            !legacy.CtrlActivatePanel && !legacy.Radial.HideLabelIfIcon);
        var explicitOn = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(
            "{\"CtrlActivatePanel\":true,\"Radial\":{\"HideLabelIfIcon\":true}}")!;
        EngineSmokeTests.Assert("显式开启 Ctrl 激活面板 / 有图标隐藏文字的配置仍被尊重",
            explicitOn.CtrlActivatePanel && explicitOn.Radial.HideLabelIfIcon);
    }

    private static void TestRadialCloneIsolation()
    {
        var live = new RadialMenuConfig
        {
            TriggerButton = RadialTriggerButton.Right,
            RingSize = 480,
            TimeoutMs = 20000,
            OuterRing16 = true,
            ThirdRingEnabled = false,
            HideLabelIfIcon = true,
            ConstrainToScreen = true,
            AutoMovePointer = true,
            WheelStyle = "deepglow",
            OuterTextLayout = true,
            PanelOpacity = 0.92,
            Wheel3DStyle = Radial3DStyle.MachinedDeck,
            HoloParallaxTilt = false,
        };
        live.Inner[0] = "a1";
        live.Outer[1] = "a2";
        live.Third[2] = "a3";
        live.Extension[3] = "a4";
        live.SubActions[RadialMenuConfig.SlotKey(RadialRing.Inner, 0)] = new List<string> { "s1", "s2" };

        var draft = live.Clone();

        // 改草稿的标量、槽位、子动作列表与字典结构，都不应影响运行配置
        draft.TriggerButton = RadialTriggerButton.Middle;
        draft.RingSize = 640;
        draft.ThirdRingEnabled = true;
        draft.WheelStyle = "neon";
        draft.Inner[0] = "changed";
        draft.Outer[7] = "new";
        draft.SubActions[RadialMenuConfig.SlotKey(RadialRing.Inner, 0)].Add("s3");
        draft.SubActions.Clear();
        draft.Inner.Clear();

        EngineSmokeTests.AssertEq("克隆隔离：触发键", live.TriggerButton, RadialTriggerButton.Right);
        EngineSmokeTests.AssertEq("克隆隔离：尺寸", live.RingSize, 480);
        EngineSmokeTests.Assert("克隆隔离：第三圈开关", !live.ThirdRingEnabled);
        EngineSmokeTests.AssertEq("克隆隔离：风格", live.WheelStyle, "deepglow");
        EngineSmokeTests.AssertEq("克隆隔离：内圈槽位", live.Inner[0], "a1");
        EngineSmokeTests.Assert("克隆隔离：草稿新增槽位不进入运行配置", !live.Outer.ContainsKey(7));
        var liveSubs = live.GetSubActionIds(RadialRing.Inner, 0);
        EngineSmokeTests.AssertEq("克隆隔离：子动作数量", liveSubs.Count, 2);
        EngineSmokeTests.AssertEq("克隆隔离：子动作内容", string.Join(",", liveSubs), "s1,s2");
    }

    private static void TestRadialCopyFromCommit()
    {
        var live = new RadialMenuConfig();
        live.Inner[0] = "old";
        live.SubActions[RadialMenuConfig.SlotKey(RadialRing.Inner, 0)] = new List<string> { "oldSub" };

        var draft = live.Clone();
        draft.TriggerButton = RadialTriggerButton.X1;
        draft.RingSize = 520;
        draft.TimeoutMs = 9000;
        draft.OuterRing16 = false;
        draft.ThirdRingEnabled = true;
        draft.HideLabelIfIcon = false;
        draft.ConstrainToScreen = false;
        draft.AutoMovePointer = false;
        draft.WheelStyle = "frost";
        draft.OuterTextLayout = false;
        draft.PanelOpacity = 0.8;
        draft.Wheel3DStyle = Radial3DStyle.TiltedHolo;
        draft.HoloParallaxTilt = true;
        draft.Inner[2] = "a2";
        draft.Inner.Remove(0);
        draft.Outer[3] = "a3";
        draft.Third[4] = "a4";
        draft.Extension[5] = "a5";
        draft.SubActions.Clear();
        draft.SubActions[RadialMenuConfig.SlotKey(RadialRing.Outer, 3)] = new List<string> { "x1", "x2" };

        live.CopyFrom(draft);

        EngineSmokeTests.AssertEq("提交：触发键", live.TriggerButton, RadialTriggerButton.X1);
        EngineSmokeTests.AssertEq("提交：尺寸", live.RingSize, 520);
        EngineSmokeTests.AssertEq("提交：超时", live.TimeoutMs, 9000);
        EngineSmokeTests.Assert("提交：外圈16关", !live.OuterRing16);
        EngineSmokeTests.Assert("提交：第三圈开", live.ThirdRingEnabled);
        EngineSmokeTests.Assert("提交：隐藏图标文字选项", !live.HideLabelIfIcon);
        EngineSmokeTests.Assert("提交：限定屏幕选项", !live.ConstrainToScreen);
        EngineSmokeTests.Assert("提交：自动移指针选项", !live.AutoMovePointer);
        EngineSmokeTests.AssertEq("提交：轮盘风格", live.WheelStyle, "frost");
        EngineSmokeTests.Assert("提交：文字布局", !live.OuterTextLayout);
        EngineSmokeTests.AssertEq("提交：透明度", live.PanelOpacity, 0.8);
        EngineSmokeTests.AssertEq("提交：3D 样式", live.Wheel3DStyle, Radial3DStyle.TiltedHolo);
        EngineSmokeTests.Assert("提交：视差微倾", live.HoloParallaxTilt);
        EngineSmokeTests.Assert("提交：旧槽位被移除", !live.Inner.ContainsKey(0));
        EngineSmokeTests.AssertEq("提交：新内圈槽位", live.Inner[2], "a2");
        EngineSmokeTests.AssertEq("提交：外圈槽位", live.Outer[3], "a3");
        EngineSmokeTests.AssertEq("提交：第三圈槽位", live.Third[4], "a4");
        EngineSmokeTests.AssertEq("提交：扩展圈槽位", live.Extension[5], "a5");
        var subs = live.GetSubActionIds(RadialRing.Outer, 3);
        EngineSmokeTests.AssertEq("提交：子动作顺序", string.Join(",", subs), "x1,x2");

        // 提交后再改草稿不应反向污染运行配置（提交写入独立集合）
        draft.Inner[2] = "mutated";
        draft.SubActions[RadialMenuConfig.SlotKey(RadialRing.Outer, 3)].Add("x3");
        EngineSmokeTests.AssertEq("提交后草稿隔离：槽位", live.Inner[2], "a2");
        EngineSmokeTests.AssertEq("提交后草稿隔离：子动作数量", live.GetSubActionIds(RadialRing.Outer, 3).Count, 2);
    }

    private static void TestGestureCloneAndCommit()
    {
        var live = new MouseGestureConfig
        {
            Enabled = false,
            TriggerButton = GestureTriggerButton.X1,
            ToleranceDeg = 30,
            MinMovement = 14,
        };
        live.Gestures["U"] = "g1";

        var draft = live.Clone();
        draft.Enabled = true;
        draft.TriggerButton = GestureTriggerButton.Right;
        draft.ToleranceDeg = 20;
        draft.MinMovement = 10;
        draft.Gestures["U"] = "g2";
        draft.Gestures["D"] = "g3";

        // 草稿修改不影响运行配置（取消即丢弃）
        EngineSmokeTests.Assert("手势克隆隔离：启用", !live.Enabled);
        EngineSmokeTests.AssertEq("手势克隆隔离：触发键", live.TriggerButton, GestureTriggerButton.X1);
        EngineSmokeTests.AssertEq("手势克隆隔离：容差", live.ToleranceDeg, 30);
        EngineSmokeTests.AssertEq("手势克隆隔离：最小移动", live.MinMovement, 14);
        EngineSmokeTests.AssertEq("手势克隆隔离：绑定", live.Gestures["U"], "g1");
        EngineSmokeTests.Assert("手势克隆隔离：新增绑定不进入运行配置", !live.Gestures.ContainsKey("D"));

        // 提交后草稿改动不影响运行配置
        live.CopyFrom(draft);
        draft.Gestures["L"] = "g4";
        draft.Gestures.Clear();
        EngineSmokeTests.Assert("手势提交：启用", live.Enabled);
        EngineSmokeTests.AssertEq("手势提交：触发键", live.TriggerButton, GestureTriggerButton.Right);
        EngineSmokeTests.AssertEq("手势提交：容差", live.ToleranceDeg, 20);
        EngineSmokeTests.AssertEq("手势提交：最小移动", live.MinMovement, 10);
        EngineSmokeTests.AssertEq("手势提交：改绑后的值", live.Gestures["U"], "g2");
        EngineSmokeTests.AssertEq("手势提交：新增绑定", live.Gestures["D"], "g3");
        EngineSmokeTests.Assert("手势提交后草稿隔离", !live.Gestures.ContainsKey("L"));
    }

    private static void TestDraftReferenceCleanerIsolation()
    {
        AppConfig MakeCfg()
        {
            var c = new AppConfig();
            c.Radial.Inner[0] = "del-id";
            c.Radial.Outer[1] = "keep-id";
            c.Radial.Outer[2] = "keep-other";
            c.Radial.SetSubActionIds(RadialRing.Outer, 2, new[] { "del-id", "keep-sub" });
            c.MouseGestures.Gestures["U"] = "del-id";
            c.MouseGestures.Gestures["R"] = "keep-g";
            c.FloatingButtons.Items.Add(new FloatingButtonItem { ActionId = "del-id" });
            c.FloatingButtons.Items.Add(new FloatingButtonItem { ActionId = "keep-id" });
            return c;
        }
        var victim = new SimpleAction { Id = "del-id", Name = "待删除" };
        var ids = new[] { "del-id" };

        // 1) 取消路径：动作页删除即时生效，运行配置与草稿中的轮盘/手势引用都必须立即清理；
        //    取消只丢弃其它草稿改动，不能让已删动作的 Id 继续悬空。
        var cfgCancel = MakeCfg();
        var draftRC = cfgCancel.Radial.Clone();
        var draftGC = cfgCancel.MouseGestures.Clone();
        ActionReferenceCleaner.Purge(cfgCancel, new ActionBase[] { victim });
        EngineSmokeTests.Assert("删除动作后运行中轮盘槽位立即清理", !cfgCancel.Radial.Inner.ContainsKey(0));
        EngineSmokeTests.Assert("删除动作后运行中手势绑定立即清空", cfgCancel.MouseGestures.Gestures["U"] is null);
        EngineSmokeTests.Assert("删除动作后悬浮按钮引用立即清理", cfgCancel.FloatingButtons.Items.Count == 1);
        ActionReferenceCleaner.PurgeRadial(draftRC, ids);
        ActionReferenceCleaner.PurgeGestures(draftGC, ids);
        // 取消：不写回其它草稿改动；运行配置已不含已删动作的引用
        EngineSmokeTests.Assert("取消后运行配置仍不含已删动作的轮盘/手势引用",
            !cfgCancel.Radial.Inner.ContainsKey(0) && cfgCancel.MouseGestures.Gestures["U"] is null);
        EngineSmokeTests.Assert("取消后无关轮盘槽位/手势保留",
            cfgCancel.Radial.Outer[1] == "keep-id" && cfgCancel.MouseGestures.Gestures["R"] == "keep-g");
        EngineSmokeTests.Assert("取消后可清理旧版本遗留的悬空引用（草稿同步清理）",
            !draftRC.Inner.ContainsKey(0) && draftGC.Gestures["U"] is null);

        // 2) 保存路径：草稿清理后 CopyFrom 提交，已删动作引用不会复活，无关绑定完好
        var cfgSave = MakeCfg();
        var draftR = cfgSave.Radial.Clone();
        var draftG = cfgSave.MouseGestures.Clone();
        ActionReferenceCleaner.Purge(cfgSave, new ActionBase[] { victim });
        ActionReferenceCleaner.PurgeRadial(draftR, ids);
        ActionReferenceCleaner.PurgeGestures(draftG, ids);
        cfgSave.Radial.CopyFrom(draftR);
        cfgSave.MouseGestures.CopyFrom(draftG);
        EngineSmokeTests.Assert("草稿提交后已删动作的内圈槽位不再复活", !cfgSave.Radial.Inner.ContainsKey(0));
        EngineSmokeTests.Assert("草稿提交后已删动作的子动作被移除且保留同槽其它子动作",
            cfgSave.Radial.GetSubActionIds(RadialRing.Outer, 2).SequenceEqual(new[] { "keep-sub" }));
        EngineSmokeTests.Assert("草稿提交后已删动作的手势被清空且保留无关手势",
            cfgSave.MouseGestures.Gestures["U"] is null && cfgSave.MouseGestures.Gestures["R"] == "keep-g");
        EngineSmokeTests.Assert("草稿提交后无关轮盘槽位保持", cfgSave.Radial.Outer[1] == "keep-id");
    }

    private static void TestSetGroupShownNotifiesPageChanged()
    {
        var page = new ActionPage();
        page.Groups.Add("工作");
        var vm = new GroupManageViewModel(page, new AppConfig());
        int count = 0;
        vm.PageChanged += (_, _) => count++;
        vm.SetGroupShown("工作", false);
        EngineSmokeTests.Assert("切换分组显影触发 PageChanged 供钉住面板实时同步", count == 1 && page.IsGroupHidden("工作"));
        EngineSmokeTests.Assert("隐藏后分组模型 IsShown 同步为 false", vm.GroupPages.First(g => g.GroupName == "工作").IsShown == false);
        vm.SetGroupShown(null, false);
        EngineSmokeTests.Assert("默认分组不可隐藏且不触发无效通知", count == 1 && !page.IsGroupHidden("默认"));
    }

    private static void TestSha256ChecksumParsing()
    {
        string h1 = new string('a', 64);
        string h2 = new string('B', 64);
        string upper1 = h1.ToUpperInvariant();

        EngineSmokeTests.Assert("SHA256：sha256sum 两空格格式",
            Sha256ChecksumParser.TryParseExpectedHash($"{h2}  other.zip\n{h1}  RotoPad.zip\n", "RotoPad.zip", out var e1) && e1 == upper1);
        EngineSmokeTests.Assert("SHA256：sha256sum 星号二进制标记与路径",
            Sha256ChecksumParser.TryParseExpectedHash($"{h1} *./dist/RotoPad.zip\n", "RotoPad.zip", out var e2) && e2 == upper1);
        EngineSmokeTests.Assert("SHA256：PowerShell Get-FileHash 表格行格式",
            Sha256ChecksumParser.TryParseExpectedHash($"Algorithm  Hash                             Path\nSHA256      {h1.ToLowerInvariant()}  D:\\dist\\RotoPad.zip\n", "RotoPad.zip", out var e3) && e3 == upper1);
        EngineSmokeTests.Assert("SHA256：PowerShell Format-List 多行块格式",
            Sha256ChecksumParser.TryParseExpectedHash($"Algorithm : SHA256\nHash      : {h2}\nPath      : D:\\other.zip\n\nAlgorithm : SHA256\nHash      : {h1}\nPath      : D:\\dist\\RotoPad.zip\n", "RotoPad.zip", out var e4) && e4 == upper1);
        EngineSmokeTests.Assert("SHA256：单个裸哈希小文件",
            Sha256ChecksumParser.TryParseExpectedHash(h1.ToLowerInvariant() + "\n", "RotoPad.zip", out var e5) && e5 == upper1);
        EngineSmokeTests.Assert("SHA256：只有内部文件条目时拒绝冒充 zip 校验值",
            !Sha256ChecksumParser.TryParseExpectedHash($"{h1}  RotoPad.exe\n", "RotoPad.zip", out _));
        EngineSmokeTests.Assert("SHA256：只有其它 zip 条目时不走裸哈希兜底",
            !Sha256ChecksumParser.TryParseExpectedHash($"{h1}  other.zip\n", "RotoPad.zip", out _));
        EngineSmokeTests.Assert("SHA256：空内容或空文件名拒绝",
            !Sha256ChecksumParser.TryParseExpectedHash("", "RotoPad.zip", out _) && !Sha256ChecksumParser.IsValidHex64("1234"));
    }
}
