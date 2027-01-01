using System;
using System.Windows.Media;
using System.Windows.Media.Effects;
using RotoPad.Core.Models;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;

namespace RotoPad.App.Views;

/// <summary>
/// 轮盘 3D 立体展示材质调色板（全部画刷与特效均 Freeze() 冻结，保证离屏复用窗口 6–15ms 极速呼出）。
/// 从现有 9 套 <see cref="RadialWheelThemeProfile"/> 自动派生三套独立的立体物理材质：
///   - 方向 A（精密阶梯机械盘）：通吃全部 9 套风格，自动派生圆柱厚壁/圈层阶梯/CNC 倒角高光色阶；
///   - 方向 C（实体键帽转盘）：同样跟随当前轮盘风格派生 CNC 表圈/铣槽键帽/微灯与托盘色阶（不再有独立机身开关）；
///   - 方向 B（微倾透视全息转盘）：跟随当前风格色相派生光学玻璃侧壁、底部焦散与空中晶体折射色。
/// </summary>
public sealed class Radial3DPalette
{
    public required Radial3DStyle Style { get; init; }
    public required bool IsDark { get; init; }
    public required double SizeScale { get; init; }

   // ---- 通用文字 / 图标 / 指示线 ----
    public required Brush TextNormal { get; init; }
    public required Brush TextHover { get; init; }
    public required Brush IconNormal { get; init; }
    public required Brush IconHover { get; init; }
   // 图标底部柔和暗色圆座：让放大的 3D 图标在键面上有轻微内凹承托、提升对比
    public Brush IconSeat { get; init; } = Brushes.Transparent;
    public required Brush BadgeBg { get; init; }
    public required Brush BadgeText { get; init; }
    public required Brush IndicatorBrush { get; init; }
    public required Brush PillBg { get; init; }
    public required Brush PillBorder { get; init; }
    public required Brush PillText { get; init; }
    public required Brush PillThickBottom { get; init; }

   // ---- 方向 A：精密阶梯机械盘 ----
    public Brush MachinedWall { get; init; } = Brushes.Transparent;
    public Brush MachinedRimGlow { get; init; } = Brushes.Transparent;
    public Brush MachinedDisc { get; init; } = Brushes.Transparent;
    public Brush MachinedInner { get; init; } = Brushes.Transparent;
    public Brush MachinedOuter { get; init; } = Brushes.Transparent;
    public Brush MachinedThird { get; init; } = Brushes.Transparent;
    public Brush MachinedEmpty { get; init; } = Brushes.Transparent;
    public Brush MachinedWell { get; init; } = Brushes.Transparent;
    public Brush MachinedWellStroke { get; init; } = Brushes.Transparent;
    public Brush MachinedHover { get; init; } = Brushes.Transparent;
    public Brush MachinedSectorWall { get; init; } = Brushes.Transparent;
    public Brush MachinedSectorWallEdge { get; init; } = Brushes.Transparent;
    public Brush MachinedBevel { get; init; } = Brushes.Transparent;
    public Brush MachinedBevelHover { get; init; } = Brushes.Transparent;
    public Brush MachinedStroke { get; init; } = Brushes.Transparent;
    public Brush MachinedStrokeHover { get; init; } = Brushes.Transparent;
    public Brush MachinedStrokeEmpty { get; init; } = Brushes.Transparent;
    public Brush MachinedSheen { get; init; } = Brushes.Transparent;
    public Brush MachinedHub { get; init; } = Brushes.Transparent;
    public Brush MachinedPlate { get; init; } = Brushes.Transparent;
    public Brush MachinedPlateWall { get; init; } = Brushes.Transparent;
    public Brush MachinedPlateStroke { get; init; } = Brushes.Transparent;
    public Brush MachinedSubWall { get; init; } = Brushes.Transparent;
    public Brush MachinedSubCapNormal { get; init; } = Brushes.Transparent;
    public Brush MachinedSubCapHover { get; init; } = Brushes.Transparent;
    public Brush MachinedSubRim { get; init; } = Brushes.Transparent;

   // ---- 方向 C：实体键帽转盘 ----
    public Brush HardwareWall { get; init; } = Brushes.Transparent;
    public Brush HardwareFootEdge { get; init; } = Brushes.Transparent;
    public Brush HardwareBezel { get; init; } = Brushes.Transparent;
    public Brush HardwareTrough { get; init; } = Brushes.Transparent;
    public Brush HardwareWell { get; init; } = Brushes.Transparent;
    public Brush HardwareWellStroke { get; init; } = Brushes.Transparent;
    public Brush HardwareTroughInner { get; init; } = Brushes.Transparent;
    public Brush HardwareKeyInner { get; init; } = Brushes.Transparent;
    public Brush HardwareKeyOuter { get; init; } = Brushes.Transparent;
    public Brush HardwareKeySkirt { get; init; } = Brushes.Transparent;
    public Brush HardwareKeyHover { get; init; } = Brushes.Transparent;
    public Brush HardwareKeyActive { get; init; } = Brushes.Transparent;
    public Brush HardwareBevelHi { get; init; } = Brushes.Transparent;
    public Brush HardwareBevelLo { get; init; } = Brushes.Transparent;
    public Brush HardwareHub { get; init; } = Brushes.Transparent;
    public Brush HardwareLedOff { get; init; } = Brushes.Transparent;
    public Brush HardwareLedOn { get; init; } = Brushes.Transparent;
    public Brush HardwareTray { get; init; } = Brushes.Transparent;
    public Brush HardwareTrayWall { get; init; } = Brushes.Transparent;
    public Brush HardwareTrayStroke { get; init; } = Brushes.Transparent;
    public Brush HardwareSubCapNormal { get; init; } = Brushes.Transparent;
    public Brush HardwareSubCapHover { get; init; } = Brushes.Transparent;
    public Brush HardwareSubSkirt { get; init; } = Brushes.Transparent;
    public Brush HardwareSubSlotShadow { get; init; } = Brushes.Transparent;

