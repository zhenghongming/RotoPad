using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Panel = System.Windows.Controls.Panel;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace RotoPad.App.Views;

/// <summary>单个 3D 动作子项的视觉句柄。</summary>
public sealed class SubItem3DVisual
{
    public required int Index { get; init; }
    public required string ActionName { get; init; }
    public required Point ScreenCenter { get; init; }
    public required double AngleRad { get; init; }
    public required double BaseZ { get; init; }
    public required UIElement Container { get; init; }
    public required Border CapBody { get; init; }
    public required Border CapSkirt { get; init; }
    public required TranslateTransform Shift { get; init; }
    public Ellipse? LedHalo { get; init; }
    public Ellipse? LedDot { get; init; }
    public UIElement? IconVisual { get; init; }

   // 方向 B：空中 3D 透视晶体方片宿主与局部盘面中心 (U, V)
    public Panel? HoloTileHost { get; init; }
    public List<(double U, double V)>? HoloTilePoly { get; init; }
    public double TileCenterU { get; init; }
    public double TileCenterV { get; init; }
    public HoloPoint2D ProjectedCenter { get; init; }
    public Line? HoloBeam { get; init; }
    public Ellipse? HoloGroundDot { get; init; }
    public UIElement? HoloOverlayIcon { get; init; }
}

/// <summary>一次 3D 子菜单展开的完整视觉上下文（支持 A 圆柱键簇 / C 金属托盘键柱 / B 空中晶体翼）。</summary>
public sealed class SubMenu3DContext
{
    public required Canvas MainCanvas { get; init; }
    public required Radial3DStyle Style { get; init; }
    public required Radial3DPalette Palette { get; init; }
    public required Point ParentCenter { get; init; }
    public required double SubRadius { get; init; }
    public required double ItemSize { get; init; }
    public required double CanvasSize { get; init; }
    public required List<SubItem3DVisual> Items { get; init; }
    public required List<UIElement> DecorElements { get; init; }
    public UIElement? ActivePill { get; set; }
    public HoloCamera HoloCamera { get; init; }
    public double HoloFloatZ { get; init; }
}

/// <summary>
/// 轮盘动作子项（最多 7 项）的 3D 立体展示渲染器：
///   - 方向 A：悬浮立体托座盘 + 7 颗金属侧壁 3D 圆柱机械键帽 + 错峰弹性弹出 + 外沿立体磨砂铭牌；
///   - 方向 C：滑出式哑光金属抽屉托盘 + 7 颗微凹指腹方圆立体键柱 + 主题强调色物理微灯 + 蚀刻铭牌；
///   - 方向 B：主盘上空 40px 3D 悬浮晶体弧翼 + 垂直光学光柱锚定 + 空中悬浮全息铭牌。
/// 朝向主轮盘圆心方向严格保留 ±45°（共 90°）退出缺口，零破坏原有手势退出肌肉记忆。
/// </summary>
public static class Radial3DSubMenuRenderer
{
    public static SubMenu3DContext RenderSubMenu(
        Canvas canvas,
        Radial3DRenderContext mainCtx,
        Point parentCenter,
        double subRadius,
        double itemSize,
        IReadOnlyList<(ActionBase Action, UIElement? IconElement)> subItems)
    {
        return mainCtx.Style switch
        {
            Radial3DStyle.TactileHardware => RenderHardwareTraySubMenu(canvas, mainCtx, parentCenter, subRadius, itemSize, subItems),
            Radial3DStyle.TiltedHolo => RenderHoloFloatingSubMenu(canvas, mainCtx, parentCenter, subRadius, itemSize, subItems),
            _ => RenderMachinedDeckSubMenu(canvas, mainCtx, parentCenter, subRadius, itemSize, subItems)
        };
    }

   // ==================== 方向 A：悬浮立体托座盘 + 7 颗 3D 圆柱机械键帽 ====================

