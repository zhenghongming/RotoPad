using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using RotoPad.App.Views;
using RotoPad.Core.Models;
using Point = System.Windows.Point;

namespace RotoPad.Tests;

/// <summary>
/// 3D 轮盘视觉优化回归：
/// 4 个新开关默认值与旧 JSON 兼容、Clone/CopyFrom 拷贝、子键簇外扩锚点几何、
/// 以及窗口级（STA）三种 3D 风格的空槽浅槽态恢复、密圈精简小字、盘下立体全名铭牌、
/// 常态 LED 收敛、子菜单外扩与非父扇区聚焦压暗/恢复，以及中心指示连线保留。
/// </summary>
public static class Radial3DVisualTests
{
    public static void Run()
    {
        Console.WriteLine("3D 轮盘视觉优化 (Radial3DVisualTests):");

        TestConfigDefaultsAndCopy();
        TestSubAnchorGeometry();
        RunOnSta("三种 3D 风格渲染与交互", TestAllThreeStylesWindow);
    }

    private static void TestConfigDefaultsAndCopy()
    {
        var cfg = new RadialMenuConfig();
        EngineSmokeTests.Assert("3D 视觉优化：空槽默认开启，盘下立体全名铭牌默认不勾选",
            cfg.CleanEmpty3D && !cfg.FullName3DPill);

        // 旧配置含已移除的 FocusSubMenu3D / CleanLed3D 字段 → 忽略未知键并按当前新默认取值
        var missing = JsonSerializer.Deserialize<RadialMenuConfig>(
            "{\"RingSize\":480,\"FocusSubMenu3D\":true,\"CleanLed3D\":false}")!;
        EngineSmokeTests.Assert("旧 config.json 缺字段/含已移除字段（FocusSubMenu3D/CleanLed3D）仍正常兼容",
            missing.CleanEmpty3D && !missing.FullName3DPill);

        var explicitPill = JsonSerializer.Deserialize<RadialMenuConfig>("{\"FullName3DPill\":true}")!;
        EngineSmokeTests.Assert("显式开启 FullName3DPill 的配置仍被尊重", explicitPill.FullName3DPill);

        var src = new RadialMenuConfig
        {
            CleanEmpty3D = false,
            FullName3DPill = false
        };
        var clone = src.Clone();
        EngineSmokeTests.Assert("Clone 拷贝 2 个 3D 视觉字段",
            !clone.CleanEmpty3D && !clone.FullName3DPill);

        var live = new RadialMenuConfig();
        live.CopyFrom(clone);
        EngineSmokeTests.Assert("CopyFrom 提交 2 个 3D 视觉字段",
            !live.CleanEmpty3D && !live.FullName3DPill);

        string json = JsonSerializer.Serialize(src);
        var rt = JsonSerializer.Deserialize<RadialMenuConfig>(json)!;
        EngineSmokeTests.Assert("显式 false 序列化往返不丢（不被默认值覆盖）",
            !rt.CleanEmpty3D && !rt.FullName3DPill);
    }

    private static void TestSubAnchorGeometry()
    {
        var wc = new Point(412, 412);
        var pc = new Point(412, 240); // 正上方父键（外法线朝正上 (0,-1)）
        var a = RadialMenuWindow.Compute3DSubAnchor(pc, wc, 480, Radial3DStyle.MachinedDeck);
        EngineSmokeTests.Assert("机械盘子簇沿正上外法线外移 0.14*480",
            Math.Abs(a.X - pc.X) < 0.001 && Math.Abs((pc.Y - a.Y) - 480 * 0.14) < 0.01,
            $"a=({a.X:F1},{a.Y:F1}), pc=({pc.X:F1},{pc.Y:F1})");

        var holo = RadialMenuWindow.Compute3DSubAnchor(pc, wc, 480, Radial3DStyle.TiltedHolo);
        EngineSmokeTests.Assert("全息子簇外移 0.10*480",
            Math.Abs((pc.Y - holo.Y) - 480 * 0.10) < 0.01);

        // 子簇外移后，父槽位中心仍必须落在子菜单保持半径内（不允许出现鼠标经过空白即掉出子菜单的死区）
        double subOuterR = Math.Max(480 * 0.15, 66) + Math.Max(480 * 0.10, 46) * 0.72;
        double shift = Distance(a, pc);
        EngineSmokeTests.Assert("外移量小于子菜单保持半径（无保持死区）", shift < subOuterR,
            $"shift={shift:F1}, holdR={subOuterR:F1}");
    }