   // ---- 方向 B：微倾透视全息转盘 ----
    public Color HoloDeskShadow { get; init; }
    public Color HoloCaustic { get; init; }
    public Color HoloBaseWallLit { get; init; }
    public Color HoloBaseWallDark { get; init; }
    public Color HoloBaseTop { get; init; }
    public Color HoloBaseStroke { get; init; }
    public Color HoloRingGuide { get; init; }
    public Color HoloSectorTopInner { get; init; }
    public Color HoloSectorTopOuter { get; init; }
    public Color HoloSectorTopThird { get; init; }
    public Color HoloSectorTopEmpty { get; init; }
    public Color HoloSectorWallLit { get; init; }
    public Color HoloSectorWallDark { get; init; }
    public Color HoloSectorHoverTop { get; init; }
    public Color HoloSectorHoverWallLit { get; init; }
    public Color HoloSectorHoverWallDark { get; init; }
    public Color HoloSectorHoverStroke { get; init; }
    public Color HoloSectorStroke { get; init; }
    public Color HoloSectorParentStroke { get; init; }
    public Color HoloHubTop { get; init; }
    public Color HoloHubWallLit { get; init; }
    public Color HoloHubWallDark { get; init; }
    public Color HoloSubArc { get; init; }
    public Color HoloBeamNormal { get; init; }
    public Color HoloBeamHover { get; init; }
    public Color HoloGroundDotNormal { get; init; }
    public Color HoloGroundDotHover { get; init; }
    public Color HoloTileTop { get; init; }
    public Color HoloTileWallLit { get; init; }
    public Color HoloTileWallDark { get; init; }
    public Color HoloTileStroke { get; init; }
    public Color HoloTileHoverTop { get; init; }
    public Color HoloTileHoverWallLit { get; init; }
    public Color HoloTileHoverWallDark { get; init; }
    public Color HoloTileHoverStroke { get; init; }
    public Color HoloPillBorder { get; init; }
    public Brush HoloPillBg { get; init; } = Brushes.Black;
    public Brush HoloPillText { get; init; } = Brushes.White;

   // ---- 共享阴影与微光特效 ----
    public Effect? DeskShadow { get; init; }
    public Effect? ElevShadow { get; init; }
    public Effect? HoverShadow { get; init; }
    public Effect? SubShadow { get; init; }
    public Effect? SubHoverShadow { get; init; }
    public Effect? LedGlow { get; init; }

   /// <summary>按轮盘风格与 3D 样式构建冻结材质调色板（方向 C 实体键帽转盘同样由轮盘风格派生配色）。</summary>
    public static Radial3DPalette Create(
        RadialWheelThemeProfile theme,
        Radial3DStyle style,
        double sizeScale)
    {
        double sc = Math.Clamp(sizeScale, 0.55, 1.6);
        bool isDark = theme.IsDark;

        var textNorm = FreezeBrush(Parse(theme.WheelText));
        var textHov = FreezeBrush(Parse(theme.WheelHighlightText));
        var accent = Parse(theme.Accent);
        var badgeBg = FreezeBrush(accent);
        var badgeTxt = FreezeBrush(isDark ? Color.FromRgb(0x09, 0x15, 0x1E) : Colors.White);
        var indicator = FreezeBrush(accent);

   // 通用阴影（按尺寸缩放，防止高分或小尺寸发糊）
        var deskShadow = FreezeShadow(Colors.Black, 0, 16 * sc, 16 * sc, isDark ? 0.62 : 0.24);
        var elevShadow = FreezeShadow(Colors.Black, 0, 5 * sc, 5 * sc, isDark ? 0.50 : 0.22);
        var hoverShadow = FreezeShadow(isDark ? Colors.Black : accent, 0, 10 * sc, 9 * sc, isDark ? 0.68 : 0.34);
        var subShadow = FreezeShadow(Colors.Black, 0, 7 * sc, 6 * sc, isDark ? 0.66 : 0.30);
        var subHoverShadow = FreezeShadow(isDark ? Colors.Black : accent, 0, 12 * sc, 10 * sc, isDark ? 0.76 : 0.38);

        return style switch
        {
            Radial3DStyle.TactileHardware => CreateHardware(theme, sc, isDark, textNorm, textHov, badgeBg, badgeTxt, indicator, deskShadow, elevShadow, hoverShadow, subShadow, subHoverShadow),
            Radial3DStyle.TiltedHolo => CreateHolo(theme, sc, isDark, textNorm, textHov, badgeBg, badgeTxt, indicator, deskShadow, elevShadow, hoverShadow, subShadow, subHoverShadow),
            _ => CreateMachined(theme, sc, isDark, textNorm, textHov, badgeBg, badgeTxt, indicator, deskShadow, elevShadow, hoverShadow, subShadow, subHoverShadow)
        };
    }

