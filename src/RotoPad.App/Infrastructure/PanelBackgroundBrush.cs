using System;
using System.Windows;
using System.Windows.Media;

// 本工程启用 Windows Forms，SDK 全局导入 System.Drawing，同名类型必须显式指向 WPF
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 动作面板背景画刷工厂：按「中心亮 → 外缘暗」的**径向渐变**生成，
/// 与轮盘风格的整盘径向渐变保持同一套观感（从左上→右下的斜向渐变改过来）。
/// 纯相对坐标（0~1），不依赖控件实际尺寸，`SizeToContent` 面板与固定布局都能用。
/// </summary>
public static class PanelBackgroundBrush
{
   /// <summary>中心色停靠点：中心到 45% 半径都保持中心色，之外才逐渐压暗（与轮盘一致）。</summary>
    private const double CoreStop = 0.45;

   /// <summary>渐变半径（相对短边的一半再放大一点，让四角也能吃到外缘色）。</summary>
    private const double Radius = 0.72;

   /// <summary>
   /// 生成背景画刷：<paramref name="outerHex"/> 为空或与 <paramref name="innerHex"/> 相同时退回纯色。
   /// 返回的画刷已 <c>Freeze()</c>，可跨多个控件共享。
   /// </summary>
    public static Brush Create(string innerHex, string? outerHex)
    {
        var inner = HexColor(innerHex);

        if (string.IsNullOrWhiteSpace(outerHex)
            || string.Equals(outerHex, innerHex, StringComparison.OrdinalIgnoreCase))
        {
            var solid = new SolidColorBrush(inner);
            solid.Freeze();
            return solid;
        }

        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = Radius,
            RadiusY = Radius
        };
        brush.GradientStops.Add(new GradientStop(inner, 0.0));
        brush.GradientStops.Add(new GradientStop(inner, CoreStop));
        brush.GradientStops.Add(new GradientStop(HexColor(outerHex), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Color HexColor(string hex)
        => (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
}