    private static SubMenu3DContext RenderMachinedDeckSubMenu(
        Canvas canvas, Radial3DRenderContext mainCtx, Point parentCenter,
        double subRadius, double itemSize,
        IReadOnlyList<(ActionBase Action, UIElement? IconElement)> subItems)
    {
        var pal = mainCtx.Palette;
        double sc = pal.SizeScale;
        double cx = mainCtx.CenterX, cy = mainCtx.CenterY;
        double cs = mainCtx.CanvasSize;

        var decor = new List<UIElement>();
        var items = new List<SubItem3DVisual>(subItems.Count);

   // 1) 悬浮立体托座盘（带 6px 实体侧壁厚边 + 轨道虚线 + 父项基座标）
        double backD = Math.Clamp(6.0 * sc, 4.0, 8.0);
        double plateR = subRadius + itemSize * 0.50 + 6.0 * sc;

        var plate = new Grid
        {
            Width = plateR * 2,
            Height = plateR * 2 + backD,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(plate, parentCenter.X - plateR);
        Canvas.SetTop(plate, parentCenter.Y - plateR);
        Panel.SetZIndex(plate, 40);

        plate.Children.Add(new Ellipse
        {
            Width = plateR * 2,
            Height = plateR * 2,
            Fill = pal.MachinedPlateWall,
            Stroke = pal.MachinedPlateStroke,
            StrokeThickness = 1.0,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        });
        plate.Children.Add(new Ellipse
        {
            Width = plateR * 2,
            Height = plateR * 2,
            Fill = pal.MachinedPlate,
            Stroke = pal.MachinedPlateStroke,
            StrokeThickness = Math.Max(1.2, 1.6 * sc),
            Effect = pal.ElevShadow,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        });
        plate.Children.Add(new Ellipse
        {
            Width = subRadius * 2,
            Height = subRadius * 2,
            Stroke = pal.MachinedRimGlow,
            StrokeThickness = Math.Max(0.9, 1.1 * sc),
            StrokeDashArray = new DoubleCollection { 3, 4 },
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, plateR - subRadius, 0, 0),
            IsHitTestVisible = false
        });
        canvas.Children.Add(plate);
        decor.Add(plate);

        double coreD = Math.Clamp(34.0 * sc, 26.0, 40.0);
        var core = new Grid { Width = coreD, Height = coreD + 3 * sc, IsHitTestVisible = false };
        Canvas.SetLeft(core, parentCenter.X - coreD / 2);
        Canvas.SetTop(core, parentCenter.Y - coreD / 2);
        Panel.SetZIndex(core, 45);
        core.Children.Add(new Ellipse
        {
            Width = coreD, Height = coreD,
            Fill = pal.MachinedPlateWall,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        });
        core.Children.Add(new Ellipse
        {
            Width = coreD, Height = coreD,
            Fill = pal.MachinedHub,
            Stroke = pal.MachinedRimGlow,
            StrokeThickness = Math.Max(1.2, 1.5 * sc),
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        });
        canvas.Children.Add(core);
        decor.Add(core);

   // 2) 7 颗 3D 立体圆柱机械键帽（向外 270° 弧排布，朝圆心留 90° 退出通道）
        double backAngle = Math.Atan2(cy - parentCenter.Y, cx - parentCenter.X);
        double outward = backAngle + Math.PI;
        int count = subItems.Count;
        double step = Math.PI / 4.0;
        double capR = itemSize / 2.0;
        double capH = Math.Clamp(7.0 * sc, 5.0, 9.0);
        double iconSize = itemSize * 0.48;

        for (int i = 0; i < count; i++)
        {
            var (action, iconEl) = subItems[i];
            double ang = outward + (i - (count - 1) / 2.0) * step;
            double sx = parentCenter.X + Math.Cos(ang) * subRadius;
            double sy = parentCenter.Y + Math.Sin(ang) * subRadius;

            var shift = new TranslateTransform(0, 0);
            var container = new Grid
            {
                Width = itemSize,
                Height = itemSize + capH,
                RenderTransform = shift,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(container, sx - itemSize / 2);
            Canvas.SetTop(container, sy - itemSize / 2);
            Panel.SetZIndex(container, 60 + i);

            var skirt = new Border
            {
                Width = itemSize,
                Height = itemSize,
                CornerRadius = new CornerRadius(capR),
                Background = pal.MachinedSubWall,
                BorderBrush = pal.MachinedSubRim,
                BorderThickness = new Thickness(0.9),
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            };
            var cap = new Border
            {
                Width = itemSize,
                Height = itemSize,
                CornerRadius = new CornerRadius(capR),
                Background = pal.MachinedSubCapNormal,
                BorderBrush = pal.MachinedSubRim,
                BorderThickness = new Thickness(Math.Max(1.3, 1.6 * sc)),
                Effect = pal.SubShadow,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };

            var gridCap = new Grid { IsHitTestVisible = false };
            gridCap.Children.Add(new Border
            {
                Width = capR * 1.15,
                Height = capR * 0.56,
                CornerRadius = new CornerRadius(capR * 0.4),
                Background = Radial3DWheelRenderer.FreezeColor(Color.FromArgb(0x3A, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, capR * 0.14, capR * 0.20, 0),
                RenderTransform = new RotateTransform(-18),
                IsHitTestVisible = false
            });
            gridCap.Children.Add(BuildSubIconContent(action, iconEl, iconSize, pal.IconNormal, pal.BadgeText));
            cap.Child = gridCap;

            container.Children.Add(skirt);
            container.Children.Add(cap);
            canvas.Children.Add(container);
            decor.Add(container);

            items.Add(new SubItem3DVisual
            {
                Index = i,
                ActionName = action.Name,
                ScreenCenter = new Point(sx, sy),
                AngleRad = ang,
                BaseZ = 0,
                Container = container,
                CapBody = cap,
                CapSkirt = skirt,
                Shift = shift,
                IconVisual = iconEl
            });

            AnimatePopIn(shift, Math.Cos(ang) * -14 * sc, Math.Sin(ang) * -14 * sc, i * 16, 115);
        }

        return new SubMenu3DContext
        {
            MainCanvas = canvas,
            Style = Radial3DStyle.MachinedDeck,
            Palette = pal,
            ParentCenter = parentCenter,
            SubRadius = subRadius,
            ItemSize = itemSize,
            CanvasSize = cs,
            Items = items,
            DecorElements = decor
        };
    }

   // ==================== 方向 C：滑出式哑光金属托盘 + 7 颗微凹指腹方圆键柱 ====================

    private static SubMenu3DContext RenderHardwareTraySubMenu(
        Canvas canvas, Radial3DRenderContext mainCtx, Point parentCenter,
        double subRadius, double itemSize,
        IReadOnlyList<(ActionBase Action, UIElement? IconElement)> subItems)
    {
        var pal = mainCtx.Palette;
        double sc = pal.SizeScale;
        double cx = mainCtx.CenterX, cy = mainCtx.CenterY;
        double cs = mainCtx.CanvasSize;

        var decor = new List<UIElement>();
        var items = new List<SubItem3DVisual>(subItems.Count);

        double trayWallH = Math.Clamp(6.0 * sc, 4.0, 8.0);
        double trayR = subRadius + itemSize * 0.52 + 7.0 * sc;

        var tray = new Grid
        {
            Width = trayR * 2,
            Height = trayR * 2 + trayWallH,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(tray, parentCenter.X - trayR);
        Canvas.SetTop(tray, parentCenter.Y - trayR);
        Panel.SetZIndex(tray, 40);

        tray.Children.Add(new Border
        {
            Width = trayR * 2,
            Height = trayR * 2,
            CornerRadius = new CornerRadius(trayR),
            Background = pal.HardwareTrayWall,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        });
        tray.Children.Add(new Border
        {
            Width = trayR * 2,
            Height = trayR * 2,
            CornerRadius = new CornerRadius(trayR),
            Background = pal.HardwareTray,
            BorderBrush = pal.HardwareTrayStroke,
            BorderThickness = new Thickness(Math.Max(1.2, 1.6 * sc)),
            Effect = pal.HoverShadow,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        });
        double slotR = subRadius + itemSize * 0.12;
        tray.Children.Add(new Ellipse
        {
            Width = slotR * 2,
            Height = slotR * 2,
            Fill = pal.HardwareTrough,
            Stroke = pal.HardwareTroughInner,
            StrokeThickness = 1.1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, trayR - slotR, 0, 0),
            IsHitTestVisible = false
        });
        tray.Children.Add(new Ellipse
        {
            Width = subRadius * 2,
            Height = subRadius * 2,
            Stroke = pal.HardwareLedOn,
            StrokeThickness = Math.Max(0.9, 1.1 * sc),
            StrokeDashArray = new DoubleCollection { 3, 4 },
            Opacity = 0.65,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, trayR - subRadius, 0, 0),
            IsHitTestVisible = false
        });
        canvas.Children.Add(tray);
        decor.Add(tray);

        double coreS = Math.Clamp(36.0 * sc, 28.0, 42.0);
        var core = new Grid { Width = coreS, Height = coreS + 3 * sc, IsHitTestVisible = false };
        Canvas.SetLeft(core, parentCenter.X - coreS / 2);
        Canvas.SetTop(core, parentCenter.Y - coreS / 2);
        Panel.SetZIndex(core, 45);
        core.Children.Add(new Border
        {
            Width = coreS, Height = coreS, CornerRadius = new CornerRadius(9 * sc),
            Background = pal.HardwareSubSkirt, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
        });
        core.Children.Add(new Border
        {
            Width = coreS, Height = coreS, CornerRadius = new CornerRadius(9 * sc),
            Background = pal.HardwareKeyActive, BorderBrush = pal.HardwareLedOn,
            BorderThickness = new Thickness(Math.Max(1.3, 1.6 * sc)),
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        });
        canvas.Children.Add(core);
        decor.Add(core);

        double backAngle = Math.Atan2(cy - parentCenter.Y, cx - parentCenter.X);
        double outward = backAngle + Math.PI;
        int count = subItems.Count;
        double step = Math.PI / 4.0;
        double rx = Math.Clamp(10.0 * sc, 7.0, 13.0);
        double skirtH = Math.Clamp(5.5 * sc, 4.0, 7.0);
        double iconSize = itemSize * 0.45;
        double ledD = Math.Clamp(4.6 * sc, 3.6, 5.6);

        for (int i = 0; i < count; i++)
        {
            var (action, iconEl) = subItems[i];
            double ang = outward + (i - (count - 1) / 2.0) * step;
            double sx = parentCenter.X + Math.Cos(ang) * subRadius;
            double sy = parentCenter.Y + Math.Sin(ang) * subRadius;

            var shift = new TranslateTransform(0, 0);
            var container = new Grid
            {
                Width = itemSize,
                Height = itemSize + skirtH,
                RenderTransform = shift,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(container, sx - itemSize / 2);
            Canvas.SetTop(container, sy - itemSize / 2);
            Panel.SetZIndex(container, 60 + i);

            container.Children.Add(new Border
            {
                Width = itemSize, Height = itemSize, CornerRadius = new CornerRadius(rx),
                Background = pal.HardwareSubSlotShadow,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            });
            var skirt = new Border
            {
                Width = itemSize, Height = itemSize, CornerRadius = new CornerRadius(rx),
                Background = pal.HardwareSubSkirt,
                BorderBrush = pal.HardwareBevelLo,
                BorderThickness = new Thickness(1.0),
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            };
            var cap = new Border
            {
                Width = itemSize, Height = itemSize, CornerRadius = new CornerRadius(rx),
                Background = pal.HardwareSubCapNormal,
                BorderBrush = pal.HardwareBevelHi,
                BorderThickness = new Thickness(Math.Max(1.1, 1.3 * sc)),
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };

            var innerGrid = new Grid { IsHitTestVisible = false };
            innerGrid.Children.Add(new Border
            {
                Margin = new Thickness(4 * sc),
                CornerRadius = new CornerRadius(Math.Max(3, rx - 3 * sc)),
                BorderBrush = pal.HardwareBevelLo,
                BorderThickness = new Thickness(0.75),
                Opacity = 0.35,
                IsHitTestVisible = false
            });
            innerGrid.Children.Add(BuildSubIconContent(action, iconEl, iconSize, pal.IconNormal, pal.BadgeText));
            cap.Child = innerGrid;

            var ledHalo = new Ellipse
            {
                Width = Math.Clamp(9.5 * sc, 7.0, 12.0),
                Height = Math.Clamp(9.5 * sc, 7.0, 12.0),
                Fill = pal.HardwareLedOn,
                Opacity = 0.34,
                Effect = pal.LedGlow,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4 * sc, 4 * sc, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            var ledDot = new Ellipse
            {
                Width = ledD, Height = ledD,
                Fill = pal.HardwareLedOff,
                Stroke = pal.HardwareBevelLo,
                StrokeThickness = 0.55,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6 * sc, 6 * sc, 0),
                IsHitTestVisible = false
            };

            container.Children.Add(skirt);
            container.Children.Add(cap);
            container.Children.Add(ledHalo);
            container.Children.Add(ledDot);
            canvas.Children.Add(container);
            decor.Add(container);

            items.Add(new SubItem3DVisual
            {
                Index = i,
                ActionName = action.Name,
                ScreenCenter = new Point(sx, sy),
                AngleRad = ang,
                BaseZ = 0,
                Container = container,
                CapBody = cap,
                CapSkirt = skirt,
                Shift = shift,
                LedHalo = ledHalo,
                LedDot = ledDot,
                IconVisual = iconEl
            });

            AnimatePopIn(shift, Math.Cos(ang) * -12 * sc, Math.Sin(ang) * -12 * sc, i * 12, 95);
        }

        return new SubMenu3DContext
        {
            MainCanvas = canvas,
            Style = Radial3DStyle.TactileHardware,
            Palette = pal,
            ParentCenter = parentCenter,
            SubRadius = subRadius,
            ItemSize = itemSize,
            CanvasSize = cs,
            Items = items,
            DecorElements = decor
        };
    }

   // ==================== 方向 B：主盘上空 40px 3D 透视晶体弧翼 + 垂直光柱 ====================

    private static SubMenu3DContext RenderHoloFloatingSubMenu(
        Canvas canvas, Radial3DRenderContext mainCtx, Point parentCenter,
        double subRadius, double itemSize,
        IReadOnlyList<(ActionBase Action, UIElement? IconElement)> subItems)
    {
        var pal = mainCtx.Palette;
        var cam = mainCtx.HoloCamera;
        double sc = pal.SizeScale;
        double cx = mainCtx.CenterX, cy = mainCtx.CenterY;
        double cs = mainCtx.CanvasSize;
        double floatZ = Math.Clamp(40.0 * sc, 28.0, 48.0);
        double tileHalf = Math.Clamp(itemSize * 0.48, 18.0 * sc, 25.0 * sc);
        double tileThick = Math.Clamp(11.0 * sc, 7.5, 14.0);

        var decor = new List<UIElement>();
        var items = new List<SubItem3DVisual>(subItems.Count);

        var (pu, pv) = cam.Unproject(parentCenter.X, parentCenter.Y, 13.0 * sc);
        double backAngle = Math.Atan2(-pv, -pu);
        double outward = backAngle + Math.PI;
        int count = subItems.Count;
        double step = Math.PI / 4.0;

        var beamCanvas = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(beamCanvas, 72);

        var arcFig = new PathFigure { IsClosed = false, IsFilled = false };
        var tileSpecs = new List<(ActionBase Action, UIElement? IconEl, double Ang, double Su, double Sv, HoloPoint2D GroundP, HoloPoint2D CenterP, Line Beam, Ellipse Dot)>(count);

        for (int i = 0; i < count; i++)
        {
            var (action, iconEl) = subItems[i];
            double ang = outward + (i - (count - 1) / 2.0) * step;
            double su = pu + Math.Cos(ang) * subRadius;
            double sv = pv + Math.Sin(ang) * subRadius;
            var groundP = cam.Project(su, sv, 2.0 * sc);
            var centerP = cam.Project(su, sv, floatZ);

            var arcPt = cam.Project(su, sv, floatZ - 4.0 * sc);
            if (i == 0) arcFig.StartPoint = new Point(arcPt.X, arcPt.Y);
            else arcFig.Segments.Add(new LineSegment(new Point(arcPt.X, arcPt.Y), true));

            var botP = cam.Project(su, sv, floatZ - tileThick);
            var beam = new Line
            {
                X1 = botP.X, Y1 = botP.Y,
                X2 = groundP.X, Y2 = groundP.Y,
                Stroke = Radial3DWheelRenderer.FreezeColor(pal.HoloBeamNormal),
                StrokeThickness = Math.Max(1.0, 1.15 * sc),
                StrokeDashArray = new DoubleCollection { 2, 3 },
                IsHitTestVisible = false
            };
            beamCanvas.Children.Add(beam);

            var dot = new Ellipse
            {
                Width = Math.Clamp(14.0 * sc * groundP.Scale, 9.0, 18.0),
                Height = Math.Clamp(6.8 * sc * groundP.Scale, 4.5, 9.0),
                Fill = Radial3DWheelRenderer.FreezeColor(pal.HoloGroundDotNormal),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(dot, groundP.X - dot.Width / 2);
            Canvas.SetTop(dot, groundP.Y - dot.Height / 2);
            beamCanvas.Children.Add(dot);

            tileSpecs.Add((action, iconEl, ang, su, sv, groundP, centerP, beam, dot));
        }

        if (count >= 2)
        {
            var arcGeo = new PathGeometry { Figures = { arcFig } };
            arcGeo.Freeze();
            beamCanvas.Children.Add(new Path
            {
                Data = arcGeo,
                Stroke = Radial3DWheelRenderer.FreezeColor(pal.HoloSubArc),
                StrokeThickness = Math.Max(1.1, 1.4 * sc),
                StrokeDashArray = new DoubleCollection { 4, 4 },
                IsHitTestVisible = false
            });
        }
        canvas.Children.Add(beamCanvas);
        decor.Add(beamCanvas);

   // 按深度从远到近排序构建 7 颗 3D 透视晶体方片
        var sorted = new List<(int OrigIdx, double Depth)>(count);
        for (int i = 0; i < count; i++) sorted.Add((i, tileSpecs[i].CenterP.Depth));
        sorted.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        var itemList = new SubItem3DVisual[count];
        var iconNodes = new UIElement[count];

        foreach (var (i, _) in sorted)
        {
            var spec = tileSpecs[i];
            var poly = RadialHoloGeometry.SampleRoundedSquare(spec.Su, spec.Sv, tileHalf, 7.0 * sc);
            var host = new Canvas { IsHitTestVisible = false };
            Panel.SetZIndex(host, 75 + i);

            Radial3DWheelRenderer.AddHoloPrism(
                host, poly, cam, floatZ - tileThick, floatZ,
                pal.HoloTileWallLit, pal.HoloTileWallDark,
                pal.HoloTileTop, pal.HoloTileStroke, Math.Max(1.1, 1.35 * sc),
                Radial3DWheelRenderer.WithAlphaColor(pal.HoloTileStroke, 0x55));
            canvas.Children.Add(host);
            decor.Add(host);

            double icSize = Math.Clamp(20.0 * sc * spec.CenterP.Scale, 14.0, 26.0);
            UIElement icNode = BuildSubIconContent(spec.Action, spec.IconEl, icSize, pal.IconNormal, pal.BadgeText);
            Canvas.SetLeft(icNode, spec.CenterP.X - icSize / 2);
            Canvas.SetTop(icNode, spec.CenterP.Y - icSize / 2);
            Panel.SetZIndex(icNode, 84 + i);
            canvas.Children.Add(icNode);
            decor.Add(icNode);
            iconNodes[i] = icNode;

            itemList[i] = new SubItem3DVisual
            {
                Index = i,
                ActionName = spec.Action.Name,
                ScreenCenter = new Point(spec.CenterP.X, spec.CenterP.Y),
                AngleRad = spec.Ang,
                BaseZ = floatZ,
                Container = host,
                CapBody = new Border(),
                CapSkirt = new Border(),
                Shift = new TranslateTransform(),
                IconVisual = spec.IconEl,
                HoloTileHost = host,
                HoloTilePoly = poly,
                TileCenterU = spec.Su,
                TileCenterV = spec.Sv,
                ProjectedCenter = spec.CenterP,
                HoloBeam = spec.Beam,
                HoloGroundDot = spec.Dot,
                HoloOverlayIcon = icNode
            };
        }

        items.AddRange(itemList);

        return new SubMenu3DContext
        {
            MainCanvas = canvas,
            Style = Radial3DStyle.TiltedHolo,
            Palette = pal,
            ParentCenter = parentCenter,
            SubRadius = subRadius,
            ItemSize = tileHalf * 2,
            CanvasSize = cs,
            Items = items,
            DecorElements = decor,
            HoloCamera = cam,
            HoloFloatZ = floatZ
        };
    }

   // ==================== 子项悬停高亮与立体铭牌切换 ====================

    public static void ApplySubHover(SubMenu3DContext ctx, int hoveredIndex, IReadOnlyList<ActionBase> subActions)
    {
        var pal = ctx.Palette;
        double sc = pal.SizeScale;

   // 移除上一枚外置立体铭牌
        if (ctx.ActivePill is not null)
        {
            ctx.MainCanvas.Children.Remove(ctx.ActivePill);
            ctx.ActivePill = null;
        }

        for (int i = 0; i < ctx.Items.Count; i++)
        {
            var it = ctx.Items[i];
            bool hov = i == hoveredIndex;

            if (ctx.Style == Radial3DStyle.MachinedDeck)
            {
                it.CapBody.Background = hov ? pal.MachinedSubCapHover : pal.MachinedSubCapNormal;
                it.CapBody.BorderBrush = hov ? Brushes.White : pal.MachinedSubRim;
                it.CapBody.BorderThickness = new Thickness(hov ? Math.Max(1.8, 2.0 * sc) : Math.Max(1.3, 1.6 * sc));
                it.CapBody.Effect = hov ? pal.SubHoverShadow : pal.SubShadow;
                Panel.SetZIndex(it.Container, hov ? 82 : 60 + i);
                AnimateSubShift(it.Shift, hov ? -5.0 * sc : 0.0, 105);
            }
            else if (ctx.Style == Radial3DStyle.TactileHardware)
            {
                it.CapBody.Background = hov ? pal.HardwareSubCapHover : pal.HardwareSubCapNormal;
                it.CapBody.BorderBrush = hov ? pal.HardwareLedOn : pal.HardwareBevelHi;
                it.CapBody.BorderThickness = new Thickness(hov ? Math.Max(1.6, 1.8 * sc) : Math.Max(1.1, 1.3 * sc));
                it.CapBody.Effect = hov ? pal.SubShadow : null;
                if (it.LedDot is not null) it.LedDot.Fill = hov ? pal.HardwareLedOn : pal.HardwareLedOff;
                if (it.LedHalo is not null) it.LedHalo.Visibility = hov ? Visibility.Visible : Visibility.Collapsed;
                Panel.SetZIndex(it.Container, hov ? 82 : 60 + i);
   // 实体按键半程预压下沉 +2.4px
                AnimateSubShift(it.Shift, hov ? 2.4 * sc : 0.0, 80);
            }
            else if (ctx.Style == Radial3DStyle.TiltedHolo && it.HoloTileHost is not null && it.HoloTilePoly is not null)
            {
                double tileThick = Math.Clamp(11.0 * sc, 7.5, 14.0);
                double zTop = it.BaseZ + (hov ? 12.0 * sc : 0.0);
                it.HoloTileHost.Children.Clear();
                Radial3DWheelRenderer.AddHoloPrism(
                    it.HoloTileHost, it.HoloTilePoly, ctx.HoloCamera,
                    zTop - tileThick, zTop,
                    hov ? pal.HoloTileHoverWallLit : pal.HoloTileWallLit,
                    hov ? pal.HoloTileHoverWallDark : pal.HoloTileWallDark,
                    hov ? pal.HoloTileHoverTop : pal.HoloTileTop,
                    hov ? pal.HoloTileHoverStroke : pal.HoloTileStroke,
                    hov ? Math.Max(1.8, 2.0 * sc) : Math.Max(1.1, 1.35 * sc),
                    Radial3DWheelRenderer.WithAlphaColor(hov ? pal.HoloTileHoverStroke : pal.HoloTileStroke, 0x65));

   // 同步抬高正向 2D 图标并更新垂直光柱焦散颜色
                var lifted = ctx.HoloCamera.Project(it.TileCenterU, it.TileCenterV, zTop);
                if (it.HoloOverlayIcon is not null)
                {
                    Canvas.SetLeft(it.HoloOverlayIcon, lifted.X - ctx.ItemSize * 0.23);
                    Canvas.SetTop(it.HoloOverlayIcon, lifted.Y - ctx.ItemSize * 0.23);
                }
                if (it.HoloBeam is not null)
                {
                    var botP = ctx.HoloCamera.Project(it.TileCenterU, it.TileCenterV, zTop - tileThick);
                    it.HoloBeam.X1 = botP.X;
                    it.HoloBeam.Y1 = botP.Y;
                    it.HoloBeam.Stroke = Radial3DWheelRenderer.FreezeColor(hov ? pal.HoloBeamHover : pal.HoloBeamNormal);
                    it.HoloBeam.StrokeDashArray = hov ? null : new DoubleCollection { 2, 3 };
                }
                if (it.HoloGroundDot is not null)
                {
                    it.HoloGroundDot.Fill = Radial3DWheelRenderer.FreezeColor(hov ? pal.HoloGroundDotHover : pal.HoloGroundDotNormal);
                }
            }
        }

   // 在子项外沿置顶弹出立体铭牌（不压中心 Hub、自动边界夹紧）
        if (hoveredIndex >= 0 && hoveredIndex < ctx.Items.Count && hoveredIndex < subActions.Count)
        {
            var cur = ctx.Items[hoveredIndex];
            string actionName = subActions[hoveredIndex].Name;
            double ux = Math.Cos(cur.AngleRad), uy = Math.Sin(cur.AngleRad);
            double offset = ctx.ItemSize * 0.5 + 26.0 * sc;
            double px = cur.ScreenCenter.X + ux * offset;
            double py = cur.ScreenCenter.Y + uy * offset;
            if (ctx.Style == Radial3DStyle.TiltedHolo)
            {
                var lifted = ctx.HoloCamera.Project(cur.TileCenterU, cur.TileCenterV, cur.BaseZ + 12.0 * sc);
                px = lifted.X + ux * offset;
                py = lifted.Y + uy * offset;
            }
            double cr = ctx.Style == Radial3DStyle.MachinedDeck ? 13.0 : 6.0;

            int beforeCount = ctx.MainCanvas.Children.Count;
            Radial3DWheelRenderer.AddFloatingNamePill(ctx.MainCanvas, px, py, actionName, pal, cr, ctx.CanvasSize);
            if (ctx.MainCanvas.Children.Count > beforeCount)
            {
                ctx.ActivePill = ctx.MainCanvas.Children[ctx.MainCanvas.Children.Count - 1];
            }
        }
    }

    private static void AnimatePopIn(TranslateTransform tt, double fromX, double fromY, int delayMs, int durationMs)
    {
        tt.X = fromX;
        tt.Y = fromY;
        var ax = new DoubleAnimation(0, TimeSpan.FromMilliseconds(durationMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new BackEase { Amplitude = 0.30, EasingMode = EasingMode.EaseOut }
        };
        var ay = new DoubleAnimation(0, TimeSpan.FromMilliseconds(durationMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new BackEase { Amplitude = 0.30, EasingMode = EasingMode.EaseOut }
        };
        tt.BeginAnimation(TranslateTransform.XProperty, ax, HandoffBehavior.SnapshotAndReplace);
        tt.BeginAnimation(TranslateTransform.YProperty, ay, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateSubShift(TranslateTransform tt, double toY, int ms)
    {
        var ay = new DoubleAnimation(toY, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        tt.BeginAnimation(TranslateTransform.YProperty, ay, HandoffBehavior.SnapshotAndReplace);
    }

    private static UIElement BuildSubIconContent(ActionBase action, UIElement? iconEl, double size, Brush fallbackFg, Brush badgeFg)
    {
        if (iconEl is not null)
        {
            if (iconEl is FrameworkElement fe)
            {
                fe.Width = size;
                fe.Height = size;
            }
            iconEl.IsHitTestVisible = false;
            return iconEl;
        }
        return new TextBlock
        {
            Text = FirstCharConverter.GetFirstChar(action.Name),
            Foreground = badgeFg,
            FontSize = Math.Max(11, size * 0.56),
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }
}