    private static Radial3DPalette CreateMachined(
        RadialWheelThemeProfile t, double sc, bool isDark,
        Brush textNorm, Brush textHov, Brush badgeBg, Brush badgeTxt, Brush indicator,
        Effect? deskShadow, Effect? elevShadow, Effect? hoverShadow, Effect? subShadow, Effect? subHoverShadow)
    {
        var bg = Parse(t.WheelBackground);
        var bgEnd = string.IsNullOrWhiteSpace(t.WheelBackgroundEnd) ? Shift(bg, isDark ? -18 : -14) : Parse(t.WheelBackgroundEnd);
        var hov = Parse(t.WheelHighlight);
        var hovEnd = string.IsNullOrWhiteSpace(t.WheelHighlightEnd) ? Shift(hov, -26) : Parse(t.WheelHighlightEnd);
        var accent = Parse(t.Accent);

   // 圆柱厚壁金属 5 段渐变（暗→迎光亮→暗）
        var wallBrush = MakeHoriz5(
            Shift(bgEnd, -14),
            Mix(bg, accent, 0.20),
            Mix(bg, Color.FromRgb(0xE8, 0xF6, 0xFF), isDark ? 0.28 : 0.55),
            Mix(bgEnd, accent, 0.16),
            Shift(bgEnd, -20));

        var subWall = MakeHoriz5(
            Shift(bgEnd, -16),
            Mix(hovEnd, bg, 0.45),
            Mix(hov, Colors.White, isDark ? 0.25 : 0.50),
            Mix(hovEnd, bgEnd, 0.55),
            Shift(bgEnd, -22));

        var disc = MakeRadial(0.42, 0.36, 0.64,
            Mix(bg, Colors.White, isDark ? 0.05 : 0.35),
            Mix(bg, bgEnd, 0.52),
            bgEnd);

        var inner = MakeLinear(0.15, 0.10, 0.85, 0.90,
            Mix(bg, Colors.White, isDark ? 0.20 : 0.70), Mix(bg, bgEnd, isDark ? 0.22 : 0.25));
        var outer = MakeLinear(0.15, 0.10, 0.85, 0.90,
            Mix(bg, Colors.White, isDark ? 0.08 : 0.18), Mix(bg, bgEnd, isDark ? 0.48 : 0.65));
        var third = MakeLinear(0.15, 0.10, 0.85, 0.90, Mix(bg, bgEnd, 0.48), bgEnd);
        var empty = MakeLinear(0.15, 0.10, 0.85, 0.90, Mix(bgEnd, bg, 0.35), Shift(bgEnd, isDark ? -6 : 4));
   // 悬停高亮保留金属键面材质（原材质混入强调色）+ 强调描边/扫光，不再整面铺成高亮青
        var machinedHoverHi = Mix(Mix(bg, Colors.White, isDark ? 0.24 : 0.72), hov, isDark ? 0.36 : 0.26);
        var machinedHoverLo = Mix(Mix(bg, bgEnd, 0.42), hovEnd, isDark ? 0.48 : 0.34);
        var hoverG = MakeLinear(0.12, 0.08, 0.88, 0.92, machinedHoverHi, machinedHoverLo);

        var bevel = MakeLinear(0.12, 0.08, 0.88, 0.92,
            WithAlpha(Colors.White, isDark ? (byte)0x84 : (byte)0xEE),
            Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
            WithAlpha(Colors.Black, isDark ? (byte)0xC4 : (byte)0x72));

        var sheen = MakeLinear(0, 0, 1, 1,
            Color.FromArgb(0x6E, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF));

        var hub = MakeRadial(0.38, 0.34, 0.72, Mix(bg, Colors.White, isDark ? 0.14 : 0.70), Shift(bgEnd, -6));

        var plateTop = Mix(bg, bgEnd, 0.32);
        var plateBot = Shift(bgEnd, isDark ? -4 : -6);
        var plateWall = isDark ? Color.FromRgb(0x05, 0x0E, 0x16) : Shift(Mix(bgEnd, accent, 0.25), -42);

        var subTop = Mix(bg, accent, 0.16);
        var subBot = Mix(bgEnd, hovEnd, 0.20);
        var subHovTop = Mix(hov, Colors.White, 0.26);
        var subHovBot = hovEnd;

        var pillBg = FreezeBrush(isDark ? Mix(bgEnd, bg, 0.22) : Color.FromRgb(0xFC, 0xFE, 0xFF));
        var pillBorder = FreezeBrush(Mix(accent, Colors.White, isDark ? 0.25 : 0.0));
        var pillText = FreezeBrush(isDark ? Color.FromRgb(0xEA, 0xF8, 0xFF) : Color.FromRgb(0x1A, 0x32, 0x40));
        var pillBottom = FreezeBrush(isDark ? Color.FromRgb(0x04, 0x0B, 0x12) : Color.FromRgb(0x8B, 0xAE, 0xC1));

        return new Radial3DPalette
        {
            Style = Radial3DStyle.MachinedDeck,
            IsDark = isDark,
            SizeScale = sc,
            TextNormal = textNorm,
            TextHover = textHov,
            IconNormal = textNorm,
            IconHover = textHov,
            IconSeat = FreezeBrush(isDark ? Color.FromArgb(0x44, 0x00, 0x00, 0x00) : Color.FromArgb(0x24, 0x00, 0x00, 0x00)),
            BadgeBg = badgeBg,
            BadgeText = badgeTxt,
            IndicatorBrush = indicator,
            PillBg = pillBg,
            PillBorder = pillBorder,
            PillText = pillText,
            PillThickBottom = pillBottom,

            MachinedWall = wallBrush,
            MachinedRimGlow = FreezeBrush(accent),
            MachinedDisc = disc,
            MachinedInner = inner,
            MachinedOuter = outer,
            MachinedThird = third,
            MachinedEmpty = empty,
   // 未装键凹槽底：上沿更深（内阴影）、下沿略亮，整体明显暗于已装键顶面，沉在底盘上
            MachinedWell = MakeLinear(0.15, 0.10, 0.85, 0.90,
                isDark ? Mix(bgEnd, Colors.Black, 0.62) : Shift(Mix(bgEnd, bg, 0.30), -34),
                isDark ? Mix(bgEnd, Colors.Black, 0.46) : Shift(Mix(bgEnd, bg, 0.30), -18)),
            MachinedWellStroke = FreezeBrush(WithAlpha(Parse(t.WheelBorder), isDark ? (byte)0x36 : (byte)0x60)),
            MachinedHover = hoverG,
            MachinedSectorWall = FreezeBrush(Shift(bgEnd, isDark ? -12 : -46)),
            MachinedSectorWallEdge = FreezeBrush(Shift(bgEnd, isDark ? -24 : -64)),
            MachinedBevel = bevel,
            MachinedBevelHover = FreezeBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
            MachinedStroke = FreezeBrush(WithAlpha(Mix(Parse(t.WheelBorder), accent, 0.35), isDark ? (byte)0x8A : (byte)0xA0)),
            MachinedStrokeHover = FreezeBrush(Mix(accent, Colors.White, 0.48)),
            MachinedStrokeEmpty = FreezeBrush(WithAlpha(Parse(t.WheelBorder), isDark ? (byte)0x38 : (byte)0x55)),
            MachinedSheen = sheen,
            MachinedHub = hub,
            MachinedPlate = MakeLinear(0.15, 0.10, 0.85, 0.90, plateTop, plateBot),
            MachinedPlateWall = FreezeBrush(plateWall),
            MachinedPlateStroke = FreezeBrush(WithAlpha(accent, 0xB0)),
            MachinedSubWall = subWall,
            MachinedSubCapNormal = MakeRadial(0.32, 0.26, 0.74, subTop, subBot),
            MachinedSubCapHover = MakeRadial(0.32, 0.26, 0.74, subHovTop, subHovBot),
            MachinedSubRim = FreezeBrush(accent),

            DeskShadow = deskShadow,
            ElevShadow = elevShadow,
            HoverShadow = hoverShadow,
            SubShadow = subShadow,
            SubHoverShadow = subHoverShadow
        };
    }

