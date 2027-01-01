using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using RotoPad.App.Views;
using RotoPad.Core.Models;
using Point = System.Windows.Point;

namespace RotoPad.Tests;

/// <summary>
/// 2D（经典平面）轮盘视觉优化回归：
/// 配置默认值与旧 JSON 兼容、Clone/CopyFrom 完整拷贝、子菜单紧凑布局公式、扇区形状几何、
/// 以及窗口级（STA）空槽退底/悬停覆盖层/指示线分层/盘缘外全名胶囊铭牌/子菜单外扩。
/// </summary>
public static class Radial2DVisualTests
{
    public static void Run()
    {
        Console.WriteLine("2D 轮盘视觉优化 (Radial2DVisualTests):");

        TestConfigDefaultsAndCompatibility();
        TestConfigCloneAndCopyFrom();
        TestSubMenuLayoutFormula();
        RunOnSta("几何与窗口渲染", TestGeometryAndWindow);
    }

    private static void TestConfigDefaultsAndCompatibility()
    {
        var cfg = new RadialMenuConfig();
        EngineSmokeTests.Assert("2D 默认：空槽/动效开启，图标底座/盘缘外铭牌/有图标隐藏文字默认不勾选",
            cfg.CleanEmptySlots && !cfg.UniformIconTile && !cfg.ShowFullNameHint
            && !cfg.HideLabelIfIcon && cfg.WheelAnimationsEnabled);

        // 旧 config.json 不含新字段（或含已移除的 SectorShape / FollowCursorHint / CompactSubMenu 字段）→ 忽略未知键且按当前默认取值
        var legacy = JsonSerializer.Deserialize<RadialMenuConfig>(
            "{\"RingSize\":480,\"SectorShape\":\"Circle\",\"FollowCursorHint\":false,\"CompactSubMenu\":false}")!;
        EngineSmokeTests.Assert("旧 JSON 缺字段/残留已移除字段仍正常兼容",
            legacy.RingSize == 480 && legacy.CleanEmptySlots && !legacy.UniformIconTile
            && !legacy.ShowFullNameHint && !legacy.HideLabelIfIcon && legacy.WheelAnimationsEnabled);

        var explicitOn = JsonSerializer.Deserialize<RadialMenuConfig>("{\"ShowFullNameHint\":true,\"UniformIconTile\":true,\"HideLabelIfIcon\":true}")!;
        EngineSmokeTests.Assert("显式开启 ShowFullNameHint / UniformIconTile / HideLabelIfIcon 的配置仍被尊重",
            explicitOn.ShowFullNameHint && explicitOn.UniformIconTile && explicitOn.HideLabelIfIcon);
    }

    private static void TestConfigCloneAndCopyFrom()
    {
        var src = new RadialMenuConfig
        {
            CleanEmptySlots = false,
            UniformIconTile = false,
            ShowFullNameHint = false,
            WheelAnimationsEnabled = false
        };
        var clone = src.Clone();
        EngineSmokeTests.Assert("Clone 完整拷贝 4 个 2D 视觉布尔开关",
            !clone.CleanEmptySlots && !clone.UniformIconTile
            && !clone.ShowFullNameHint && !clone.WheelAnimationsEnabled);

        var live = new RadialMenuConfig();
        live.CopyFrom(clone);
        EngineSmokeTests.Assert("CopyFrom 提交 4 个 2D 视觉布尔开关",
            !live.CleanEmptySlots && !live.UniformIconTile
            && !live.ShowFullNameHint && !live.WheelAnimationsEnabled);
    }

