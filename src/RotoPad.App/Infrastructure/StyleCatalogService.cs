using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RotoPad.App.Views;
using RotoPad.Core;
using RotoPad.Storage.Json;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 外观风格配置的加载/导出/回退。
///
/// 规则（对应「程序里只留一份默认配置」）：
///   1. <c>Data/styles.json</c> 存在且能解析 → 以文件为准（可增删风格）；
///   2. 文件不存在 → 把内置的 9 款（移除羊皮纸）导出成一份可编辑的默认文件，并使用内置；
///   3. 文件损坏 → 备份为 styles.bad-yyyyMMdd-HHmmss.json，回退内置，并重新导出一份干净的默认文件。
///
/// 配置里缺字段的风格会以「内置同 Id 风格」为基底补全，所以用户可以只写想改的几项；
/// 文件里新增的 Id 没有内置基底，则用类型默认值 + 亮度推断明暗。
/// </summary>
public static class StyleCatalogService
{
   /// <summary>移除的风格 Id：配置里残留也忽略。</summary>
    private const string RemovedParchmentId = "parchment";

   /// <summary>配置文件路径：与 config.json 同目录的 Data/styles.json。</summary>
    public static string FilePath => Path.Combine(AppDataLocations.BaseDir, "Data", "styles.json");

   /// <summary>启动时调用：加载或首次导出默认文件；返回 false 表示文件无效、已回退内置。</summary>
    public static bool Initialize() => LoadOrFallback();

   /// <summary>「重新加载」入口：改完 styles.json 后调用（失败则回退内置并重新生成默认文件）。</summary>
    public static bool Reload() => LoadOrFallback();