    private static Radial3DPalette CreateHardware(
        RadialWheelThemeProfile t, double sc, bool isDark,
        Brush textNorm, Brush textHov, Brush badgeBg, Brush badgeTxt, Brush indicator,
        Effect? deskShadow, Effect? elevShadow, Effect? hoverShadow, Effect? subShadow, Effect? subHoverShadow)
    {
        var bg = Parse(t.WheelBackground);
        var bgEnd = string.IsNullOrWhiteSpace(t.WheelBackgroundEnd) ? Shift(bg, isDark ? -18 : -14) : Parse(t.WheelBackgroundEnd);
        var hov = Parse(t.WheelHighlight);
        var hovEnd = string.IsNullOrWhiteSpace(t.WheelHighlightEnd) ? Shift(hov, -26) : Parse(t.WheelHighlightEnd);
        var accent = Parse(t.Accent);
        var border = Parse(t.WheelBorder);

   // 机身/键帽/微灯全部跟随当前轮盘风格派生：深色主题→同色系深色金属；浅色主题→同色系浅色金属
        Color bezelHi = isDark ? Mix(bg, Colors.White, 0.22) : Mix(bg, Colors.White, 0.45);
        Color bezelLo = isDark ? Mix(bgEnd, bg, 0.35) : Shift(Mix(bgEnd, accent, 0.28), -14);
        Color trough = isDark ? Mix(bgEnd, Colors.Black, 0.46) : Shift(Mix(bgEnd, accent, 0.30), -52);
        Color troughInner = isDark ? Mix(bgEnd, Colors.Black, 0.64) : Shift(Mix(bgEnd, accent, 0.36), -70);
        Color keyInnerHi = isDark ? Mix(bg, Colors.White, 0.26) : Mix(bg, Colors.White, 0.55);
        Color keyInnerLo = isDark ? Mix(bg, bgEnd, 0.26) : Mix(bg, bgEnd, 0.36);
        Color keyOuterHi = isDark ? Mix(bg, Colors.White, 0.12) : Mix(bg, Colors.White, 0.35);
        Color keyOuterLo = isDark ? Mix(bg, bgEnd, 0.42) : Mix(bg, bgEnd, 0.48);
        Color skirt = isDark ? Shift(bgEnd, -26) : Shift(Mix(bgEnd, accent, 0.32), -52);
   // 悬停保留键帽材质（键帽底色混入强调色）+ 强调描边/微灯光晕，不再整面高亮青
        Color hovHi = Mix(keyOuterHi, hov, isDark ? 0.46 : 0.34);
        Color hovLo = Mix(keyOuterLo, hovEnd, isDark ? 0.52 : 0.38);
        Color actHi = Mix(hov, accent, 0.55);
        Color actLo = Mix(hovEnd, accent, 0.35);

   // 微灯沿用当前主题强调色，悬停点亮与轮盘强调色一致
        var ledOn = FreezeBrush(accent);
        var ledOff = FreezeBrush(isDark ? Mix(bg, Colors.White, 0.42) : Shift(Mix(bgEnd, accent, 0.36), -28));

        var wall = isDark
            ? MakeHoriz5(
                Shift(Mix(bgEnd, bg, 0.10), -6),
                Mix(bg, accent, 0.18),
                Mix(bg, Colors.White, 0.30),
                Mix(bgEnd, accent, 0.14),
                Shift(bgEnd, -12))
            : MakeHoriz5(
                Shift(Mix(bgEnd, accent, 0.34), -58),
                Shift(Mix(bgEnd, accent, 0.26), -30),
                Mix(bg, Colors.White, 0.55),
                Shift(Mix(bgEnd, accent, 0.30), -34),
                Shift(Mix(bgEnd, accent, 0.40), -64));

        var subWall = isDark
            ? MakeHoriz5(
                Shift(bgEnd, -10),
                Mix(hovEnd, bg, 0.40),
                Mix(hov, Colors.White, 0.28),
                Mix(hovEnd, bgEnd, 0.55),
                Shift(bgEnd, -18))
            : MakeHoriz5(
                Shift(Mix(bgEnd, accent, 0.36), -60),
                Shift(Mix(hov, bgEnd, 0.55), -28),
                Mix(hov, Colors.White, 0.42),
                Mix(hovEnd, bgEnd, 0.45),
                Shift(Mix(bgEnd, accent, 0.42), -66));

        var bevelHi = FreezeBrush(isDark
            ? Color.FromArgb(0x68, 0xF5, 0xF8, 0xFF)
            : Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF));
        var bevelLo = FreezeBrush(isDark
            ? Color.FromArgb(0xC2, 0x00, 0x00, 0x00)
            : WithAlpha(Shift(Mix(bgEnd, accent, 0.35), -74), 0x92));