    private static void TestAllThreeStylesWindow()
    {
        foreach (var style in new[] { Radial3DStyle.MachinedDeck, Radial3DStyle.TactileHardware, Radial3DStyle.TiltedHolo })
        {
            TestStyleStyleWindow(style, optimized: true);
            TestStyleStyleWindow(style, optimized: false);
            TestDefaultFullNameTip(style);
        }
    }

    /// <summary>当前默认组合（HideLabelIfIcon=false、FullName3DPill=false）：16 格密圈自动省略小字，悬停弹光标旁完整名称浮签。</summary>
    private static void TestDefaultFullNameTip(Radial3DStyle style)
    {
        string tag = $"{style}/default";
        var cfg = new RadialMenuConfig
        {
            Wheel3DStyle = style,
            RingSize = 480,
            OuterRing16 = true,
            HideLabelIfIcon = false,
            FullName3DPill = false,
            WheelAnimationsEnabled = false,
            CleanEmpty3D = true
        };
        var slots = new List<RadialSlotData>
        {
            new() { Ring = RadialRing.Inner, Index = 0, Action = MakeAction("内圈动作", icon: "builtin:folder") },
            new() { Ring = RadialRing.Inner, Index = 1, Action = MakeAction("非常非常长的内圈动作名称测试", icon: "builtin:folder") },
            new() { Ring = RadialRing.Outer, Index = 0, Action = MakeAction("外圈十六格长名称动作", icon: "builtin:folder") },
            new() { Ring = RadialRing.Outer, Index = 10, Action = MakeAction("浏览器", icon: "builtin:web") }
        };
        var win = new RadialMenuWindow();
        try
        {
            win.SetRings(slots, cfg, showLabels: true, gestureControlled: false);
            var ctx = win.Context3DForTest;
            EngineSmokeTests.Assert($"[{tag}] 3D 上下文已构建", ctx is not null);
            if (ctx is null) return;

            // 默认（FullName3DPill=false）保留外层密圈文字；密圈长名称悬停用光标旁浮签补全
            EngineSmokeTests.Assert($"[{tag}] 默认保留 16 格外圈密圈文字、稀疏内圈保留文字",
                HasLabelText(ctx.Sectors[(RadialRing.Outer, 0)])
                && HasLabelText(ctx.Sectors[(RadialRing.Inner, 0)]));

            // 密圈长名称（盘面被省略号截断）悬停：即使 FullName3DPill=false，也用光标旁轻量浮签显示完整名称
            var longOuterAction = slots[2].Action!;
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Outer, 0));
            EngineSmokeTests.Assert($"[{tag}] 密圈长名称截断时悬停弹出光标旁完整名称浮签（非中心 hub）",
                win.CursorTipVisibleForTest && win.CursorTipTextForTest == longOuterAction.Name
                && !win.IsHubHintVisibleForTest,
                $"tip={win.CursorTipVisibleForTest}, text={win.CursorTipTextForTest}, hub={win.IsHubHintVisibleForTest}");