    private static void TestSubMenuLayoutFormula()
    {
        // 2D 同心扇环绽放几何性质：内径严格在传入的父圈层外半径之外（紧贴父扇区外侧展开），1~2 圈集中且张角紧凑
        foreach (double rs in new[] { 300.0, 480.0, 720.0 })
        {
            double parentOuter = rs * 0.43;
            foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 7 })
            {
                RadialMenuWindow.Compute2DSubWedgeLayout(rs, parentOuter, n,
                    out double rin, out double rout, out double span, out int outerC, out int innerC);
                int expectedInner = n <= 4 ? 0 : (n - (n + 1) / 2);
                int expectedOuter = n <= 4 ? n : ((n + 1) / 2);
                EngineSmokeTests.Assert($"扇环紧贴父圈层外缘展开且圈数分配正确（s={rs}, n={n}）",
                    rin > parentOuter && rin - parentOuter <= rs * 0.03 && rout > rin
                    && outerC == expectedOuter && innerC == expectedInner
                    && (n <= 4 ? innerC == 0 : innerC > 0) && span < 55.0,
                    $"rin={rin:F1}, parentOuter={parentOuter:F1}, span={span:F1}, out={outerC}, in={innerC}");
            }
        }
    }

    private static void TestGeometryAndWindow()
    {
        // 凹槽底盘画刷本身确实比正常盘色暗（熔金 Ember：暗色 DiscBase 主题）
        var emberTheme = RadialWheelTheme.Resolve("ember");
        var normalFill = RadialWheelPaint.CreateSectorFill(emberTheme, 200, 200, 150, 1.0) as RadialGradientBrush;
        var recessFill = RadialWheelPaint.CreateRecessedDiscFill(emberTheme, 200, 200, 150, 1.0) as RadialGradientBrush;
        EngineSmokeTests.Assert("凹槽底盘与正常底盘均为径向渐变", normalFill is not null && recessFill is not null);
        if (normalFill is not null && recessFill is not null)
        {
            var cNormal = normalFill.GradientStops[0].Color;
            var cRecess = recessFill.GradientStops[0].Color;
            int lumN = cNormal.R + cNormal.G + cNormal.B;
            int lumR = cRecess.R + cRecess.G + cRecess.B;
            EngineSmokeTests.Assert("凹槽底盘内圈亮度显著低于正常盘（至少暗 35%）", lumR < lumN * 0.65,
                $"normal={lumN}, recess={lumR}");
        }

        var cfg = new RadialMenuConfig
        {
            Wheel3DStyle = Radial3DStyle.Flat,
            WheelStyle = "ember",
            RingSize = 480,
            HideLabelIfIcon = true,
            OuterRing16 = true,
            ShowFullNameHint = true, // 显式开启盘缘外铭牌以测试其位置翻转；默认值 false 已在上方单独断言
            WheelAnimationsEnabled = false
        };
        var slots = BuildSampleSlots();
        var win = new RadialMenuWindow();
        try
        {
            win.SetRings(slots, cfg, showLabels: true, gestureControlled: false);
            double cx = win.WheelCanvasCenterX;

            // 1) 空槽退底：无投影、弱描边、低填充不透明度
            var occupiedPath = win.SectorPathsView[(RadialRing.Inner, 0)];
            var emptyPath = win.SectorPathsView[(RadialRing.Inner, 3)];
            EngineSmokeTests.Assert("空槽无独立投影且描边细于动作格",
                emptyPath.Effect is null && occupiedPath.Effect is null
                && emptyPath.StrokeThickness < occupiedPath.StrokeThickness);
   // 关键回归：DiscBase 主题开启空槽退底时，空槽本身必须是不透明暗色凹坑（比同位置动作格暗 35% 以上），
   // 而不是在同色底盘上叠一层透明填充（叠加同色系根本看不出退底）。
            EngineSmokeTests.Assert("DiscBase 空槽凹坑画刷比动作格填充暗 35% 以上",
                emptyPath.Fill is RadialGradientBrush eg && occupiedPath.Fill is RadialGradientBrush og
                && SumRgb(eg.GradientStops[0].Color) < SumRgb(og.GradientStops[0].Color) * 0.65
                && emptyPath.Fill.Opacity > 0.8,
                $"empty={emptyPath.Fill.GetType().Name} op={emptyPath.Fill.Opacity:F2}");
            EngineSmokeTests.Assert("开启退底时底盘仍是正常亮度原盘",
                ReferenceEquals(win.BaseDiscFillForTest, occupiedPath.Fill));
   // Z 序回归：底盘必须画在扇区层之下，否则扇区描边/填充差异会被底盘盖死（本次「取消勾选无变化」根因）
            EngineSmokeTests.Assert("绘制层级：凹槽底盘 < 空槽层 < 动作层",
                win.BaseDiscZForTest < win.EmptyHostZForTest && win.EmptyHostZForTest < win.OccupiedHostZForTest,
                $"base={win.BaseDiscZForTest}, empty={win.EmptyHostZForTest}, occ={win.OccupiedHostZForTest}");

            // 2) 中心连线保留，且位于扇区之上、图标文字层之下
            var innerBadgeCenter = win.GetSlotCenterForTest(RadialRing.Inner, 1);
            win.HighlightAtLocalPoint(innerBadgeCenter);
            EngineSmokeTests.Assert("中心连线保留显示且分层不压图标文字",
                win.IndicatorVisibleNow && win.IndicatorLayerZ > 0 && win.IndicatorLayerZ < win.ContentLayerZ);

            // 3) 盘缘外全名胶囊铭牌：内圈上方动作（上半区）→ 铭牌显示在轮盘下方、外圈半径之外
            EngineSmokeTests.Assert("悬停显示盘缘外全名铭牌，不压在 hub/内圈上",
                win.IsHubHintVisibleForTest && win.HoverOverlayPath?.Visibility == Visibility.Visible
                && win.HubHintCenterYForTest > cx + win.VisibleOuterDrawRadius);

            // 鼠标在下半区（外圈 8 号槽，正下方）时，铭牌自动翻到轮盘上方
            slots.Add(new RadialSlotData { Ring = RadialRing.Outer, Index = 8, Action = MakeAction("底部动作", "builtin:folder") });
            win.SetRings(slots, cfg, showLabels: true, gestureControlled: false);
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Outer, 8));
            EngineSmokeTests.Assert("鼠标在下半区时铭牌翻到上方外圈半径之外",
                win.IsHubHintVisibleForTest && win.HubHintCenterYForTest < cx - win.VisibleOuterDrawRadius);

            // 4) 2D 扇环子菜单：内圈父项时托盘紧贴父扇区外缘展开（不再搬到整盘最外圈之外），
            //    打开时压暗非父扇区聚焦、隐藏底层 +N 角标；托盘内/细缝保持展开不闪断
            int mainBadgeCountBeforeSub = win.VisibleMainSubBadgeCountForTest;
            var parentCenter = win.GetSlotCenterForTest(RadialRing.Inner, 2);
            win.HighlightAtLocalPoint(parentCenter);
            var subCenters = win.SubItemCentersForTest;
            var wInfo0 = win.SubWedgeInfoForTest;
            double parentDist0 = Distance(parentCenter, new Point(cx, cx));
            bool outsideParent = subCenters.Count > 0;
            foreach (var p in subCenters)
                if (Distance(p, new Point(cx, cx)) <= parentDist0) outsideParent = false;

            EngineSmokeTests.Assert("内圈父项子菜单紧贴父扇区外缘展开（不再远离到整盘外圈）、底层数字角标收起",
                win.IsSubMenuOpenForTest && win.SubWedgeModeForTest
                && wInfo0.RIn > parentDist0 && wInfo0.RIn < win.VisibleOuterDrawRadius
                && outsideParent
                && mainBadgeCountBeforeSub > 0 && win.VisibleMainSubBadgeCountForTest == 0,
                $"open={win.IsSubMenuOpenForTest}, wedge={win.SubWedgeModeForTest}, rIn={wInfo0.RIn:F1}, parentD={parentDist0:F1}, outerR={win.VisibleOuterDrawRadius:F1}, beforeBadges={mainBadgeCountBeforeSub}, afterBadges={win.VisibleMainSubBadgeCountForTest}");

            // 2D 聚焦压暗：整盘压暗遮罩挖空父扇区，父扇区保持全亮；扇区 Path 自身不再降透明度（避免空槽透底变亮）
            var focusScrim = win.FocusScrimForTest;
            var scrimGeo = focusScrim?.Data;
            var parentCenterPt = win.GetSlotCenterForTest(RadialRing.Inner, 2);
            var otherCenterPt = win.GetSlotCenterForTest(RadialRing.Inner, 0);
            EngineSmokeTests.Assert("2D 子菜单展开时压暗其它扇区、父扇区保持全亮且不降低扇区路径透明度",
                focusScrim is not null && focusScrim.Visibility == Visibility.Visible
                && focusScrim.Fill is SolidColorBrush { Color.A: > 0 }
                && scrimGeo is not null
                && scrimGeo.FillContains(otherCenterPt)
                && !scrimGeo.FillContains(parentCenterPt)
                && win.SectorPathsView[(RadialRing.Inner, 0)].Opacity > 0.99
                && win.SectorPathsView[(RadialRing.Inner, 2)].Opacity > 0.99,
                $"scrim={(focusScrim is null ? "null" : "ok")}, otherIn={scrimGeo?.FillContains(otherCenterPt)}, parentIn={scrimGeo?.FillContains(parentCenterPt)}");

            if (subCenters.Count >= 2)
            {
                // 先精确命中第 1 片子扇区，再移到扇环外缘 1.2px 的细缝/边沿处（不属于任何片但仍在托盘磁吸区内）
                win.HighlightAtLocalPoint(subCenters[1]);
                var wInfo = win.SubWedgeInfoForTest;
                double midRad = wInfo.MidAngleDeg * Math.PI / 180.0;
                var edgeGapPt = new Point(cx + Math.Cos(midRad) * (wInfo.ROut + 1.2),
                                          cx + Math.Sin(midRad) * (wInfo.ROut + 1.2));
                win.HighlightAtLocalPoint(edgeGapPt);
                EngineSmokeTests.Assert("扇环内穿过分隔细缝/边沿时子菜单保持展开且高亮不闪断",
                    win.IsSubMenuOpenForTest && win.HoveredSubIndexForTest == 1,
                    $"open={win.IsSubMenuOpenForTest}, hovered={win.HoveredSubIndexForTest}");

                // 再命中第 2 片子扇区验证极坐标扇片命中精确切换
                win.HighlightAtLocalPoint(subCenters[0]);
                EngineSmokeTests.Assert("扇片子菜单精确命中对应子扇片",
                    win.IsSubMenuOpenForTest && win.HoveredSubIndexForTest == 0);
            }

            // 移向远离托盘的另一侧内圈 6（正左方）→ 正常退出子菜单并恢复底层 +N 角标与其它扇区亮度
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 6));
            EngineSmokeTests.Assert("扇环子菜单移出保持区后正常关闭、恢复主盘角标与其它扇区亮度",
                !win.IsSubMenuOpenForTest && win.VisibleMainSubBadgeCountForTest > 0
                && win.FocusScrimForTest is null
                && win.SectorPathsView[(RadialRing.Inner, 0)].Opacity > 0.99
                && win.SectorPathsView[(RadialRing.Inner, 2)].Opacity > 0.99);

            // 4b) 跟随鼠标浮签（已固定启用；盘缘外铭牌关闭时）：子项全名贴近光标而不在远处 hub
            var followCfg = cfg.Clone();
            followCfg.ShowFullNameHint = false;
            win.SetRings(slots, followCfg, showLabels: true, gestureControlled: false);
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 2));
            var subPts = win.SubItemCentersForTest;
            Point subP = subPts.Count > 1 ? subPts[1] : subPts[0];
            win.HighlightAtLocalPoint(subP);
            Rect tipRect = win.CursorTipRectForTest;
            double nearDx = Math.Max(0, Math.Max(tipRect.Left - subP.X, subP.X - tipRect.Right));
            double nearDy = Math.Max(0, Math.Max(tipRect.Top - subP.Y, subP.Y - tipRect.Bottom));
            double distToTip = Math.Sqrt(nearDx * nearDx + nearDy * nearDy);
            EngineSmokeTests.Assert("子项提示走光标旁轻量浮签而非远处 hub，且不遮挡光标",
                win.CursorTipVisibleForTest && !win.IsHubHintVisibleForTest && distToTip > 4.0 && distToTip < 30.0,
                $"tipVis={win.CursorTipVisibleForTest}, hubVis={win.IsHubHintVisibleForTest}, dist={distToTip:F1}");

            // 光标在托盘内细缝移动时浮签位置也实时跟随光标（重新贴近新光标坐标）
            var wInfo2 = win.SubWedgeInfoForTest;
            double midR2 = wInfo2.MidAngleDeg * Math.PI / 180.0;
            Point moveToPt = new Point(cx + Math.Cos(midR2) * (wInfo2.ROut + 1.0),
                                      cx + Math.Sin(midR2) * (wInfo2.ROut + 1.0));
            win.HighlightAtLocalPoint(moveToPt);
            Rect tipRect2 = win.CursorTipRectForTest;
            double ndx2 = Math.Max(0, Math.Max(tipRect2.Left - moveToPt.X, moveToPt.X - tipRect2.Right));
            double ndy2 = Math.Max(0, Math.Max(tipRect2.Top - moveToPt.Y, moveToPt.Y - tipRect2.Bottom));
            EngineSmokeTests.Assert("托盘内移动未换子片时跟随浮签仍实时贴住光标",
                win.CursorTipVisibleForTest && Math.Sqrt(ndx2 * ndx2 + ndy2 * ndy2) < 30.0,
                $"vis={win.CursorTipVisibleForTest}, move=({moveToPt.X:F1},{moveToPt.Y:F1}), tip=({tipRect2.Left:F1},{tipRect2.Top:F1},w={tipRect2.Width:F1},h={tipRect2.Height:F1}), nd=({ndx2:F1},{ndy2:F1})");

            // 盘面上已显示文字的无图标动作（Inner 1）不重复弹浮签
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 1));
            EngineSmokeTests.Assert("盘面已有文字的动作不重复弹出浮签",
                !win.CursorTipVisibleForTest);

            // 5) 关闭空槽退底等旧视觉开关后回退旧空槽行为（已移除的 CompactSubMenu/FollowCursorHint 固定为开启状态）
            var legacy = cfg.Clone();
            legacy.CleanEmptySlots = false;
            legacy.UniformIconTile = false;
            legacy.ShowFullNameHint = false;
            win.SetRings(slots, legacy, showLabels: true, gestureControlled: false);

            EngineSmokeTests.Assert("关闭空槽退底后恢复旧投影与统一描边宽",
                win.SectorPathsView[(RadialRing.Inner, 3)].Effect is not null
                && Math.Abs(win.SectorPathsView[(RadialRing.Inner, 3)].StrokeThickness
                            - win.SectorPathsView[(RadialRing.Inner, 0)].StrokeThickness) < 0.01);
            EngineSmokeTests.Assert("关闭空槽退底后实心底盘恢复与动作格同亮度的正常填充且在扇区层之下",
                ReferenceEquals(win.BaseDiscFillForTest, win.SectorPathsView[(RadialRing.Inner, 0)].Fill)
                && win.BaseDiscZForTest < win.EmptyHostZForTest);

            win.HighlightAtLocalPoint(parentCenter);
            EngineSmokeTests.Assert("子动作固定扇环绽放（旧圆盘分支已移除），展开时仍压暗且隐藏底层角标",
                win.IsSubMenuOpenForTest && win.SubWedgeModeForTest
                && Distance(win.SubMenuCenterForTest, parentCenter) < 0.01
                && win.VisibleMainSubBadgeCountForTest == 0
                && win.FocusScrimForTest is not null);

            // 悬停远离托盘的内圈 6（正左方有图标且隐藏文字）→ 退出子菜单，固定走光标旁轻量浮签
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 6));
            EngineSmokeTests.Assert("未开启盘缘外铭牌时 2D 固定走光标旁轻量浮签（不回退中心 hub）",
                !win.IsSubMenuOpenForTest && win.CursorTipVisibleForTest && !win.IsHubHintVisibleForTest,
                $"subOpen={win.IsSubMenuOpenForTest}, tip={win.CursorTipVisibleForTest}, hub={win.IsHubHintVisibleForTest}");

            // 3D 样式下不应用 2D 覆盖层
            var cfg3D = cfg.Clone();
            cfg3D.Wheel3DStyle = Radial3DStyle.MachinedDeck;
            win.SetRings(slots, cfg3D, showLabels: true, gestureControlled: false);
            win.HighlightAtLocalPoint(win.GetSlotCenterForTest(RadialRing.Inner, 0));
            EngineSmokeTests.Assert("3D 模式不使用 2D 悬停覆盖层，仍保留中心连线",
                (win.HoverOverlayPath is null || win.HoverOverlayPath.Visibility == Visibility.Collapsed)
                && win.IndicatorVisibleNow);

            // 6) 呼出防闪烁：2D 呼出不做透明度淡入（75ms 快速淡入在真实渲染下 2~4 帧即完成、首帧已 60%~80% 不透明，
            //    肉眼呈「闪一下」），呼出后直接全不透明显示；悬停/子菜单动效不受影响
            var animCfg = cfg.Clone();
            animCfg.WheelAnimationsEnabled = true;
            win.SetRings(slots, animCfg, showLabels: true, gestureControlled: true);
            EngineSmokeTests.Assert("无子菜单时重建/关闭不启动扇区透明度动画（CloseSubMenu 仅在子菜单打开过时恢复压暗）",
                win.SectorPathsView.Values.All(p => !p.HasAnimatedProperties));
            win.PlayOpenAnimation();
            EngineSmokeTests.Assert("2D 呼出不做透明度淡入，直接全不透明显示（防右键呼出闪一下）",
                win.RingCanvasOpacityForTest == 1.0 && win.ContentCanvasOpacityForTest == 1.0,
                $"ring={win.RingCanvasOpacityForTest:F2}, content={win.ContentCanvasOpacityForTest:F2}");

            // 关闭动效 / 3D 样式：同样直接全不透明显示
            win.SetRings(slots, cfg, showLabels: true, gestureControlled: true);
            win.PlayOpenAnimation();
            EngineSmokeTests.Assert("关闭动效的 2D 呼出直接全不透明显示",
                win.RingCanvasOpacityForTest == 1.0 && win.ContentCanvasOpacityForTest == 1.0);
            win.SetRings(slots, cfg3D, showLabels: true, gestureControlled: true);
            win.PlayOpenAnimation();
            EngineSmokeTests.Assert("3D 呼出直接全不透明显示",
                win.RingCanvasOpacityForTest == 1.0 && win.ContentCanvasOpacityForTest == 1.0);
        }
        finally
        {
            win.Close();
        }
    }

    private static List<RadialSlotData> BuildSampleSlots()
    {
        return new List<RadialSlotData>
        {
            new() { Ring = RadialRing.Inner, Index = 0, Action = MakeAction("文件夹工具", "builtin:folder") },
            new() { Ring = RadialRing.Inner, Index = 1, Action = MakeAction("无图标记事", null) },
            new() { Ring = RadialRing.Inner, Index = 6, Action = MakeAction("左侧图标工具", "builtin:settings") },
            new()
            {
                Ring = RadialRing.Inner, Index = 2, Action = MakeAction("含子动作父项", "builtin:folder"),
                SubActions = new List<ActionBase>
                {
                    MakeAction("子项一", null), MakeAction("子项二", "builtin:settings"),
                    MakeAction("子项三", null), MakeAction("子项四", null)
                }
            },
            new() { Ring = RadialRing.Outer, Index = 0, Action = MakeAction("一个非常非常非常长的动作名称用于验证全名铭牌宽度", null) }
        };
    }

    private static TextAction MakeAction(string name, string? icon) => new()
    {
        Name = name,
        Icon = icon ?? string.Empty
    };

    private static int SumRgb(System.Windows.Media.Color c) => c.R + c.G + c.B;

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
        bool finished = thread.Join(15000);
        EngineSmokeTests.Assert($"{name}：STA 渲染探针无异常完成",
            finished && error is null && EngineSmokeTests._failed == failedBefore,
            !finished ? "timeout" : error is null ? "见上方失败断言" : error.GetType().Name + ": " + error.Message);
    }
}