        var pillBg = FreezeBrush(isDark ? Mix(bgEnd, bg, 0.22) : Color.FromRgb(0xFC, 0xFE, 0xFF));
        var pillText = FreezeBrush(Parse(t.WheelText));

        var ledGlow = new BlurEffect { Radius = Math.Max(3.0, 4.0 * sc), KernelType = KernelType.Gaussian };
        ledGlow.Freeze();

        return new Radial3DPalette
        {
            Style = Radial3DStyle.TactileHardware,
            IsDark = isDark,
            SizeScale = sc,
            TextNormal = textNorm,
            TextHover = textHov,
            IconNormal = textNorm,
            IconHover = textHov,
            IconSeat = FreezeBrush(isDark ? Color.FromArgb(0x48, 0x00, 0x00, 0x00) : Color.FromArgb(0x26, 0x00, 0x00, 0x00)),
            BadgeBg = badgeBg,
            BadgeText = badgeTxt,
            IndicatorBrush = indicator,
            PillBg = pillBg,
            PillBorder = FreezeBrush(accent),
            PillText = pillText,
            PillThickBottom = FreezeBrush(isDark ? Shift(bgEnd, -6) : Shift(Mix(bgEnd, accent, 0.30), -30)),

            HardwareWall = wall,
            HardwareFootEdge = FreezeBrush(isDark ? Mix(bgEnd, Colors.Black, 0.35) : Shift(Mix(bgEnd, accent, 0.40), -62)),
            HardwareBezel = MakeLinear(0.15, 0.10, 0.85, 0.90, bezelHi, bezelLo),
            HardwareTrough = FreezeBrush(trough),
   // 未装键空槽底：暗主题用深色铣槽腔色；浅主题向白提亮但保留明显灰蓝凹槽，避免与白色键帽混在一起
            HardwareWell = FreezeBrush(isDark ? trough : Mix(trough, Colors.White, 0.34)),
            HardwareWellStroke = FreezeBrush(isDark ? troughInner : Mix(troughInner, Colors.White, 0.30)),
            HardwareTroughInner = FreezeBrush(troughInner),
            HardwareKeyInner = MakeLinear(0.12, 0.08, 0.88, 0.92, keyInnerHi, keyInnerLo),
            HardwareKeyOuter = MakeLinear(0.12, 0.08, 0.88, 0.92, keyOuterHi, keyOuterLo),
            HardwareKeySkirt = FreezeBrush(skirt),
            HardwareKeyHover = MakeLinear(0.12, 0.08, 0.88, 0.92, hovHi, hovLo),
            HardwareKeyActive = MakeLinear(0.12, 0.08, 0.88, 0.92, actHi, actLo),
            HardwareBevelHi = bevelHi,
            HardwareBevelLo = bevelLo,
            HardwareHub = MakeRadial(0.36, 0.32, 0.70,
                isDark ? Mix(bg, Colors.White, 0.22) : Mix(bg, Colors.White, 0.30),
                isDark ? Mix(bg, bgEnd, 0.62) : Shift(Mix(bgEnd, accent, 0.22), -12)),
            HardwareLedOff = ledOff,
            HardwareLedOn = ledOn,
            HardwareTray = MakeLinear(0.15, 0.10, 0.85, 0.90,
                isDark ? Mix(bg, Colors.White, 0.12) : Mix(bg, Colors.White, 0.40),
                isDark ? Mix(bg, bgEnd, 0.55) : Mix(bgEnd, bg, 0.20)),
            HardwareTrayWall = subWall,
            HardwareTrayStroke = FreezeBrush(isDark ? Mix(border, Colors.White, 0.22) : Mix(border, accent, 0.45)),
            HardwareSubCapNormal = MakeRadial(0.34, 0.28, 0.72,
                isDark ? Mix(bg, Colors.White, 0.20) : Mix(bg, Colors.White, 0.45),
                isDark ? Mix(bg, bgEnd, 0.42) : Mix(bg, bgEnd, 0.52)),
            HardwareSubCapHover = MakeRadial(0.34, 0.28, 0.72,
                isDark ? Mix(hov, Colors.White, 0.22) : Mix(hov, Colors.White, 0.32),
                hovEnd),
            HardwareSubSkirt = FreezeBrush(skirt),
            HardwareSubSlotShadow = FreezeBrush(isDark
                ? Color.FromArgb(0xA6, 0x00, 0x00, 0x00)
                : WithAlpha(Shift(Mix(bgEnd, accent, 0.35), -80), 0x55)),

            DeskShadow = deskShadow,
            ElevShadow = elevShadow,
            HoverShadow = hoverShadow,
            SubShadow = subShadow,
            SubHoverShadow = subHoverShadow,
            LedGlow = ledGlow
        };
    }

    private static Radial3DPalette CreateHolo(
        RadialWheelThemeProfile t, double sc, bool isDark,
        Brush textNorm, Brush textHov, Brush badgeBg, Brush badgeTxt, Brush indicator,
        Effect? deskShadow, Effect? elevShadow, Effect? hoverShadow, Effect? subShadow, Effect? subHoverShadow)
    {
        var accent = Parse(t.Accent);
        var hov = Parse(t.WheelHighlight);
        var bg = Parse(t.WheelBackground);
        var bgEnd = string.IsNullOrWhiteSpace(t.WheelBackgroundEnd) ? Shift(bg, -18) : Parse(t.WheelBackgroundEnd);

   // 光学主光为冷锐主题高光，焦散/选中强调用温暖琥珀（浅色主题加深确保对比度）
        Color cyan = isDark ? Mix(accent, Color.FromRgb(0x7C, 0xE8, 0xFF), 0.55) : Mix(accent, Color.FromRgb(0x16, 0x6E, 0x94), 0.45);
        Color amber = isDark ? Color.FromRgb(0xFF, 0xB4, 0x54) : Color.FromRgb(0xD9, 0x73, 0x16);

   // 全息玻璃：压低底座与盘面不透明度，保留清晰玻璃边缘高光，底座不再像实心蓝灰块
        Color baseTop = isDark
            ? WithAlpha(Mix(bgEnd, Color.FromRgb(0x10, 0x1A, 0x26), 0.55), 0xBC)
            : WithAlpha(Mix(bg, Colors.White, 0.45), 0xCA);
        Color secInner = isDark
            ? WithAlpha(Mix(bg, Color.FromRgb(0x1A, 0x2C, 0x3E), 0.55), 0xDC)
            : WithAlpha(Mix(bg, Colors.White, 0.50), 0xDC);
        Color secOuter = isDark
            ? WithAlpha(Mix(bgEnd, bg, 0.45), 0xCC)
            : WithAlpha(Mix(bg, bgEnd, 0.50), 0xD0);
        Color secThird = isDark
            ? WithAlpha(bgEnd, 0xCA)
            : WithAlpha(bgEnd, 0xD0);
        Color secEmpty = isDark
            ? WithAlpha(Shift(bgEnd, -10), 0x98)
            : WithAlpha(Mix(bgEnd, Color.FromRgb(0xD8, 0xE2, 0xEA), 0.35), 0xA8);

        Color hovTop = WithAlpha(Mix(hov, accent, 0.32), 0xEC);
        Color tileTop = isDark
            ? WithAlpha(Mix(bgEnd, Color.FromRgb(0x14, 0x2A, 0x3E), 0.60), 0xF4)
            : WithAlpha(Mix(bg, Colors.White, 0.65), 0xF5);
        Color tileHovTop = isDark
            ? Color.FromRgb(0x36, 0x28, 0x16)
            : Color.FromRgb(0xFF, 0xF3, 0xE2);

        var pillBg = FreezeBrush(isDark ? Color.FromRgb(0x0A, 0x12, 0x1C) : Color.FromRgb(0xFC, 0xFE, 0xFF));
        var pillText = FreezeBrush(isDark ? Color.FromRgb(0xFF, 0xE6, 0xBE) : Color.FromRgb(0x8A, 0x42, 0x06));

        return new Radial3DPalette
        {
            Style = Radial3DStyle.TiltedHolo,
            IsDark = isDark,
            SizeScale = sc,
            TextNormal = isDark ? FreezeBrush(Color.FromRgb(0xC8, 0xEC, 0xF8)) : FreezeBrush(Color.FromRgb(0x18, 0x36, 0x48)),
            TextHover = textHov,
            IconNormal = isDark ? FreezeBrush(Color.FromRgb(0xE2, 0xF8, 0xFF)) : FreezeBrush(Color.FromRgb(0x16, 0x3A, 0x4E)),
            IconHover = textHov,
            IconSeat = FreezeBrush(isDark ? Color.FromArgb(0x44, 0x00, 0x00, 0x00) : Color.FromArgb(0x24, 0x00, 0x00, 0x00)),
            BadgeBg = badgeBg,
            BadgeText = badgeTxt,
            IndicatorBrush = FreezeBrush(cyan),
            PillBg = pillBg,
            PillBorder = FreezeBrush(amber),
            PillText = pillText,
            PillThickBottom = FreezeBrush(isDark ? Color.FromRgb(0x04, 0x08, 0x0E) : Color.FromRgb(0x7B, 0x98, 0xAC)),

            HoloDeskShadow = isDark ? Color.FromArgb(0x62, 0x00, 0x04, 0x0A) : Color.FromArgb(0x2C, 0x10, 0x2A, 0x3C),
   // 底部光学微光环跟随当前轮盘主题强调色（不再硬编码棕琥珀，避免与浅色/冷色主题割裂）
            HoloCaustic = WithAlpha(Mix(accent, cyan, 0.45), isDark ? (byte)0x48 : (byte)0x38),
            HoloBaseWallLit = WithAlpha(Mix(cyan, Colors.White, isDark ? 0.12 : 0.30), 0x78),
            HoloBaseWallDark = isDark ? Color.FromArgb(0x9C, 0x0A, 0x16, 0x22) : Color.FromArgb(0xA2, 0x5E, 0x86, 0x9E),
            HoloBaseTop = baseTop,
            HoloBaseStroke = WithAlpha(cyan, 0x8C),
            HoloRingGuide = WithAlpha(cyan, 0x2A),

            HoloSectorTopInner = secInner,
            HoloSectorTopOuter = secOuter,
            HoloSectorTopThird = secThird,
            HoloSectorTopEmpty = secEmpty,
            HoloSectorWallLit = WithAlpha(Mix(cyan, bg, 0.40), 0xCC),
            HoloSectorWallDark = isDark ? Color.FromArgb(0xE4, 0x0C, 0x16, 0x22) : Color.FromArgb(0xDC, 0x56, 0x7B, 0x92),
            HoloSectorHoverTop = hovTop,
            HoloSectorHoverWallLit = WithAlpha(Mix(cyan, Colors.White, 0.45), 0xEE),
            HoloSectorHoverWallDark = WithAlpha(Mix(hov, Colors.Black, 0.35), 0xE6),
            HoloSectorHoverStroke = Mix(cyan, Colors.White, 0.52),
            HoloSectorStroke = WithAlpha(cyan, isDark ? (byte)0x78 : (byte)0x88),
            HoloSectorParentStroke = amber,

            HoloHubTop = isDark ? Color.FromArgb(0xF5, 0x10, 0x21, 0x31) : Color.FromArgb(0xF5, 0xF4, 0xFA, 0xFD),
            HoloHubWallLit = WithAlpha(cyan, 0xBC),
            HoloHubWallDark = isDark ? Color.FromArgb(0xE6, 0x10, 0x26, 0x36) : Color.FromArgb(0xDC, 0x4F, 0x76, 0x8E),

            HoloSubArc = WithAlpha(cyan, 0x7A),
            HoloBeamNormal = WithAlpha(cyan, 0x84),
            HoloBeamHover = amber,
            HoloGroundDotNormal = WithAlpha(cyan, 0x44),
            HoloGroundDotHover = WithAlpha(amber, 0x78),

            HoloTileTop = tileTop,
            HoloTileWallLit = WithAlpha(Mix(cyan, Colors.White, 0.20), 0xCC),
            HoloTileWallDark = isDark ? Color.FromArgb(0xE2, 0x16, 0x48, 0x66) : Color.FromArgb(0xDC, 0x50, 0x7E, 0x9A),
            HoloTileStroke = Mix(cyan, Colors.White, 0.25),
            HoloTileHoverTop = tileHovTop,
            HoloTileHoverWallLit = Color.FromArgb(0xF0, 0xFF, 0xD4, 0x8A),
            HoloTileHoverWallDark = isDark ? Color.FromArgb(0xEC, 0xB0, 0x6A, 0x1C) : Color.FromArgb(0xE8, 0xC4, 0x6A, 0x16),
            HoloTileHoverStroke = amber,
            HoloPillBorder = amber,
            HoloPillBg = pillBg,
            HoloPillText = pillText,

            DeskShadow = deskShadow,
            ElevShadow = elevShadow,
            HoverShadow = hoverShadow,
            SubShadow = subShadow,
            SubHoverShadow = subHoverShadow
        };
    }

   // ==================== 颜色与画刷辅助（全部冻结） ====================

    internal static Color Parse(string hex)
        => RadialWheelDecorations.HexColor(hex);

    internal static Color WithAlpha(Color c, byte a)
        => Color.FromArgb(a, c.R, c.G, c.B);

    internal static Color Shift(Color c, int delta)
        => Color.FromArgb(c.A,
            (byte)Math.Clamp(c.R + delta, 0, 255),
            (byte)Math.Clamp(c.G + delta, 0, 255),
            (byte)Math.Clamp(c.B + delta, 0, 255));

    internal static Color Mix(Color a, Color b, double t)
    {
        double k = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * k),
            (byte)Math.Round(a.R + (b.R - a.R) * k),
            (byte)Math.Round(a.G + (b.G - a.G) * k),
            (byte)Math.Round(a.B + (b.B - a.B) * k));
    }

    private static SolidColorBrush FreezeBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeLinear(double x1, double y1, double x2, double y2, Color c0, Color c1)
    {
        var g = new LinearGradientBrush(c0, c1, new Point(x1, y1), new Point(x2, y2));
        g.Freeze();
        return g;
    }

    private static LinearGradientBrush MakeLinear(double x1, double y1, double x2, double y2, Color c0, Color c1, Color c2)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2) };
        g.GradientStops.Add(new GradientStop(c0, 0));
        g.GradientStops.Add(new GradientStop(c1, 0.48));
        g.GradientStops.Add(new GradientStop(c2, 1));
        g.Freeze();
        return g;
    }

    private static LinearGradientBrush MakeHoriz5(Color c0, Color c1, Color c2, Color c3, Color c4)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        g.GradientStops.Add(new GradientStop(c0, 0.0));
        g.GradientStops.Add(new GradientStop(c1, 0.25));
        g.GradientStops.Add(new GradientStop(c2, 0.50));
        g.GradientStops.Add(new GradientStop(c3, 0.75));
        g.GradientStops.Add(new GradientStop(c4, 1.0));
        g.Freeze();
        return g;
    }

    private static RadialGradientBrush MakeRadial(double cx, double cy, double r, Color c0, Color c1)
    {
        var g = new RadialGradientBrush(c0, c1) { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = r, RadiusY = r };
        g.Freeze();
        return g;
    }

    private static RadialGradientBrush MakeRadial(double cx, double cy, double r, Color c0, Color c1, Color c2)
    {
        var g = new RadialGradientBrush
        {
            Center = new Point(cx, cy),
            GradientOrigin = new Point(cx, cy),
            RadiusX = r,
            RadiusY = r
        };
        g.GradientStops.Add(new GradientStop(c0, 0.0));
        g.GradientStops.Add(new GradientStop(c1, 0.56));
        g.GradientStops.Add(new GradientStop(c2, 1.0));
        g.Freeze();
        return g;
    }

    private static DropShadowEffect FreezeShadow(Color color, double dir, double depth, double blur, double opacity)
    {
        var fx = new DropShadowEffect
        {
            Color = color,
            Direction = 270,
            ShadowDepth = depth,
            BlurRadius = blur,
            Opacity = opacity
        };
        fx.Freeze();
        return fx;
    }
}
