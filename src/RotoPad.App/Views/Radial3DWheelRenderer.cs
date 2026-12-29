using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using FontFamily = System.Windows.Media.FontFamily;
using Cursors = System.Windows.Input.Cursors;
using Panel = System.Windows.Controls.Panel;
using Image = System.Windows.Controls.Image;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace RotoPad.App.Views;

/// <summary>单个 3D 扇区的视觉状态。</summary>
public enum Sector3DState
{
    Normal,
    Hovered,
    Docked,
    DragOver
}

/// <summary>单个 3D 扇区的视觉句柄：支持零重建瞬切高亮/预压/法线拔高状态。</summary>
public sealed class Sector3DVisual
{
    public required RadialRing Ring { get; init; }
    public required int Index { get; init; }
    public required double InnerRadius { get; init; }
    public required double OuterRadius { get; init; }
    public required double StartDeg { get; init; }
    public required double EndDeg { get; init; }
    public required double MidDeg { get; init; }
    public required double BaseElevationZ { get; init; }
    public required bool HasAction { get; set; }
    public required Path TopFace { get; init; }
    public Path? BevelFace { get; init; }
    public Path? SheenFace { get; init; }
    public Path? WallFace { get; init; }
    public Ellipse? LedHalo { get; init; }
    public Ellipse? LedDot { get; init; }
    public TranslateTransform? ShiftTransform { get; init; }
    public TextBlock? LabelText { get; init; }

   // 方向 B：3D 透视多面体棱柱容器（悬停拔高时局部重建该扇区棱柱）
    public Panel? HoloPrismHost { get; init; }
    public List<(double U, double V)>? HoloPolyUV { get; init; }
    public Path? SubDot { get; init; }
}

/// <summary>一次 3D 主轮盘渲染上下文（弹出窗口与编辑预览共用）。</summary>
public sealed class Radial3DRenderContext
{
    public required Canvas Canvas { get; init; }
    public required Radial3DStyle Style { get; init; }
    public required RadialWheelThemeProfile Theme { get; init; }
    public required Radial3DPalette Palette { get; init; }
    public required double CenterX { get; init; }
    public required double CenterY { get; init; }
    public required double WheelRadius { get; init; }
    public required double DrawOuterR { get; init; }
    public required double HubR { get; init; }
    public required double RingW { get; init; }
    public required int ActionRingCount { get; init; }
    public required int OuterCount { get; init; }
    public required int ThirdCount { get; init; }
    public required bool IsPreview { get; init; }
    public required bool ShowLabels { get; init; }
    public required bool HideLabelIfIcon { get; init; }
    public required bool OuterTextLayout { get; init; }
    public required double CanvasSize { get; init; }
    public required Dictionary<(RadialRing, int), Sector3DVisual> Sectors { get; init; }
    public HoloCamera HoloCamera { get; set; }
    public double InnerOuterR { get; init; }
    public double OuterOuterR { get; init; }
    public double ThirdOuterR { get; init; }
    public double ExtOuterR { get; init; }

   // 方向 B：顶层 2D 正向图标与标签叠层（始终位于 3D 扇片之上）+ GPU 零重建视差舞台容器
    public Canvas? HoloOverlayLayer { get; set; }
    public Canvas? HoloStageRoot { get; set; }
    public MatrixTransform? HoloStageTransform { get; set; }
    public double HoloStageCenterX { get; set; }
    public double HoloStageCenterY { get; set; }
    public (RadialRing Ring, int Index)? HoloElevated { get; set; }
    public Dictionary<(RadialRing, int), TranslateTransform> HoloOverlayShifts { get; } = new();
}