            // 密圈短名称（盘面可完整显示）：不重复弹浮签
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Outer, 10));
            EngineSmokeTests.Assert($"[{tag}] 密圈短名称可完整显示时不重复弹浮签",
                !win.CursorTipVisibleForTest && !win.IsHubHintVisibleForTest);

            // 稀疏圈长名称（会被盘面省略号截断）：悬停同样弹完整名称浮签
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 1));
            EngineSmokeTests.Assert($"[{tag}] 稀疏圈长名称截断时悬停弹出完整名称浮签",
                win.CursorTipVisibleForTest && win.CursorTipTextForTest == "非常非常长的内圈动作名称测试",
                $"tip={win.CursorTipVisibleForTest}, text={win.CursorTipTextForTest}");

            // 稀疏圈短名称（盘面已完整显示）：不重复弹浮签
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 0));
            EngineSmokeTests.Assert($"[{tag}] 稀疏圈短名称不重复弹出浮签",
                !win.CursorTipVisibleForTest && !win.IsHubHintVisibleForTest);
        }
        finally
        {
            win.Close();
        }
    }

    private static void TestStyleStyleWindow(Radial3DStyle style, bool optimized)
    {
        string tag = $"{style}/opt={optimized}";
        var cfg = new RadialMenuConfig
        {
            Wheel3DStyle = style,
            RingSize = 480,
            HideLabelIfIcon = !optimized, // 对照组保持旧默认 true，精确验证旧版中心小框回退规则
            WheelAnimationsEnabled = false,
            CleanEmpty3D = optimized,
            FullName3DPill = optimized
        };

        var slots = new List<RadialSlotData>();
        for (int i = 0; i < 6; i++)
            slots.Add(new RadialSlotData { Ring = RadialRing.Inner, Index = i, Action = MakeAction($"内圈动作{i}", icon: i % 2 == 0 ? "builtin:folder" : null) });
        var subParentAction = MakeAction("长名称父动作示例程序", icon: "builtin:folder");
        var subActs = new List<ActionBase>();
        for (int k = 1; k <= 3; k++)
            subActs.Add(MakeAction($"子动作{k}号", icon: k == 2 ? null : "builtin:folder"));
        slots.Add(new RadialSlotData { Ring = RadialRing.Outer, Index = 0, Action = subParentAction, SubActions = subActs });
        slots.Add(new RadialSlotData { Ring = RadialRing.Outer, Index = 1, Action = MakeAction("纯文字截图工具", icon: null) });
        slots.Add(new RadialSlotData { Ring = RadialRing.Outer, Index = 10, Action = MakeAction("浏览器", icon: "builtin:web") });

        var win = new RadialMenuWindow();
        win.SetRings(slots, cfg, showLabels: true, gestureControlled: false);
        var ctx = win.Context3DForTest;
        EngineSmokeTests.Assert($"[{tag}] 3D 上下文已构建", ctx is not null && ctx.Style == style);
        if (ctx is null) return;

        // 1) 空槽浅槽与动作键差异（Outer 3 为确定空槽，Outer 10 为确定有动作）
        var emptyVis = ctx.Sectors[(RadialRing.Outer, 3)];
        var occVis = ctx.Sectors[(RadialRing.Outer, 10)];
        if (style == Radial3DStyle.MachinedDeck)
        {
            if (optimized)
            {
                EngineSmokeTests.Assert($"[{tag}] 机械盘空槽去斜角高光/裙边/阴影",
                    emptyVis.BevelFace is { Visibility: Visibility.Collapsed }
                    && emptyVis.WallFace is { Visibility: Visibility.Collapsed }
                    && emptyVis.TopFace.Effect is null
                    && emptyVis.TopFace.StrokeThickness < occVis.TopFace.StrokeThickness);
                EngineSmokeTests.Assert($"[{tag}] 动作槽保留斜角高光与裙边",
                    occVis.BevelFace is { Visibility: Visibility.Visible }
                    && occVis.WallFace is { Visibility: Visibility.Visible });

                // 空槽经过悬停再恢复 Normal 后仍回到浅槽（不会弹回满格键块）
                Radial3DWheelRenderer.ApplySectorState(ctx, RadialRing.Outer, 3, Sector3DState.Hovered, animate: false);
                bool litOnHover = emptyVis.BevelFace?.Visibility == Visibility.Visible;
                Radial3DWheelRenderer.ApplySectorState(ctx, RadialRing.Outer, 3, Sector3DState.Normal, animate: false);
                EngineSmokeTests.Assert($"[{tag}] 空槽预览悬停可点亮、移出回浅槽",
                    litOnHover && emptyVis.BevelFace?.Visibility == Visibility.Collapsed);
            }
            else
            {
                EngineSmokeTests.Assert($"[{tag}] 关闭空槽浅槽后恢复旧版斜角高光与裙边",
                    emptyVis.BevelFace is { Visibility: Visibility.Visible }
                    && emptyVis.WallFace is { Visibility: Visibility.Visible });
            }
        }
        else if (style == Radial3DStyle.TactileHardware)
        {
            if (optimized)
            {
                EngineSmokeTests.Assert($"[{tag}] 实体键帽空槽无键裙/无投影/无灯珠且用凹槽几何",
                    emptyVis.WallFace is { Visibility: Visibility.Collapsed }
                    && emptyVis.SkirtShadow is { Visibility: Visibility.Collapsed }
                    && emptyVis.LedDot is { Visibility: Visibility.Collapsed }
                    && ReferenceEquals(emptyVis.TopFace.Data, emptyVis.RecessedTopGeo));
                EngineSmokeTests.Assert($"[{tag}] 实体键帽常态微灯低亮待机（暗色 0.48、无光晕）、动作键有键裙",
                    occVis.WallFace is { Visibility: Visibility.Visible }
                    && occVis.LedDot is { Opacity: 0.48 }
                    && occVis.LedHalo is { Visibility: Visibility.Collapsed });

                Radial3DWheelRenderer.ApplySectorState(ctx, RadialRing.Outer, 10, Sector3DState.Hovered, animate: false);
                EngineSmokeTests.Assert($"[{tag}] 悬停键帽微灯点亮强调色全亮并亮起光晕",
                    occVis.LedDot is { Opacity: 1.0 } && occVis.LedHalo is { Visibility: Visibility.Visible }
                    && ReferenceEquals(occVis.LedDot.Fill, ctx.Palette.HardwareLedOn));
                Radial3DWheelRenderer.ApplySectorState(ctx, RadialRing.Outer, 10, Sector3DState.Normal, animate: false);
            }
            else
            {
                EngineSmokeTests.Assert($"[{tag}] 关闭空槽浅槽后实体键帽恢复满格键裙与灯珠",
                    emptyVis.WallFace is { Visibility: Visibility.Visible }
                    && emptyVis.LedDot is { Visibility: Visibility.Visible, Opacity: 0.48 });
                // 收敛常态微灯已固定启用（原 CleanLed3D 开关已移除）：无论其他 3D 选项如何，常态灯珠均为低亮待机且无光晕
                EngineSmokeTests.Assert($"[{tag}] 收敛常态微灯固定生效（常态暗色低亮待机、无光晕）",
                    occVis.LedDot is { Opacity: 0.48 } && ReferenceEquals(occVis.LedDot.Fill, ctx.Palette.HardwareLedOff)
                    && occVis.LedHalo is { Visibility: Visibility.Collapsed },
                    $"op={occVis.LedDot?.Opacity:F2}, halo={occVis.LedHalo?.Visibility}");
            }
        }
        else if (style == Radial3DStyle.TiltedHolo)
        {
            EngineSmokeTests.Assert($"[{tag}] 全息扇区宿主可用于聚焦压暗",
                emptyVis.HostContainer is not null && occVis.HostContainer is not null);
        }

        // 2) 密圈小字精简：Outer 1 为无图标动作，不受 HideLabelIfIcon 影响；开启 FullName3DPill 时 16 格密圈省略盘面小字
        var noIconVis = ctx.Sectors[(RadialRing.Outer, 1)];
        if (optimized)
        {
            EngineSmokeTests.Assert($"[{tag}] 16 格外圈密圈不画斜排小字（含无图标动作）", !HasLabelText(noIconVis));
        }
        else
        {
            EngineSmokeTests.Assert($"[{tag}] 默认保留 16 格外圈盘面文字", HasLabelText(noIconVis));
        }
        EngineSmokeTests.Assert($"[{tag}] 稀疏内圈仍按开关显示文字（未勾选有图标隐藏文字时）",
            optimized ? HasLabelText(ctx.Sectors[(RadialRing.Inner, 1)]) : true);

        // 3) 悬停显示盘下立体全名铭牌（中心连线保留）
        win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Outer, 10));
        if (optimized)
        {
            var pill = win.Active3DNamePillForTest;
            EngineSmokeTests.Assert($"[{tag}] 悬停主扇区弹出盘下立体铭牌且中心连线保留",
                pill is not null && win.IndicatorVisibleNow && !win.IsHubHintVisibleForTest,
                $"pill={(pill is null ? "null" : "ok")}, ind={win.IndicatorVisibleNow}, hub={win.IsHubHintVisibleForTest}");
            if (pill is not null)
            {
                double top = Canvas.GetTop(pill);
                double pillCenterY = top + pill.RenderSize.Height / 2.0;
                // RenderSize 在未 Show 时可能为 0，退化为 Canvas.Top 判断（位于盘面下半侧）
                double yApprox = double.IsNaN(top) ? 0 : top;
                EngineSmokeTests.Assert($"[{tag}] 立体铭牌位于主盘下缘之外不遮扇区",
                    !double.IsNaN(yApprox) && yApprox > ctx.CenterY + ctx.DrawOuterR * 0.8,
                    $"top={yApprox:F1}, limit={ctx.CenterY + ctx.DrawOuterR * 0.8:F1}");
            }
        }
        else
        {
            EngineSmokeTests.Assert($"[{tag}] 关闭立体铭牌后回退中心 hub 小框提示",
                win.Active3DNamePillForTest is null && win.IsHubHintVisibleForTest);
        }

        // 4) 子菜单外扩、聚焦压暗与子项精确命中（Outer 0 带子动作）
        win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Outer, 0));
        bool subOpen = win.IsSubMenuOpenForTest && win.SubContext3DForTest is not null;
        EngineSmokeTests.Assert($"[{tag}] 悬停带子动作父项成功展开 3D 子键簇", subOpen);
        if (subOpen)
        {
            var subCtx = win.SubContext3DForTest!;
            var parentCenter = win.GetSlotCenterForTest(RadialRing.Outer, 0);
            var wheelCenter = new Point(ctx.CenterX, ctx.CenterY);
            double parentDist = Distance(parentCenter, wheelCenter);
            double anchorDist = Distance(win.SubMenuCenterForTest, wheelCenter);

            // 子簇外扩与非父扇区聚焦压暗已固定启用（原 FocusSubMenu3D 开关已移除），不再随 optimized 变化
            EngineSmokeTests.Assert($"[{tag}] 子簇中心固定外扩且偏离原父键中心",
                anchorDist > parentDist + 10 && Distance(win.SubMenuCenterForTest, parentCenter) > 20,
                $"parentD={parentDist:F1}, anchorD={anchorDist:F1}");
            var otherVis = ctx.Sectors[(RadialRing.Outer, 10)];
            double otherOpacity = otherVis.HostContainer?.Opacity ?? 1.0;
            EngineSmokeTests.Assert($"[{tag}] 非父扇区固定被压暗、父扇区保持全亮",
                otherOpacity < 0.6 && parentVisOpacity(subCtx, ctx) > 0.99,
                $"otherOpacity={otherOpacity:F2}");

            // 直接指向第 2 个子项中心：命中第 2 个子项、显示子项外沿铭牌、盘下父项铭牌收起
            var targetItem = subCtx.Items[1];
            win.HighlightAtLocalPoint(targetItem.ScreenCenter);
            EngineSmokeTests.Assert($"[{tag}] 外扩后子项中心精确命中对应子项且显示外沿铭牌",
                win.HoveredSubIndexForTest == 1 && subCtx.ActivePill is not null && win.Active3DNamePillForTest is null,
                $"hovered={win.HoveredSubIndexForTest}, subPill={(subCtx.ActivePill is not null)}, dockPill={(win.Active3DNamePillForTest is not null)}");

            // 移回主盘 Hub 关闭子菜单 → 非父扇区恢复全亮
            win.HighlightAtLocalPoint(new Point(ctx.CenterX, ctx.CenterY));
            var otherHost = ctx.Sectors[(RadialRing.Outer, 10)].HostContainer;
            EngineSmokeTests.Assert($"[{tag}] 退出子菜单后所有扇区恢复全亮",
                !win.IsSubMenuOpenForTest && (otherHost is null || otherHost.Opacity > 0.99));
        }
    }

    private static bool HasLabelText(Sector3DVisual vis)
    {
        if (vis.LabelText is not null) return true;
        return vis.OverlayContent is System.Windows.Controls.Panel p
               && p.Children.OfType<System.Windows.Controls.TextBlock>().Any();
    }

    private static double parentVisOpacity(SubMenu3DContext subCtx, Radial3DRenderContext ctx)
    {
        // Outer 0 为测试中的父扇区
        return ctx.Sectors[(RadialRing.Outer, 0)].HostContainer?.Opacity ?? 1.0;
    }

    private static TextAction MakeAction(string name, string? icon)
        => new() { Name = name, Icon = icon ?? string.Empty };

    private static bool Near(Point a, Point b, double tol) => Distance(a, b) <= tol;

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static void RunOnSta(string name, Action action)
    {
        int failedBefore = EngineSmokeTests._failed;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bool finished = thread.Join(20000);
        EngineSmokeTests.Assert($"{name}：STA 渲染探针无异常完成",
            finished && error is null && EngineSmokeTests._failed == failedBefore,
            !finished ? "timeout" : error is null ? "见上方失败断言" : error.GetType().Name + ": " + error.Message);
    }
}