    private static bool LoadOrFallback()
    {
        var result = StyleCatalog.Load(FilePath);

        if (!result.FileExists)
        {
            ResetToBuiltIn();
            TryExportBuiltIn();
            return true;   // 内置即有效
        }

        if (!result.Success || result.Document is null)
        {
            string? backup = StyleCatalog.BackupBroken(FilePath);
            Logger.Warn($"风格配置无效（{result.Error}），已回退内置默认"
                        + (backup is null ? string.Empty : $"；坏文件备份为 {Path.GetFileName(backup)}"));
            ResetToBuiltIn();
            TryExportBuiltIn();   // 备份后重新生成一份干净的默认文件，方便用户继续改
            return false;
        }

   // ★ 移除「羊皮纸 Parchment」——旧 styles.json 里可能还留着该条目，加载时直接过滤；
   //   配置值若仍指向它，由 StyleIdMigration 映射 / Resolve 回退到新默认「深海辉光 Deepglow」。
        var entries = result.Document.Styles
            .Where(e => !string.Equals(e.Id, RemovedParchmentId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (entries.Count == 0)
        {
            ResetToBuiltIn();
            TryExportBuiltIn();
            return true;
        }

        RadialWheelTheme.UseAll(entries.Select(ToWheelProfile).ToList());
        PanelStyles.UseAll(entries.Select(ToPanelProfile).ToList());
        Logger.Info($"已加载风格配置：{entries.Count} 款（{FilePath}）");
        return true;
    }

    private static void ResetToBuiltIn()
    {
        RadialWheelTheme.ResetToBuiltIn();
        PanelStyles.ResetToBuiltIn();
    }

   // ================================================================
   //  DTO → 运行时档案（缺字段用内置同 Id 补）
   // ================================================================

    private static RadialWheelThemeProfile ToWheelProfile(StyleEntry entry)
    {
        var builtin = RadialWheelTheme.BuiltIn
            .FirstOrDefault(p => string.Equals(p.Id, entry.Id, StringComparison.OrdinalIgnoreCase));

        var p = builtin?.Copy() ?? new RadialWheelThemeProfile { Id = entry.Id };
        p.Id = entry.Id;
        p.Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name;
        if (entry.IsDark.HasValue) p.IsDark = entry.IsDark.Value;

        var d = entry.Wheel;
        if (d is null) return p;

        p.WheelBackground = d.WheelBackground ?? p.WheelBackground;
        p.WheelBackgroundMid = d.WheelBackgroundMid ?? p.WheelBackgroundMid;
        p.WheelBackgroundMidStop = d.WheelBackgroundMidStop ?? p.WheelBackgroundMidStop;
        p.WheelBackgroundEnd = d.WheelBackgroundEnd ?? p.WheelBackgroundEnd;
        p.WheelBorder = d.WheelBorder ?? p.WheelBorder;
        p.WheelHighlight = d.WheelHighlight ?? p.WheelHighlight;
        p.WheelHighlightEnd = d.WheelHighlightEnd ?? p.WheelHighlightEnd;
        p.WheelHighlightText = d.WheelHighlightText ?? p.WheelHighlightText;
        p.WheelText = d.WheelText ?? p.WheelText;
        p.Accent = d.Accent ?? p.Accent;

        p.FontFamily = d.FontFamily ?? p.FontFamily;
        p.CornerRadius = d.CornerRadius ?? p.CornerRadius;
        p.StrokeWidth = d.StrokeWidth ?? p.StrokeWidth;
        p.ShadowBlur = d.ShadowBlur ?? p.ShadowBlur;
        p.ShadowDepth = d.ShadowDepth ?? p.ShadowDepth;
        p.ShadowOpacity = d.ShadowOpacity ?? p.ShadowOpacity;
        p.WheelOpacity = d.WheelOpacity ?? p.WheelOpacity;
        p.Decoration = d.Decoration ?? p.Decoration;
        p.DecorationStrength = d.DecorationStrength ?? p.DecorationStrength;
        p.SectorGap = d.SectorGap ?? p.SectorGap;
        p.DiscBase = d.DiscBase ?? p.DiscBase;

        p.GlowColor = d.GlowColor ?? p.GlowColor;
        p.GlowStrength = d.GlowStrength ?? p.GlowStrength;
        return p;
    }

    private static PanelStyleProfile ToPanelProfile(StyleEntry entry)
    {
        var builtin = PanelStyles.BuiltIn
            .FirstOrDefault(p => string.Equals(p.Id, entry.Id, StringComparison.OrdinalIgnoreCase));

   // 新增风格默认继承「默认款」（浅色的柔纸微光）的其余色值，避免只剩一个颜色时黑底黑字
        var colors = builtin?.Colors ?? DefaultPanelColors();
        var d = entry.Panel;
        if (d is not null)
        {
            colors = colors with
            {
                PanelBackground = d.PanelBackground ?? colors.PanelBackground,
                PanelBackgroundEnd = d.PanelBackgroundEnd ?? colors.PanelBackgroundEnd,
                PanelBorder = d.PanelBorder ?? colors.PanelBorder,
                SlotBackground = d.SlotBackground ?? colors.SlotBackground,
                SlotBorder = d.SlotBorder ?? colors.SlotBorder,
                SlotHoverBackground = d.SlotHoverBackground ?? colors.SlotHoverBackground,
                SlotHoverBorder = d.SlotHoverBorder ?? colors.SlotHoverBorder,
                Accent = d.Accent ?? colors.Accent,
                TextPrimary = d.TextPrimary ?? colors.TextPrimary,
                TextSecondary = d.TextSecondary ?? colors.TextSecondary,
                TextMuted = d.TextMuted ?? colors.TextMuted,
                TextFaint = d.TextFaint ?? colors.TextFaint,
                ToolHoverBackground = d.ToolHoverBackground ?? colors.ToolHoverBackground,
                CurrentTabBackground = d.CurrentTabBackground ?? colors.CurrentTabBackground,
                TextOnAccent = d.TextOnAccent ?? colors.TextOnAccent,
            };
        }

        bool isDark = entry.IsDark
                      ?? builtin?.IsDark
                      ?? IsDarkBackground(colors.PanelBackground);

        return new PanelStyleProfile(
            entry.Id,
            string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name,
            isDark,
            colors);
    }

    private static PanelStyleColors DefaultPanelColors()
    {
        var defaultProfile = PanelStyles.BuiltIn
            .FirstOrDefault(p => p.Id == PanelStyles.DefaultId)
            ?? PanelStyles.BuiltIn[0];
        return defaultProfile.Colors;
    }

   /// <summary>按背景平均亮度粗判明暗（新增风格没写 isDark 时用）。</summary>
    private static bool IsDarkBackground(string hex)
    {
        try
        {
            string h = hex.TrimStart('#');
            if (h.Length == 8) h = h[2..];   // #AARRGGBB
            if (h.Length != 6) return false;
            int r = Convert.ToInt32(h.Substring(0, 2), 16);
            int g = Convert.ToInt32(h.Substring(2, 2), 16);
            int b = Convert.ToInt32(h.Substring(4, 2), 16);
            return (r + g + b) / 3.0 / 255.0 < 0.4;
        }
        catch
        {
            return false;
        }
    }

   // ================================================================
   //  内置档案 → DTO（导出默认 styles.json）
   // ================================================================

    private static void TryExportBuiltIn()
    {
        try
        {
            StyleCatalog.Save(FilePath, BuildBuiltInDocument());
            Logger.Info($"已导出默认风格配置：{FilePath}（可编辑；删除文件即恢复内置默认）");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "导出默认风格配置失败");
        }
    }

    private static StyleCatalogDocument BuildBuiltInDocument()
    {
        var doc = new StyleCatalogDocument { SchemaVersion = StyleCatalog.CurrentSchemaVersion };

        foreach (var w in RadialWheelTheme.BuiltIn)
        {
            var panel = PanelStyles.BuiltIn
                .FirstOrDefault(p => string.Equals(p.Id, w.Id, StringComparison.OrdinalIgnoreCase));

            doc.Styles.Add(new StyleEntry
            {
                Id = w.Id,
                Name = w.Name,
                IsDark = w.IsDark,
                Wheel = ToWheelDto(w),
                Panel = panel is null ? null : ToPanelDto(panel.Colors)
            });
        }

   // 面板里有、轮盘里没有的风格（理论上不会，但别丢数据）
        foreach (var p in PanelStyles.BuiltIn)
        {
            if (doc.Styles.Any(s => string.Equals(s.Id, p.Id, StringComparison.OrdinalIgnoreCase))) continue;
            doc.Styles.Add(new StyleEntry
            {
                Id = p.Id,
                Name = p.Name,
                IsDark = p.IsDark,
                Panel = ToPanelDto(p.Colors)
            });
        }

        return doc;
    }

    private static WheelStyleDto ToWheelDto(RadialWheelThemeProfile p) => new()
    {
        WheelBackground = p.WheelBackground,
        WheelBackgroundMid = p.WheelBackgroundMid,
        WheelBackgroundMidStop = p.WheelBackgroundMidStop,
        WheelBackgroundEnd = p.WheelBackgroundEnd,
        WheelBorder = p.WheelBorder,
        WheelHighlight = p.WheelHighlight,
        WheelHighlightEnd = p.WheelHighlightEnd,
        WheelHighlightText = p.WheelHighlightText,
        WheelText = p.WheelText,
        Accent = p.Accent,
        FontFamily = p.FontFamily,
        CornerRadius = p.CornerRadius,
        StrokeWidth = p.StrokeWidth,
        ShadowBlur = p.ShadowBlur,
        ShadowDepth = p.ShadowDepth,
        ShadowOpacity = p.ShadowOpacity,
        WheelOpacity = p.WheelOpacity,
        Decoration = p.Decoration,
        DecorationStrength = p.DecorationStrength,
        SectorGap = p.SectorGap,
        DiscBase = p.DiscBase,
        GlowColor = p.GlowColor,
        GlowStrength = p.GlowStrength,
    };

    private static PanelStyleDto ToPanelDto(PanelStyleColors c) => new()
    {
        PanelBackground = c.PanelBackground,
        PanelBackgroundEnd = c.PanelBackgroundEnd,
        PanelBorder = c.PanelBorder,
        SlotBackground = c.SlotBackground,
        SlotBorder = c.SlotBorder,
        SlotHoverBackground = c.SlotHoverBackground,
        SlotHoverBorder = c.SlotHoverBorder,
        Accent = c.Accent,
        TextPrimary = c.TextPrimary,
        TextSecondary = c.TextSecondary,
        TextMuted = c.TextMuted,
        TextFaint = c.TextFaint,
        ToolHoverBackground = c.ToolHoverBackground,
        CurrentTabBackground = c.CurrentTabBackground,
        TextOnAccent = c.TextOnAccent,
    };
}