/// <summary>
/// 轮盘 3D 立体展示主轮盘渲染器：
///   - 方向 A（MachinedDeck）：精密阶梯机械盘
///   - 方向 C（TactileHardware）：实体键帽转盘
///   - 方向 B（TiltedHolo）：微倾透视全息转盘
/// 所有视觉元素 IsHitTestVisible=false（预览模式按需开启扇区命中），零分配冻结画刷。
/// </summary>
public static class Radial3DWheelRenderer
{
   /// <summary>生成下半弧实体圆柱侧壁几何（沿 180°→360° 露出厚壁）。</summary>
    public static Geometry CreateExtrudedArcWallGeometry(double cx, double cy, double radius, double depth)
    {
        var fig = new PathFigure
        {
            StartPoint = new Point(cx - radius, cy),
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment(new Point(cx + radius, cy), new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true));
        fig.Segments.Add(new LineSegment(new Point(cx + radius, cy + depth), true));
        fig.Segments.Add(new ArcSegment(new Point(cx - radius, cy + depth), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
        var geo = new PathGeometry { Figures = { fig } };
        geo.Freeze();
        return geo;
    }

   /// <summary>生成单个扇区的实体厚壁/裙边几何（与顶面同角，整体下移 wallHeight）。</summary>
    public static Geometry CreateExtrudedSectorGeometry(
        double cx, double cy, double rIn, double rOut,
        double startDeg, double endDeg, double gap, double cornerR, double wallHeight)
        => RadialSectorGeometry.Create(cx, cy + wallHeight, startDeg, endDeg, rIn, rOut, "Original", gap, cornerR);

   /// <summary>将 3D 局部多边形投影为冻结或可绘制的 WPF PathGeometry。</summary>
    public static PathGeometry BuildProjectedPolygonPath(IReadOnlyList<(double U, double V)> polyUV, HoloCamera cam, double z)
    {
        var fig = new PathFigure { IsClosed = true, IsFilled = true };
        for (int i = 0; i < polyUV.Count; i++)
        {
            var p = cam.Project(polyUV[i].U, polyUV[i].V, z);
            if (i == 0) fig.StartPoint = new Point(p.X, p.Y);
            else fig.Segments.Add(new LineSegment(new Point(p.X, p.Y), true));
        }
        var geo = new PathGeometry { Figures = { fig } };
        geo.Freeze();
        return geo;
    }

   /// <summary>创建带底部圆角立体厚边的悬浮铭牌（方向 A/C/B 共用，避免重复叠盖中心 Hub）。</summary>
    public static void AddFloatingNamePill(
        Canvas canvas, double x, double y, string text,
        Radial3DPalette pal, double cornerRadius, double canvasSize)
    {
        double fontSize = Math.Clamp(11.5 * pal.SizeScale, 10.0, 12.5);
        double pillW = Math.Max(78 * pal.SizeScale, text.Length * fontSize * 1.15 + 24 * pal.SizeScale);
        double pillH = Math.Clamp(25 * pal.SizeScale, 22, 28);
        double thickH = Math.Clamp(3.2 * pal.SizeScale, 2.5, 4.0);

        double cx = Math.Clamp(x, pillW / 2 + 8, Math.Max(pillW / 2 + 8, canvasSize - pillW / 2 - 8));
        double cy = Math.Clamp(y, pillH / 2 + 8, Math.Max(pillH / 2 + 8, canvasSize - pillH / 2 - 8));

        var container = new Grid
        {
            Width = pillW,
            Height = pillH + thickH,
            IsHitTestVisible = false,
            Effect = pal.SubShadow
        };
        Canvas.SetLeft(container, cx - pillW / 2);
        Canvas.SetTop(container, cy - pillH / 2);
        Panel.SetZIndex(container, 90);

   // 底部实体厚边
        var bottom = new Border
        {
            Width = pillW,
            Height = pillH,
            CornerRadius = new CornerRadius(cornerRadius),
            Background = pal.PillThickBottom,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
   // 顶面铭牌主体
        var top = new Border
        {
            Width = pillW,
            Height = pillH,
            CornerRadius = new CornerRadius(cornerRadius),
            Background = pal.PillBg,
            BorderBrush = pal.PillBorder,
            BorderThickness = new Thickness(Math.Max(1.2, 1.4 * pal.SizeScale)),
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = text,
                Foreground = pal.PillText,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(8, 0, 8, 0)
            }
        };
        TextOptions.SetTextFormattingMode((TextBlock)top.Child, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode((TextBlock)top.Child, TextRenderingMode.Grayscale);

        container.Children.Add(bottom);
        container.Children.Add(top);
        canvas.Children.Add(container);
    }

   // ==================== 1. 方向 A：精密阶梯机械盘 ====================

    public static void RenderMachinedDeck(
        Radial3DRenderContext ctx,
        Func<(RadialRing Ring, int Index), UIElement?>? makeSlotIcon,
        Func<(RadialRing Ring, int Index), (bool HasAction, string Name, bool HasIcon, int SubActionCount)> slotInfo)
    {
        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        double cx = ctx.CenterX, cy = ctx.CenterY, R = ctx.WheelRadius;

   // 1) 底部桌面柔影 + 11px 金属圆柱实体厚壁 + 实心背板圆盘
        var chassis = new Canvas { IsHitTestVisible = false };
        double wallDepth = Math.Clamp(11.0 * sc, 7.0, 14.0);
        var wallPath = new Path
        {
            Data = CreateExtrudedArcWallGeometry(cx, cy, R, wallDepth),
            Fill = pal.MachinedWall,
            IsHitTestVisible = false
        };
        var disc = new Path
        {
            Data = FreezeEllipse(cx, cy, R),
            Fill = pal.MachinedDisc,
            Stroke = pal.MachinedStroke,
            StrokeThickness = Math.Max(1.0, 1.2 * sc),
            IsHitTestVisible = false,
            Effect = pal.DeskShadow
        };
        var rimGlow = new Path
        {
            Data = FreezeEllipse(cx, cy, R + 4.0 * sc),
            Stroke = pal.MachinedRimGlow,
            StrokeThickness = Math.Max(0.9, 1.1 * sc),
            Opacity = pal.IsDark ? 0.42 : 0.36,
            IsHitTestVisible = false
        };
   // 底壁下沿反光弧
        var wallGlint = new Path
        {
            Data = CreateArcStroke(cx, cy + wallDepth - 0.8 * sc, R - 2 * sc, 12, 168),
            Stroke = pal.MachinedRimGlow,
            StrokeThickness = Math.Max(1.0, 1.3 * sc),
            Opacity = 0.45,
            IsHitTestVisible = false
        };

        chassis.Children.Add(disc);
        chassis.Children.Add(wallPath);
        chassis.Children.Add(wallGlint);
        chassis.Children.Add(rimGlow);
        ctx.Canvas.Children.Add(chassis);

   // 2) 从外圈向内圈绘制同心阶梯扇区（内圈自然叠在外圈之上，体现真实 Z 轴阶梯高差）
        var ringsOrder = new List<(RadialRing Ring, int Count, double RIn, double ROut, double Elev, double WallH, double Gap, double Cr)>();
        double gapBase = ctx.Theme.SectorGap * sc;
        if (ctx.ActionRingCount >= 3 && ctx.ThirdCount > 0)
        {
            ringsOrder.Add((RadialRing.Third, ctx.ThirdCount, ctx.OuterOuterR, ctx.ThirdOuterR, 0.0, 2.2 * sc, Math.Min(gapBase, 2.6 * sc), Math.Min(ctx.Theme.CornerRadius * sc, 3.6 * sc)));
        }
        ringsOrder.Add((RadialRing.Outer, ctx.OuterCount, ctx.InnerOuterR, ctx.OuterOuterR, 1.0 * sc, 3.4 * sc, gapBase, Math.Min(ctx.Theme.CornerRadius * sc, 6.0 * sc)));
        ringsOrder.Add((RadialRing.Inner, RadialMenuConfig.InnerCount, ctx.HubR, ctx.InnerOuterR, 2.8 * sc, 4.4 * sc, gapBase, Math.Min(ctx.Theme.CornerRadius * sc, 8.0 * sc)));

        foreach (var r in ringsOrder)
        {
            double step = 360.0 / r.Count;
            for (int i = 0; i < r.Count; i++)
            {
                double a0 = -90.0 - step / 2.0 + i * step;
                double a1 = a0 + step;
                double midDeg = (a0 + a1) * 0.5;
                double midR = (r.RIn + r.ROut) * 0.5;
                double gapDeg = (r.Gap / Math.Max(1.0, midR)) * (180.0 / Math.PI);
                double sa = a0 + gapDeg * 0.5, ea = a1 - gapDeg * 0.5;

                var info = slotInfo((r.Ring, i));
                var shift = new TranslateTransform(0, -r.Elev);

                var topGeo = RadialSectorGeometry.Create(cx, cy, sa, ea, r.RIn + 1.0 * sc, r.ROut - 1.0 * sc, "Original", 0, r.Cr);
                var wallGeo = CreateExtrudedSectorGeometry(cx, cy, r.RIn + 1.0 * sc, r.ROut - 1.0 * sc, sa, ea, 0, r.Cr, r.WallH);

                var wallPathS = new Path
                {
                    Data = wallGeo,
                    Fill = pal.MachinedSectorWall,
                    Stroke = pal.MachinedSectorWallEdge,
                    StrokeThickness = 0.8,
                    IsHitTestVisible = false
                };

                Brush topFill = info.HasAction
                    ? (r.Ring == RadialRing.Inner ? pal.MachinedInner : r.Ring == RadialRing.Outer ? pal.MachinedOuter : pal.MachinedThird)
                    : pal.MachinedEmpty;

                var topPath = new Path
                {
                    Data = topGeo,
                    Fill = topFill,
                    Stroke = info.HasAction ? pal.MachinedStroke : pal.MachinedStrokeEmpty,
                    StrokeThickness = Math.Max(1.0, ctx.Theme.StrokeWidth * sc),
                    IsHitTestVisible = false
                };

   // CNC 45° 斜角高光/暗边内描边
                var bevelPath = new Path
                {
                    Data = topGeo,
                    Fill = null,
                    Stroke = pal.MachinedBevel,
                    StrokeThickness = Math.Max(1.0, 1.15 * sc),
                    IsHitTestVisible = false
                };

   // 悬停斜向金属扫光（常态隐藏）
                var sheenPath = new Path
                {
                    Data = topGeo,
                    Fill = pal.MachinedSheen,
                    Opacity = 0.72,
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };

                Path? subDot = null;
                var iconAndLabel = BuildSectorContentContainer(ctx, r.Ring, r.RIn, r.ROut, midDeg, info, makeSlotIcon != null ? makeSlotIcon((r.Ring, i)) : null, out var subDotOut);
                subDot = subDotOut;

                if (ctx.IsPreview)
                    AttachPreviewHit(topPath, r.Ring, i);

   // 把图标文字和扇区包在同一局部容器，悬停上浮时文字图标同步浮起！
                var host = new Canvas { IsHitTestVisible = !ctx.IsPreview ? false : true };
                host.Children.Add(wallPathS);
                host.Children.Add(topPath);
                host.Children.Add(bevelPath);
                host.Children.Add(sheenPath);
                if (iconAndLabel is not null) host.Children.Add(iconAndLabel);

                if (!ctx.IsPreview)
                {
                    host.IsHitTestVisible = false;
                    host.RenderTransform = shift;
                }
                else
                {
   // 预览模式仅给扇区本身和内容做 3D 阶梯偏移，不影响 Canvas 命中坐标
                    wallPathS.RenderTransform = shift;
                    topPath.RenderTransform = new TranslateTransform(0, 0);
                    bevelPath.RenderTransform = new TranslateTransform(0, 0);
                    sheenPath.RenderTransform = new TranslateTransform(0, 0);
                    if (iconAndLabel is not null)
                        iconAndLabel.RenderTransform = new TranslateTransform(0, -r.Elev);
                }

                ctx.Canvas.Children.Add(host);

                ctx.Sectors[(r.Ring, i)] = new Sector3DVisual
                {
                    Ring = r.Ring,
                    Index = i,
                    InnerRadius = r.RIn,
                    OuterRadius = r.ROut,
                    StartDeg = a0,
                    EndDeg = a1,
                    MidDeg = midDeg,
                    BaseElevationZ = r.Elev,
                    HasAction = info.HasAction,
                    TopFace = topPath,
                    BevelFace = bevelPath,
                    SheenFace = sheenPath,
                    WallFace = wallPathS,
                    ShiftTransform = ctx.IsPreview ? null : shift,
                    LabelText = FindLabelInContainer(iconAndLabel),
                    SubDot = subDot
                };
            }
        }

   // 3) 中心微凹旋钮 Hub
        RenderMachinedHub(ctx, cx, cy, ctx.HubR + 2 * sc);
    }

    private static void RenderMachinedHub(Radial3DRenderContext ctx, double cx, double cy, double r)
    {
        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        var g = new Canvas { IsHitTestVisible = false };

        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, r + 3 * sc),
            Stroke = pal.MachinedStroke,
            StrokeThickness = Math.Max(1.0, 1.2 * sc),
            IsHitTestVisible = false
        });
        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, r),
            Fill = pal.MachinedHub,
            Stroke = pal.MachinedBevel,
            StrokeThickness = Math.Max(1.2, 1.6 * sc),
            Effect = pal.ElevShadow,
            IsHitTestVisible = false
        });
        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, Math.Max(4, r - 4 * sc)),
            Stroke = pal.MachinedSectorWallEdge,
            StrokeThickness = Math.Max(0.9, 1.1 * sc),
            Opacity = 0.65,
            IsHitTestVisible = false
        });
        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, Math.Max(2.2, 3.2 * sc)),
            Fill = pal.MachinedRimGlow,
            Opacity = 0.85,
            IsHitTestVisible = false
        });
        ctx.Canvas.Children.Add(g);
    }

   // ==================== 2. 方向 C：实体键帽转盘 ====================

    public static void RenderTactileHardware(
        Radial3DRenderContext ctx,
        Func<(RadialRing Ring, int Index), UIElement?>? makeSlotIcon,
        Func<(RadialRing Ring, int Index), (bool HasAction, string Name, bool HasIcon, int SubActionCount)> slotInfo)
    {
        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        double cx = ctx.CenterX, cy = ctx.CenterY, R = ctx.WheelRadius;

   // 1) 一体哑光机壳（12px 实体底壁 + 底部防滑胶圈暗边 + 外凸 CNC 表圈 + 4 向定位刻度）
        var chassis = new Canvas { IsHitTestVisible = false };
        double wallH = Math.Clamp(12.0 * sc, 7.5, 15.0);

        chassis.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, R),
            Fill = pal.HardwareBezel,
            Stroke = pal.HardwareBevelHi,
            StrokeThickness = Math.Max(1.0, 1.4 * sc),
            Effect = pal.DeskShadow,
            IsHitTestVisible = false
        });
        chassis.Children.Add(new Path
        {
            Data = CreateExtrudedArcWallGeometry(cx, cy, R, wallH),
            Fill = pal.HardwareWall,
            IsHitTestVisible = false
        });
        chassis.Children.Add(new Path
        {
            Data = CreateArcStroke(cx, cy + wallH, R - 1.5 * sc, 6, 174),
            Stroke = pal.HardwareFootEdge,
            StrokeThickness = Math.Max(1.8, 2.3 * sc),
            IsHitTestVisible = false
        });
   // 表圈 12/3/6/9 蚀刻定位刻度（12 点位主题强调色）
        for (int t = 0; t < 4; t++)
        {
            double rad = (-90 + t * 90) * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            chassis.Children.Add(new Line
            {
                X1 = cx + cos * (R - 10 * sc),
                Y1 = cy + sin * (R - 10 * sc),
                X2 = cx + cos * (R - 3.5 * sc),
                Y2 = cy + sin * (R - 3.5 * sc),
                Stroke = t == 0 ? pal.HardwareLedOn : pal.HardwareTroughInner,
                StrokeThickness = (t == 0 ? 2.2 : 1.5) * sc,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            });
        }
   // CNC 铣出的深色底槽圆盘（所有键帽镶嵌其中）
        double troughR = R - Math.Clamp(9.2 * sc, 6.2, 11.5);
        chassis.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, troughR),
            Fill = pal.HardwareTrough,
            Stroke = pal.HardwareTroughInner,
            StrokeThickness = Math.Max(1.2, 1.6 * sc),
            IsHitTestVisible = false
        });
        ctx.Canvas.Children.Add(chassis);

   // 2) 独立实体键帽（带 3.5px 实体裙边 + 双曲率哑光顶面 + 物理主题强调色 LED 凹透镜微灯）
        var ringsOrder = new List<(RadialRing Ring, int Count, double RIn, double ROut, double Gap, double Cr)>();
        double gapBase = ctx.Theme.SectorGap * sc;
        if (ctx.ActionRingCount >= 3 && ctx.ThirdCount > 0)
            ringsOrder.Add((RadialRing.Third, ctx.ThirdCount, ctx.OuterOuterR, ctx.ThirdOuterR, Math.Min(gapBase, 3.0 * sc), Math.Min(ctx.Theme.CornerRadius * sc, 4.0 * sc)));
        ringsOrder.Add((RadialRing.Outer, ctx.OuterCount, ctx.InnerOuterR, ctx.OuterOuterR, gapBase + 0.6 * sc, Math.Min(ctx.Theme.CornerRadius * sc, 6.5 * sc)));
        ringsOrder.Add((RadialRing.Inner, RadialMenuConfig.InnerCount, ctx.HubR, ctx.InnerOuterR, gapBase + 0.8 * sc, Math.Min(ctx.Theme.CornerRadius * sc, 9.0 * sc)));

        double skirtH = Math.Clamp(3.4 * sc, 2.2, 4.5);
        foreach (var r in ringsOrder)
        {
            double step = 360.0 / r.Count;
            for (int i = 0; i < r.Count; i++)
            {
                double a0 = -90.0 - step / 2.0 + i * step;
                double a1 = a0 + step;
                double midDeg = (a0 + a1) * 0.5;
                double midR = (r.RIn + r.ROut) * 0.5;
                double gapDeg = (r.Gap / Math.Max(1.0, midR)) * (180.0 / Math.PI);
                double sa = a0 + gapDeg * 0.5, ea = a1 - gapDeg * 0.5;

                var info = slotInfo((r.Ring, i));
                var dSkirt = RadialSectorGeometry.Create(cx, cy + 1.2 * sc, sa, ea, r.RIn + 1.2 * sc, r.ROut - 1.2 * sc, "Original", 0, r.Cr);
                var dCap = RadialSectorGeometry.Create(cx, cy - skirtH * 0.55, sa, ea, r.RIn + 1.2 * sc, r.ROut - 1.2 * sc, "Original", 0, r.Cr);

                var slotShadow = new Path
                {
                    Data = dSkirt,
                    Fill = pal.HardwareSubSlotShadow,
                    IsHitTestVisible = false
                };
                var topPath = new Path
                {
                    Data = dCap,
                    Fill = r.Ring == RadialRing.Inner ? pal.HardwareKeyInner : pal.HardwareKeyOuter,
                    Stroke = pal.HardwareBevelHi,
                    StrokeThickness = Math.Max(1.0, 1.15 * sc),
                    IsHitTestVisible = false
                };
   // 键帽实体裙边底沿
                var wallFace = new Path
                {
                    Data = dSkirt,
                    Fill = pal.HardwareKeySkirt,
                    Stroke = pal.HardwareBevelLo,
                    StrokeThickness = 0.9,
                    IsHitTestVisible = false
                };

   // 物理凹透镜 LED 微灯珠（顺时针外角）
                double ledDeg = a1 - (a1 - a0) * 0.22;
                double ledRad = ledDeg * Math.PI / 180.0;
                double lx = cx + Math.Cos(ledRad) * (r.ROut - 7.5 * sc);
                double ly = cy + Math.Sin(ledRad) * (r.ROut - 7.5 * sc) - skirtH * 0.55;

                var ledHalo = new Ellipse
                {
                    Width = Math.Clamp(9.5 * sc, 7.0, 12.0),
                    Height = Math.Clamp(9.5 * sc, 7.0, 12.0),
                    Fill = pal.HardwareLedOn,
                    Opacity = 0.34,
                    Effect = pal.LedGlow,
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(ledHalo, lx - ledHalo.Width / 2);
                Canvas.SetTop(ledHalo, ly - ledHalo.Height / 2);

                double dotD = Math.Clamp(4.8 * sc, 3.6, 5.8);
                var ledDot = new Ellipse
                {
                    Width = dotD,
                    Height = dotD,
                    Fill = pal.HardwareLedOff,
                    Stroke = pal.HardwareBevelLo,
                    StrokeThickness = 0.55,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(ledDot, lx - dotD / 2);
                Canvas.SetTop(ledDot, ly - dotD / 2);

                var iconAndLabel = BuildSectorContentContainer(ctx, r.Ring, r.RIn, r.ROut, midDeg, info, makeSlotIcon != null ? makeSlotIcon((r.Ring, i)) : null, out var subDot, extraRadialOffset: -skirtH * 0.55);

                if (ctx.IsPreview)
                    AttachPreviewHit(topPath, r.Ring, i);

                var shift = ctx.IsPreview ? null : new TranslateTransform(0, 0);
                var host = new Canvas { RenderTransform = shift };
                host.Children.Add(slotShadow);
                host.Children.Add(wallFace);
                host.Children.Add(topPath);
                host.Children.Add(ledHalo);
                host.Children.Add(ledDot);
                if (iconAndLabel is not null) host.Children.Add(iconAndLabel);
                host.IsHitTestVisible = ctx.IsPreview;

                ctx.Canvas.Children.Add(host);

                ctx.Sectors[(r.Ring, i)] = new Sector3DVisual
                {
                    Ring = r.Ring,
                    Index = i,
                    InnerRadius = r.RIn,
                    OuterRadius = r.ROut,
                    StartDeg = a0,
                    EndDeg = a1,
                    MidDeg = midDeg,
                    BaseElevationZ = 0,
                    HasAction = info.HasAction,
                    TopFace = topPath,
                    WallFace = wallFace,
                    LedHalo = ledHalo,
                    LedDot = ledDot,
                    ShiftTransform = shift,
                    LabelText = FindLabelInContainer(iconAndLabel),
                    SubDot = subDot
                };
            }
        }

   // 3) 车削同心铝微凹 Hub 旋钮窝心
        RenderHardwareHub(ctx, cx, cy, ctx.HubR + 2 * sc);
    }

    private static void RenderHardwareHub(Radial3DRenderContext ctx, double cx, double cy, double r)
    {
        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        var g = new Canvas { IsHitTestVisible = false };
        g.Children.Add(new Path { Data = FreezeEllipse(cx, cy, r + 2 * sc), Fill = pal.HardwareTroughInner, IsHitTestVisible = false });
        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, r),
            Fill = pal.HardwareHub,
            Stroke = pal.HardwareBevelHi,
            StrokeThickness = Math.Max(1.1, 1.4 * sc),
            Effect = pal.ElevShadow,
            IsHitTestVisible = false
        });
   // 车削同心金属暗纹
        foreach (double off in new[] { 5.0, 10.0, 15.0 })
        {
            double rr = r - off * sc;
            if (rr > 4)
            {
                g.Children.Add(new Path
                {
                    Data = FreezeEllipse(cx, cy, rr),
                    Stroke = pal.HardwareBevelLo,
                    StrokeThickness = 0.65,
                    Opacity = 0.45,
                    IsHitTestVisible = false
                });
            }
        }
        g.Children.Add(new Path
        {
            Data = FreezeEllipse(cx, cy, Math.Max(2.2, 3.3 * sc)),
            Fill = pal.HardwareLedOn,
            Opacity = 0.85,
            IsHitTestVisible = false
        });
        ctx.Canvas.Children.Add(g);
    }

   // ==================== 3. 方向 B：微倾透视全息转盘 ====================

   /// <summary>
   /// 将归一化光标偏移 (nx, ny ∈ [-1, 1]) 映射为微倾透视全息盘的平滑 3D 视差矩阵变换（俯仰 + 偏航 + 微移）。
   /// 纯 GPU MatrixTransform 零重建，不触发视觉树清空或闪烁。
   /// </summary>
    public static Matrix ComputeHoloParallaxMatrix(
        double cx, double cy, double basePitchDeg, double baseYawDeg,
        double nx, double ny, double sizeScale)
    {
        nx = Math.Clamp(nx, -1.0, 1.0);
        ny = Math.Clamp(ny, -1.0, 1.0);
        double sc = Math.Clamp(sizeScale, 0.55, 1.6);

   // 俯仰角（上移→盘面后仰变扁，下移→盘面前倾更舒展）与偏航角（顶边朝光标方向转动，带 3D 透视收缩防越界）
        double pitchDeg = Math.Clamp(basePitchDeg - ny * 9.0, 15.0, 38.0);
        double shrink = 1.0 - 0.04 * (nx * nx + ny * ny);

        double scaleY = (Math.Cos(pitchDeg * Math.PI / 180.0) / Math.Cos(basePitchDeg * Math.PI / 180.0)) * shrink;
        double scaleX = (1.0 - Math.Abs(nx) * 0.05) * shrink;
   // 屏幕 Y 向下为正：光标在右（nx>0）时顶部(y<0)右移、底部(y>0)左移 → skewX < 0，盘面自然转向光标
        double skewX = -nx * 0.115;
        double skewY = ny * 0.032;
        double tx = nx * 4.5 * sc;
        double ty = ny * 2.5 * sc;

   // 围绕盘面中心 (cx, cy) 变换：x' = cx + tx + (x-cx)*scaleX + (y-cy)*skewX
        double offsetX = cx + tx - cx * scaleX - cy * skewX;
        double offsetY = cy + ty - cx * skewY - cy * scaleY;
        return new Matrix(scaleX, skewY, skewX, scaleY, offsetX, offsetY);
    }

   /// <summary>将屏幕坐标逆变换回全息 3D 舞台局部坐标，确保视差微倾时命中检测指哪打哪。</summary>
    public static Point InvertHoloStagePoint(Matrix m, Point screenPt)
    {
        if (m.IsIdentity) return screenPt;
        double det = m.M11 * m.M22 - m.M12 * m.M21;
        if (Math.Abs(det) < 1e-6) return screenPt;
        double rx = screenPt.X - m.OffsetX;
        double ry = screenPt.Y - m.OffsetY;
        return new Point(
            (m.M22 * rx - m.M21 * ry) / det,
            (-m.M12 * rx + m.M11 * ry) / det);
    }

    public static void RenderTiltedHolo(
        Radial3DRenderContext ctx,
        Func<(RadialRing Ring, int Index), UIElement?>? makeSlotIcon,
        Func<(RadialRing Ring, int Index), (bool HasAction, string Name, bool HasIcon, int SubActionCount)> slotInfo)
    {
        var pal = ctx.Palette;
        var cam = ctx.HoloCamera;
        double sc = pal.SizeScale;
        double R = ctx.WheelRadius;

   // 独立全息 3D 舞台容器：挂接零重建 GPU MatrixTransform 供视差微倾实时驱动
        var stage = new Canvas { IsHitTestVisible = ctx.IsPreview };
        var stageTransform = new MatrixTransform(Matrix.Identity);
        stage.RenderTransform = stageTransform;
        ctx.HoloStageRoot = stage;
        ctx.HoloStageTransform = stageTransform;
        ctx.HoloStageCenterX = ctx.CenterX;
        ctx.HoloStageCenterY = ctx.CenterY;
        ctx.Canvas.Children.Add(stage);

   // 1) 桌面投影 + 底部焦散光环 + 15px 厚 3D 透视光学玻璃底盘
        var deskLayer = new Canvas { IsHitTestVisible = false };
        var shadowPoly = RadialHoloGeometry.SampleCircle(R + 8 * sc, 48);
        deskLayer.Children.Add(new Path
        {
            Data = BuildProjectedPolygonPath(shadowPoly, cam, -28 * sc),
            Fill = FreezeColor(pal.HoloDeskShadow),
            RenderTransform = new TranslateTransform(0, 16 * sc),
            IsHitTestVisible = false
        });
   // 光学玻璃底盘厚柱（z = -15..0，带背面剔除可见侧壁）与同色系贴合底缘光学微光
        double baseDepth = Math.Clamp(15.0 * sc, 9.0, 19.0);
        deskLayer.Children.Add(new Path
        {
            Data = BuildProjectedPolygonPath(RadialHoloGeometry.SampleCircle(R + 2.5 * sc, 48), cam, -baseDepth),
            Stroke = FreezeColor(pal.HoloCaustic),
            StrokeThickness = Math.Max(0.9, 1.1 * sc),
            IsHitTestVisible = false
        });
        stage.Children.Add(deskLayer);

        var basePoly = RadialHoloGeometry.SampleCircle(R, 52);
        AddHoloPrism(
            stage, basePoly, cam, -baseDepth, 0,
            wallLit: pal.HoloBaseWallLit,
            wallDark: pal.HoloBaseWallDark,
            topColor: pal.HoloBaseTop,
            topStroke: pal.HoloBaseStroke,
            topStrokeW: Math.Max(1.0, 1.15 * sc),
            wallStroke: WithAlphaColor(pal.HoloBaseStroke, 0x55));

   // 同心光学标尺圈
        foreach (double rr in new[] { ctx.InnerOuterR, ctx.OuterOuterR, ctx.ThirdOuterR })
        {
            if (rr > ctx.HubR && rr <= ctx.ThirdOuterR + 1)
            {
                stage.Children.Add(new Path
                {
                    Data = BuildProjectedPolygonPath(RadialHoloGeometry.SampleCircle(rr, 48), cam, 0.5),
                    Stroke = FreezeColor(pal.HoloRingGuide),
                    StrokeThickness = 0.85,
                    IsHitTestVisible = false
                });
            }
        }

   // 2) 收集全部 3D 块体（各圈扇片多面体 + 中心全息旋钮），按深度从远到近排序（Painter's Algorithm）
        var ringsOrder = new List<(RadialRing Ring, int Count, double RIn, double ROut, double BaseZ)>();
        if (ctx.ActionRingCount >= 3 && ctx.ThirdCount > 0)
            ringsOrder.Add((RadialRing.Third, ctx.ThirdCount, ctx.OuterOuterR, ctx.ThirdOuterR, 1.0 * sc));
        ringsOrder.Add((RadialRing.Outer, ctx.OuterCount, ctx.InnerOuterR, ctx.OuterOuterR, 6.0 * sc));
        ringsOrder.Add((RadialRing.Inner, RadialMenuConfig.InnerCount, ctx.HubR, ctx.InnerOuterR, 13.0 * sc));

        var blocks = new List<(double Depth, Action RenderPrism, Action RenderOverlay)>();

   // 中心全息旋钮块（ZIndex=20，位于扇片之上、文字叠层之下）
        var hubCenterP = cam.Project(0, 0, 17 * sc);
        var hubPoly = RadialHoloGeometry.SampleCircle(ctx.HubR + 4 * sc, 24);
        blocks.Add(((hubCenterP.Depth + 1.0, (Action)(() =>
        {
            var hubHost = new Canvas { IsHitTestVisible = false };
            Panel.SetZIndex(hubHost, 20);
            AddHoloPrism(
                hubHost, hubPoly, cam, 2 * sc, 17 * sc,
                wallLit: pal.HoloHubWallLit,
                wallDark: pal.HoloHubWallDark,
                topColor: pal.HoloHubTop,
                topStroke: pal.HoloBaseStroke,
                topStrokeW: Math.Max(1.2, 1.6 * sc),
                wallStroke: null);
            hubHost.Children.Add(new Path
            {
                Data = FreezeEllipse(hubCenterP.X, hubCenterP.Y, Math.Max(2.6, 3.8 * sc * hubCenterP.Scale)),
                Fill = pal.IndicatorBrush,
                Effect = pal.LedGlow,
                IsHitTestVisible = false
            });
            stage.Children.Add(hubHost);
        }), (Action)(() => { }))));

        double gapBase = ctx.Theme.SectorGap * sc;
        foreach (var r in ringsOrder)
        {
            double step = 360.0 / r.Count;
            double gapPx = r.Ring == RadialRing.Third ? Math.Min(gapBase, 2.4 * sc) : gapBase;
            for (int i = 0; i < r.Count; i++)
            {
                double a0 = -90.0 - step / 2.0 + i * step;
                double a1 = a0 + step;
                double midDeg = (a0 + a1) * 0.5;
                double midRad = midDeg * Math.PI / 180.0;
                double midR = (r.RIn + r.ROut) * 0.5;
                double gapDeg = (gapPx / Math.Max(1.0, midR)) * (180.0 / Math.PI);
                double sa = a0 + gapDeg * 0.5, ea = a1 - gapDeg * 0.5;

                var polyUV = RadialHoloGeometry.SampleAnnularSector(r.RIn + 1.0 * sc, r.ROut - 1.0 * sc, sa, ea, 4);
                var info = slotInfo((r.Ring, i));
                var centerP = cam.Project(Math.Cos(midRad) * midR, Math.Sin(midRad) * midR, r.BaseZ);

   // 棱柱宿主：悬停沿法线拔高 +16 时仅局部更新侧壁并原位保留 TopFace
                var prismHost = new Canvas { IsHitTestVisible = ctx.IsPreview };
                double zTopLocal = r.BaseZ;
                double zBotLocal = Math.Max(0.0, r.BaseZ - 6.5 * sc);
                Color topCol = info.HasAction
                    ? (r.Ring == RadialRing.Inner ? pal.HoloSectorTopInner : r.Ring == RadialRing.Outer ? pal.HoloSectorTopOuter : pal.HoloSectorTopThird)
                    : pal.HoloSectorTopEmpty;

                var topPath = DrawHoloSectorPrism(
                    prismHost, polyUV, cam, zBotLocal, zTopLocal,
                    pal.HoloSectorWallLit, pal.HoloSectorWallDark,
                    topCol, pal.HoloSectorStroke, Math.Max(0.9, 1.0 * sc), null,
                    r.Ring, i, ctx.IsPreview);

                stage.Children.Add(prismHost);

                ctx.Sectors[(r.Ring, i)] = new Sector3DVisual
                {
                    Ring = r.Ring,
                    Index = i,
                    InnerRadius = r.RIn,
                    OuterRadius = r.ROut,
                    StartDeg = a0,
                    EndDeg = a1,
                    MidDeg = midDeg,
                    BaseElevationZ = r.BaseZ,
                    HasAction = info.HasAction,
                    TopFace = topPath,
                    HoloPrismHost = prismHost,
                    HoloPolyUV = polyUV
                };

   // 正向 2D 锐利图标与文字（绘制在顶层 overlay，不随透视拉扁；预览模式改由 GroupManageWindow 统一挂接可热更新元素）
                if (!ctx.IsPreview || ctx.ShowLabels)
                {
                    var capturedRing = r.Ring;
                    var capturedIndex = i;
                    var capturedInfo = info;
                    var capturedMidRad = midRad;
                    var capturedMidR = midR;
                    var capturedROut = r.ROut;
                    var capturedCenterP = centerP;
                    var capturedIcon = makeSlotIcon != null ? makeSlotIcon((r.Ring, i)) : null;
                    blocks.Add(((centerP.Depth - 0.5, (Action)(() => { }), (Action)(() =>
                    {
                        if (ctx.HoloOverlayLayer is null || !capturedInfo.HasAction) return;
                        var slotOverlay = new Canvas { IsHitTestVisible = false };
                        var ovShift = new TranslateTransform(0, 0);
                        slotOverlay.RenderTransform = ovShift;
                        ctx.HoloOverlayShifts[(capturedRing, capturedIndex)] = ovShift;
                        ctx.HoloOverlayLayer.Children.Add(slotOverlay);
                        AddHoloSectorOverlay(slotOverlay, ctx, capturedRing, capturedMidRad, capturedMidR, capturedROut, zTopLocal, capturedCenterP, capturedInfo, capturedIcon, elevated: false);
                    }))));
                }
            }
        }

   // 预留顶层 2D 正向图标与标签容器（ZIndex=30，确保始终浮在拔高扇片之上）
        var overlay = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(overlay, 30);
        ctx.HoloOverlayLayer = overlay;

   // 按深度排序绘制全部 3D 棱柱
        blocks.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        foreach (var b in blocks) b.RenderPrism();

   // 把正向 2D 图标/标签层放在 3D 棱柱最上方
        stage.Children.Add(overlay);
        foreach (var b in blocks) b.RenderOverlay();
    }

    internal static Path DrawHoloSectorPrism(
        Panel host,
        IReadOnlyList<(double U, double V)> polyUV,
        HoloCamera cam,
        double zBot, double zTop,
        Color wallLit, Color wallDark,
        Color topColor, Color topStroke, double topStrokeW,
        Color? wallStroke,
        RadialRing ring, int index, bool enableHit,
        Path? reuseTopPath = null)
    {
   // 原位保留 reuseTopPath，绝不从 host.Children 摘除，防止预览模式 MouseEnter 重建时丢失命中与事件或触发意外 MouseLeave
        if (reuseTopPath is not null && host.Children.Contains(reuseTopPath))
        {
            while (host.Children.Count > 1)
                host.Children.RemoveAt(0);
        }
        else
        {
            host.Children.Clear();
        }

        AddHoloPrism(host, polyUV, cam, zBot, zTop, wallLit, wallDark, topColor, topStroke, topStrokeW, wallStroke, out var topPath, reuseTopPath);
        if (enableHit)
            AttachPreviewHit(topPath, ring, index);
        return topPath;
    }

    internal static void AddHoloPrism(
        Panel host,
        IReadOnlyList<(double U, double V)> polyUV,
        HoloCamera cam,
        double zBot, double zTop,
        Color wallLit, Color wallDark,
        Color topColor, Color topStroke, double topStrokeW,
        Color? wallStroke)
        => AddHoloPrism(host, polyUV, cam, zBot, zTop, wallLit, wallDark, topColor, topStroke, topStrokeW, wallStroke, out _);

    internal static void AddHoloPrism(
        Panel host,
        IReadOnlyList<(double U, double V)> polyUV,
        HoloCamera cam,
        double zBot, double zTop,
        Color wallLit, Color wallDark,
        Color topColor, Color topStroke, double topStrokeW,
        Color? wallStroke,
        out Path topPath,
        Path? reuseTopPath = null)
    {
        int n = polyUV.Count;
        var topP = new HoloPoint2D[n];
        var botP = new HoloPoint2D[n];
        for (int i = 0; i < n; i++)
        {
            topP[i] = cam.Project(polyUV[i].U, polyUV[i].V, zTop);
            botP[i] = cam.Project(polyUV[i].U, polyUV[i].V, zBot);
        }

        bool keepTopAtEnd = reuseTopPath is not null && host.Children.Contains(reuseTopPath);

   // 背面剔除可见侧壁
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            if (!RadialHoloGeometry.TryEvaluateWall(
                    botP[i], botP[j], topP[j],
                    polyUV[i].U, polyUV[i].V, polyUV[j].U, polyUV[j].V,
                    out double light))
            {
                continue;
            }

            var wallGeo = new PathGeometry { Figures = { CreateQuadFigure(botP[i], botP[j], topP[j], topP[i]) } };
            wallGeo.Freeze();
            Color wc = light > 0 ? wallLit : wallDark;
            var wallPath = new Path
            {
                Data = wallGeo,
                Fill = FreezeColor(wc),
                Stroke = wallStroke.HasValue ? FreezeColor(wallStroke.Value) : null,
                StrokeThickness = wallStroke.HasValue ? 0.65 : 0,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            if (keepTopAtEnd)
                host.Children.Insert(host.Children.Count - 1, wallPath);
            else
                host.Children.Add(wallPath);
        }

        var topFig = new PathFigure { StartPoint = new Point(topP[0].X, topP[0].Y), IsClosed = true, IsFilled = true };
        for (int i = 1; i < n; i++)
            topFig.Segments.Add(new LineSegment(new Point(topP[i].X, topP[i].Y), true));
        var topGeo = new PathGeometry { Figures = { topFig } };
        topGeo.Freeze();

        if (reuseTopPath is not null)
        {
            reuseTopPath.Data = topGeo;
            reuseTopPath.Fill = FreezeColor(topColor);
            reuseTopPath.Stroke = FreezeColor(topStroke);
            reuseTopPath.StrokeThickness = topStrokeW;
            reuseTopPath.StrokeLineJoin = PenLineJoin.Round;
            if (!keepTopAtEnd)
                host.Children.Add(reuseTopPath);
            topPath = reuseTopPath;
        }
        else
        {
            topPath = new Path
            {
                Data = topGeo,
                Fill = FreezeColor(topColor),
                Stroke = FreezeColor(topStroke),
                StrokeThickness = topStrokeW,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            host.Children.Add(topPath);
        }
    }

    private static void AddHoloSectorOverlay(
        Canvas overlay,
        Radial3DRenderContext ctx,
        RadialRing ring,
        double midRad, double midR, double rOut, double zTop,
        HoloPoint2D centerP,
        (bool HasAction, string Name, bool HasIcon, int SubActionCount) info,
        UIElement? iconEl,
        bool elevated)
    {
        var cam = ctx.HoloCamera;
        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        double ux = Math.Cos(midRad), uy = Math.Sin(midRad);

        bool isThird = ring == RadialRing.Third;
        bool showLabel = ctx.ShowLabels && !(ctx.HideLabelIfIcon && info.HasIcon);
        int slotCount = ring == RadialRing.Inner
            ? RadialMenuConfig.InnerCount
            : (ring == RadialRing.Outer ? Math.Max(8, ctx.OuterCount) : Math.Max(8, ctx.ThirdCount));
        double spanRad = 2.0 * Math.PI / slotCount;
        double baseIcon = isThird ? 12.5 : (ring == RadialRing.Inner ? 18.0 : 16.0);
        double iconSize = Math.Clamp(baseIcon * sc * centerP.Scale, 10.0, 26.0);

        double offV = ctx.OuterTextLayout
            ? (showLabel ? (isThird ? -5.8 * sc : -8.5 * sc) : 0.0)
            : (showLabel ? (isThird ? -4.5 * sc : -5.8 * sc) : 0.0);
        var ip = cam.Project(ux * (midR + offV), uy * (midR + offV), zTop + 1.0);

        if (iconEl is not null)
        {
            iconEl.IsHitTestVisible = false;
            PlaceCentered(overlay, iconEl, ip.X, ip.Y, iconSize);
        }
        else if (!string.IsNullOrEmpty(info.Name))
        {
            AddFirstCharBadge(overlay, ip.X, ip.Y, iconSize, info.Name, pal.BadgeBg, pal.BadgeText);
        }
        if (info.SubActionCount > 0)
            AddSubActionBadge(overlay, ip.X, ip.Y, iconSize, info.SubActionCount, sc);

        if (showLabel && !string.IsNullOrEmpty(info.Name))
        {
            double fontSz = Math.Clamp((isThird ? 8.8 : (ring == RadialRing.Inner ? 10.5 : 9.5)) * sc * centerP.Scale, 7.8, 12.0);
            if (ctx.OuterTextLayout)
            {
                double labelROffset = isThird ? 9.5 * sc : 12.5 * sc;
                var lp = cam.Project(ux * (midR + labelROffset), uy * (midR + labelROffset), zTop + 1.0);
                double chordAtLabel = 2.0 * (midR + labelROffset) * Math.Sin(spanRad * 0.5);
                double maxBox = (ring == RadialRing.Inner ? 58.0 : (ring == RadialRing.Outer ? 48.0 : 44.0)) * sc * centerP.Scale;
                double boxW = Math.Clamp(chordAtLabel * 0.84 * centerP.Scale, 24.0 * sc * centerP.Scale, maxBox);
                double midDeg = midRad * 180.0 / Math.PI;
                double rot = NormalizeTangentRotation(midDeg + 90.0);
                var tb = CreateTangentLabel(info.Name, fontSz, boxW, elevated ? pal.TextHover : pal.TextNormal, elevated, lp.X, lp.Y, rot);
                overlay.Children.Add(tb);
            }
            else
            {
   // 取消勾选「文字显示在外层较宽处」：水平文字直接置于图标下方
                double chordAtMid = 2.0 * midR * Math.Sin(spanRad * 0.5);
                double maxBox = (ring == RadialRing.Inner ? 72.0 : (ring == RadialRing.Outer ? 56.0 : 48.0)) * sc * centerP.Scale;
                double boxW = Math.Clamp(chordAtMid * 0.76 * centerP.Scale, 28.0 * sc * centerP.Scale, maxBox);
                double lx = ip.X;
                double ly = ip.Y + iconSize * 0.5 + 2.0 * sc + fontSz * 0.62;
                var tb = CreateTangentLabel(info.Name, fontSz, boxW, elevated ? pal.TextHover : pal.TextNormal, elevated, lx, ly, 0.0);
                overlay.Children.Add(tb);
            }
        }
    }

   // ==================== 扇区状态切换（高亮 / 预压 / 法线拔高 + 短促物理动效） ====================

    public static void ApplySectorState(Radial3DRenderContext ctx, RadialRing ring, int index, Sector3DState state, bool animate = true, bool? hasActionOverride = null)
    {
        if (!ctx.Sectors.TryGetValue((ring, index), out var vis)) return;
        if (hasActionOverride.HasValue) vis.HasAction = hasActionOverride.Value;
        var pal = ctx.Palette;
        double sc = pal.SizeScale;

        if (ctx.Style == Radial3DStyle.MachinedDeck)
        {
            bool active = state is Sector3DState.Hovered or Sector3DState.DragOver or Sector3DState.Docked;
            vis.TopFace.Fill = active
                ? pal.MachinedHover
                : (vis.HasAction
                    ? (ring == RadialRing.Inner ? pal.MachinedInner : ring == RadialRing.Outer ? pal.MachinedOuter : pal.MachinedThird)
                    : pal.MachinedEmpty);
            vis.TopFace.Stroke = active
                ? pal.MachinedStrokeHover
                : (vis.HasAction ? pal.MachinedStroke : pal.MachinedStrokeEmpty);
            vis.TopFace.StrokeThickness = active ? Math.Max(1.5, 1.9 * sc) : Math.Max(1.0, ctx.Theme.StrokeWidth * sc);
            vis.TopFace.Effect = state is Sector3DState.Hovered or Sector3DState.DragOver
                ? pal.HoverShadow
                : (ring == RadialRing.Inner ? pal.ElevShadow : null);

            if (vis.BevelFace is not null)
                vis.BevelFace.Stroke = active ? pal.MachinedBevelHover : pal.MachinedBevel;
            if (vis.SheenFace is not null)
                vis.SheenFace.Visibility = state is Sector3DState.Hovered or Sector3DState.DragOver ? Visibility.Visible : Visibility.Collapsed;

            if (vis.LabelText is not null)
                vis.LabelText.Foreground = active ? pal.TextHover : pal.TextNormal;

            if (vis.ShiftTransform is not null)
            {
                double targetY = state switch
                {
                    Sector3DState.Hovered or Sector3DState.DragOver => -(vis.BaseElevationZ + 4.8 * sc),
                    Sector3DState.Docked => 1.4 * sc,
                    _ => -vis.BaseElevationZ
                };
                AnimateShiftY(vis.ShiftTransform, targetY, animate, 105, bouncy: true);
            }
        }
        else if (ctx.Style == Radial3DStyle.TactileHardware)
        {
            bool pressed = state is Sector3DState.Hovered or Sector3DState.DragOver or Sector3DState.Docked;
            vis.TopFace.Fill = state == Sector3DState.Docked
                ? pal.HardwareKeyActive
                : (pressed
                    ? pal.HardwareKeyHover
                    : (ring == RadialRing.Inner ? pal.HardwareKeyInner : pal.HardwareKeyOuter));
            vis.TopFace.Stroke = pressed ? pal.HardwareLedOn : pal.HardwareBevelHi;
            vis.TopFace.StrokeThickness = pressed ? Math.Max(1.3, 1.6 * sc) : Math.Max(1.0, 1.15 * sc);

   // 物理 LED 微灯点亮
            if (vis.LedDot is not null)
                vis.LedDot.Fill = pressed ? pal.HardwareLedOn : pal.HardwareLedOff;
            if (vis.LedHalo is not null)
                vis.LedHalo.Visibility = pressed ? Visibility.Visible : Visibility.Collapsed;

            if (vis.LabelText is not null)
                vis.LabelText.Foreground = pressed ? pal.TextHover : pal.TextNormal;

   // 半程预压下沉手感（+2.4px）
            if (vis.ShiftTransform is not null)
            {
                double targetY = pressed ? 2.4 * sc : 0.0;
                AnimateShiftY(vis.ShiftTransform, targetY, animate, 80, bouncy: false);
            }
        }
        else if (ctx.Style == Radial3DStyle.TiltedHolo)
        {
            bool elevated = state is Sector3DState.Hovered or Sector3DState.DragOver or Sector3DState.Docked;
            if (vis.HoloPrismHost is null || vis.HoloPolyUV is null) return;

            double zTop = vis.BaseElevationZ + (elevated ? 16.0 * sc : 0.0);
            double zBot = Math.Max(0.0, vis.BaseElevationZ - (elevated ? 8.0 * sc : 6.0 * sc));

            Color topColor = elevated
                ? pal.HoloSectorHoverTop
                : (vis.HasAction
                    ? (ring == RadialRing.Inner ? pal.HoloSectorTopInner : ring == RadialRing.Outer ? pal.HoloSectorTopOuter : pal.HoloSectorTopThird)
                    : pal.HoloSectorTopEmpty);
            Color strokeColor = elevated ? pal.HoloSectorHoverStroke : pal.HoloSectorStroke;
            Color wLit = elevated ? pal.HoloSectorHoverWallLit : pal.HoloSectorWallLit;
            Color wDark = elevated ? pal.HoloSectorHoverWallDark : pal.HoloSectorWallDark;

            DrawHoloSectorPrism(
                vis.HoloPrismHost, vis.HoloPolyUV, ctx.HoloCamera,
                zBot, zTop, wLit, wDark, topColor, strokeColor,
                elevated ? Math.Max(1.5, 1.8 * sc) : Math.Max(0.9, 1.0 * sc),
                elevated ? WithAlphaColor(pal.HoloSectorHoverStroke, 0x90) : WithAlphaColor(pal.HoloSectorStroke, 0x40),
                ring, index, ctx.IsPreview, reuseTopPath: vis.TopFace);

            Panel.SetZIndex(vis.HoloPrismHost, elevated ? 15 : 0);

   // 同步把该扇片的正向 2D 图标/标签沿法线投影抬升（视觉上紧跟扇片拔高 +16）
            if (ctx.HoloOverlayShifts.TryGetValue((ring, index), out var ovShift))
            {
                double midRad = vis.MidDeg * Math.PI / 180.0;
                double midR = (vis.InnerRadius + vis.OuterRadius) * 0.5;
                var p0 = ctx.HoloCamera.Project(Math.Cos(midRad) * midR, Math.Sin(midRad) * midR, vis.BaseElevationZ);
                var p1 = ctx.HoloCamera.Project(Math.Cos(midRad) * midR, Math.Sin(midRad) * midR, zTop);
                double dy = p1.Y - p0.Y;
                if (animate && Math.Abs(dy) > 0.5)
                {
                    var anim = new DoubleAnimation(dy, TimeSpan.FromMilliseconds(95))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    ovShift.BeginAnimation(TranslateTransform.YProperty, anim, HandoffBehavior.SnapshotAndReplace);
                }
                else
                {
                    ovShift.BeginAnimation(TranslateTransform.YProperty, null);
                    ovShift.Y = dy;
                }
            }

            if (elevated) ctx.HoloElevated = (ring, index);
            else if (ctx.HoloElevated == (ring, index)) ctx.HoloElevated = null;
        }
    }

    private static void AnimateShiftY(TranslateTransform tt, double toY, bool animate, int ms, bool bouncy)
    {
        if (!animate || Math.Abs(tt.Y - toY) < 0.2)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            tt.Y = toY;
            return;
        }
        var anim = new DoubleAnimation(toY, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = bouncy
                ? new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }
                : new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        tt.BeginAnimation(TranslateTransform.YProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

   // ==================== 内部辅助 ====================

    internal static UIElement? BuildSectorContentContainer(
        Radial3DRenderContext ctx,
        RadialRing ring,
        double rIn, double rOut, double midDeg,
        (bool HasAction, string Name, bool HasIcon, int SubActionCount) info,
        UIElement? iconEl,
        out Path? subDot,
        double extraRadialOffset = 0)
    {
        subDot = null;
   // 预览模式由 GroupManageWindow.Render3DPreviewSlotContent 唯一挂接可热更新的图标/文字/子动作标记，
   // 避免在扇区内部 host.Children 中残留一份无法被清空/拖走删除的静态副本图标。
        if (!info.HasAction || (ctx.IsPreview && !ctx.ShowLabels)) return null;

        var pal = ctx.Palette;
        double sc = pal.SizeScale;
        double ringW = Math.Max(12, rOut - rIn);
        double midRad = midDeg * Math.PI / 180.0;
        double ux = Math.Cos(midRad), uy = Math.Sin(midRad);
        double midR = (rIn + rOut) * 0.5 + extraRadialOffset;
        double sx = ctx.CenterX + ux * midR;
        double sy = ctx.CenterY + uy * midR;

        bool isThird = ring == RadialRing.Third;
        bool showLabel = ctx.ShowLabels && !(ctx.HideLabelIfIcon && info.HasIcon);
        int slotCount = ring == RadialRing.Inner
            ? RadialMenuConfig.InnerCount
            : (ring == RadialRing.Outer ? Math.Max(8, ctx.OuterCount) : Math.Max(8, ctx.ThirdCount));
        double spanRad = 2.0 * Math.PI / slotCount;
        double iconSize = Math.Clamp((isThird ? 13.5 : (ring == RadialRing.Inner ? 19.0 : 16.5)) * sc, 11.0, 26.0);
        double fontSize = Math.Clamp(ringW * (isThird ? 0.175 : 0.20), 8.5, 10.5);

        var container = new Canvas { IsHitTestVisible = false };
        double textLine = showLabel ? (fontSize * 1.45) : 0;

        double ix, iy;
        if (ctx.OuterTextLayout)
        {
            double stackH = showLabel ? (iconSize + 2 * sc + textLine) : iconSize;
            ix = sx + ux * (-stackH / 2 + iconSize / 2);
            iy = sy + uy * (-stackH / 2 + iconSize / 2);
        }
        else
        {
   // 取消勾选「文字显示在外层较宽处」：图标居中略偏上，文字水平置于图标下方
            double upShift = showLabel ? (textLine * 0.42) : 0.0;
            ix = sx + ux * (-upShift);
            iy = sy + uy * (-upShift);
        }

        if (iconEl is not null)
        {
            iconEl.IsHitTestVisible = false;
            PlaceCentered(container, iconEl, ix, iy, iconSize);
        }
        else if (!string.IsNullOrEmpty(info.Name))
        {
            AddFirstCharBadge(container, ix, iy, iconSize, info.Name, pal.BadgeBg, pal.BadgeText);
        }
        if (info.SubActionCount > 0)
            AddSubActionBadge(container, ix, iy, iconSize, info.SubActionCount, sc);

        if (showLabel && !string.IsNullOrEmpty(info.Name))
        {
            if (ctx.OuterTextLayout)
            {
                double stackH = iconSize + 2 * sc + textLine;
                double labelShift = -stackH / 2 + iconSize + 2 * sc + textLine / 2;
                double lx = sx + ux * labelShift;
                double ly = sy + uy * labelShift;
                double chordAtLabel = 2.0 * (midR + labelShift) * Math.Sin(spanRad * 0.5);
                double maxBox = (ring == RadialRing.Inner ? 54.0 : (ring == RadialRing.Outer ? 44.0 : 40.0)) * sc;
                double boxW = Math.Clamp(chordAtLabel * 0.84, 24.0 * sc, maxBox);
                double rot = NormalizeTangentRotation(midDeg + 90.0);
                var tb = CreateTangentLabel(info.Name, fontSize, boxW, pal.TextNormal, false, lx, ly, rot);
                container.Children.Add(tb);
            }
            else
            {
                double chordAtMid = 2.0 * midR * Math.Sin(spanRad * 0.5);
                double maxBox = (ring == RadialRing.Inner ? 72.0 : (ring == RadialRing.Outer ? 56.0 : 48.0)) * sc;
                double boxW = Math.Clamp(chordAtMid * 0.76, 28.0 * sc, maxBox);
                double lx = ix;
                double ly = iy + iconSize * 0.5 + 2.0 * sc + textLine * 0.45;
                var tb = CreateTangentLabel(info.Name, fontSize, boxW, pal.TextNormal, false, lx, ly, 0.0);
                container.Children.Add(tb);
            }
        }

        return container;
    }

    /// <summary>
    /// 在含子动作的动作图标右上角加一个小号橙色 +N 角标（仅显示，不参与命中测试）。
    /// 弹出轮盘与 3D 渲染器共用，保证三种 3D 样式和经典 2D 样式的提示一致。
    /// </summary>
    internal static void AddSubActionBadge(
        Canvas canvas, double iconCenterX, double iconCenterY, double iconSize, int subCount, double scale)
    {
        if (subCount <= 0) return;
        double h = Math.Clamp(14.0 * scale, 12.0, 16.0);
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0x00, 0x00)),
            BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(h / 2),
            MinWidth = h,
            Height = h,
            Padding = new Thickness(2.5, 0, 2.5, 0),
            Opacity = 0.78,
            IsHitTestVisible = false
        };
        badge.Child = new TextBlock
        {
            Text = "+" + subCount,
            FontSize = Math.Clamp(h * 0.55, 8.0, 9.5),
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(badge, iconCenterX + iconSize / 2 - h * 0.375);
        Canvas.SetTop(badge, iconCenterY - iconSize / 2 - h * 0.55);
        Panel.SetZIndex(badge, 60);
        canvas.Children.Add(badge);
    }

    internal static void PlaceCentered(Canvas canvas, UIElement el, double cx, double cy, double size)
    {
        if (el is FrameworkElement fe)
        {
            fe.Width = size;
            fe.Height = size;
        }
        Canvas.SetLeft(el, cx - size / 2);
        Canvas.SetTop(el, cy - size / 2);
        canvas.Children.Add(el);
    }

    internal static void AddFirstCharBadge(Canvas canvas, double cx, double cy, double size, string name, Brush bg, Brush fg)
    {
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = bg,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = FirstCharConverter.GetFirstChar(name),
                Foreground = fg,
                FontSize = Math.Max(9, size * 0.5),
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            }
        };
        Canvas.SetLeft(badge, cx - size / 2);
        Canvas.SetTop(badge, cy - size / 2);
        canvas.Children.Add(badge);
    }

    internal static TextBlock CreateTangentLabel(
        string text, double fontSize, double boxW, Brush fg, bool bold,
        double cx, double cy, double rotateDeg, bool hitTest = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = fg,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            Width = boxW,
            IsHitTestVisible = hitTest,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = Math.Abs(rotateDeg) > 0.5 ? new RotateTransform(rotateDeg) : null
        };
        TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(tb, TextRenderingMode.Grayscale);
        Canvas.SetLeft(tb, cx - boxW / 2);
        Canvas.SetTop(tb, cy - fontSize * 0.72);
        return tb;
    }

    internal static double NormalizeTangentRotation(double deg)
    {
        double norm = deg % 360.0;
        if (norm > 180.0) norm -= 360.0;
        if (norm > 90.0) norm -= 180.0;
        return norm;
    }

    internal static TextBlock? FindLabelInContainer(UIElement? container)
    {
        if (container is Canvas c)
        {
            foreach (UIElement child in c.Children)
                if (child is TextBlock tb) return tb;
        }
        return null;
    }

    internal static Geometry FreezeEllipse(double cx, double cy, double r)
    {
        var g = new EllipseGeometry(new Point(cx, cy), Math.Max(1, r), Math.Max(1, r));
        g.Freeze();
        return g;
    }

    internal static Geometry CreateArcStroke(double cx, double cy, double r, double startDeg, double endDeg)
    {
        double a0 = startDeg * Math.PI / 180.0, a1 = endDeg * Math.PI / 180.0;
        var fig = new PathFigure
        {
            StartPoint = new Point(cx + Math.Cos(a0) * r, cy + Math.Sin(a0) * r),
            IsClosed = false,
            IsFilled = false
        };
        fig.Segments.Add(new ArcSegment(
            new Point(cx + Math.Cos(a1) * r, cy + Math.Sin(a1) * r),
            new Size(r, r), 0, Math.Abs(endDeg - startDeg) > 180, SweepDirection.Clockwise, true));
        var g = new PathGeometry { Figures = { fig } };
        g.Freeze();
        return g;
    }

    internal static PathFigure CreateQuadFigure(HoloPoint2D p0, HoloPoint2D p1, HoloPoint2D p2, HoloPoint2D p3)
    {
        var fig = new PathFigure { StartPoint = new Point(p0.X, p0.Y), IsClosed = true, IsFilled = true };
        fig.Segments.Add(new LineSegment(new Point(p1.X, p1.Y), true));
        fig.Segments.Add(new LineSegment(new Point(p2.X, p2.Y), true));
        fig.Segments.Add(new LineSegment(new Point(p3.X, p3.Y), true));
        return fig;
    }

    internal static SolidColorBrush FreezeColor(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    internal static Color WithAlphaColor(Color c, byte a)
        => Color.FromArgb(a, c.R, c.G, c.B);

   /// <summary>预览画布用：将扇区标记为可接收编辑拖拽的视觉承载（不覆写 Tag，由 GroupManageWindow 绑定 SectorData）。</summary>
    private static void AttachPreviewHit(Path path, RadialRing ring, int index)
    {
        _ = ring;
        _ = index;
        path.IsHitTestVisible = true;
        if (path.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue)
            path.Cursor = Cursors.Hand;
    }
}
