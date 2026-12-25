using System;
using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core;

/// <summary>
/// 动作面板调色板：与轮盘风格一一对应，比的 14 色多一个「背景渐变外缘色」。
/// 背景按「中心亮 → 外缘暗」的径向渐变渲染（与轮盘整盘径向渐变同一观感）。
/// 纯数据、无 WPF 依赖，便于离线测试；WPF 层负责把十六进制串转成画刷（背景为渐变时转 <c>LinearGradientBrush</c>）。
/// </summary>
public sealed record PanelStyleColors(
    string PanelBackground,
    string PanelBackgroundEnd,
    string PanelBorder,
    string SlotBackground,
    string SlotBorder,
    string SlotHoverBackground,
    string SlotHoverBorder,
    string Accent,
    string TextPrimary,
    string TextSecondary,
    string TextMuted,
    string TextFaint,
    string ToolHoverBackground,
    string CurrentTabBackground,
    string TextOnAccent)
{
   /// <summary>是否使用背景渐变（外缘色非空且与中心色不同）。</summary>
    public bool HasGradient => !string.IsNullOrWhiteSpace(PanelBackgroundEnd)
                              && !string.Equals(PanelBackgroundEnd, PanelBackground, StringComparison.OrdinalIgnoreCase);
}

/// <summary>动作面板风格档案：Id/Name 与轮盘风格保持一致，便于「轮盘 + 面板」成套搭配。</summary>
public sealed record PanelStyleProfile(string Id, string Name, bool IsDark, PanelStyleColors Colors);

/// <summary>
/// 内置面板风格目录：9 款，Id 与 <c>RadialWheelTheme</c> 完全对齐
/// （deepglow / neon / aurora / ember / frost / paperglow / obsidiannight / grovemist / glacierlight）。
/// 把经典四款与「笔刷架」改名并换 Id（旧 Id 由 <see cref="StyleIdMigration"/> 自动映射）；
/// 移除「羊皮纸 Parchment」，默认改为深色的「深海辉光 Deepglow」（<see cref="DefaultId"/>）。
/// </summary>
public static class PanelStyles
{
    private static readonly PanelStyleProfile[] Presets =
    [

        new("deepglow", "深海辉光 Deepglow", IsDark: true, new PanelStyleColors(
            PanelBackground: "#1B3E58", PanelBackgroundEnd: "#03080D", PanelBorder: "#2C6E93",
            SlotBackground: "#0F2436", SlotBorder: "#245068",
            SlotHoverBackground: "#16394F", SlotHoverBorder: "#39C8F2", Accent: "#39C8F2",
            TextPrimary: "#CFE9F7", TextSecondary: "#A7CEE3", TextMuted: "#6E93AA", TextFaint: "#4E7085",
            ToolHoverBackground: "#1B3F58", CurrentTabBackground: "#1A7FA6", TextOnAccent: "#04202E")),

        new("neon", "霓虹赛博 Neon", IsDark: true, new PanelStyleColors(
            PanelBackground: "#2B1441", PanelBackgroundEnd: "#050109", PanelBorder: "#6A3290",
            SlotBackground: "#1B0F2A", SlotBorder: "#3E2759",
            SlotHoverBackground: "#2A1440", SlotHoverBorder: "#FF4FD8", Accent: "#FF4FD8",
            TextPrimary: "#EFE2FB", TextSecondary: "#CDB6E6", TextMuted: "#9A80B8", TextFaint: "#6E5A8A",
            ToolHoverBackground: "#2E1A46", CurrentTabBackground: "#A32C9B", TextOnAccent: "#FFFFFF")),

        new("aurora", "极光 Aurora", IsDark: true, new PanelStyleColors(
            PanelBackground: "#143E39", PanelBackgroundEnd: "#010806", PanelBorder: "#2E6E66",
            SlotBackground: "#0C2523", SlotBorder: "#275750",
            SlotHoverBackground: "#123B36", SlotHoverBorder: "#45D6B0", Accent: "#45D6B0",
            TextPrimary: "#DAF6EE", TextSecondary: "#B4DCD1", TextMuted: "#7FA79D", TextFaint: "#5A7C74",
            ToolHoverBackground: "#15423C", CurrentTabBackground: "#1E7F6A", TextOnAccent: "#04231C")),

        new("ember", "熔金 Ember", IsDark: true, new PanelStyleColors(
            PanelBackground: "#3D2A13", PanelBackgroundEnd: "#080402", PanelBorder: "#8C6130",
            SlotBackground: "#241708", SlotBorder: "#5A3C1A",
            SlotHoverBackground: "#3A2610", SlotHoverBorder: "#F5A93E", Accent: "#F5A93E",
            TextPrimary: "#FAEAD4", TextSecondary: "#DFC7A6", TextMuted: "#AC9068", TextFaint: "#82694A",
            ToolHoverBackground: "#45301A", CurrentTabBackground: "#A9711F", TextOnAccent: "#2A1503")),

   // 对照「霜白」参考设计——近白盘面、边缘泛淡青，细描边，几乎无投影
        new("frost", "霜白 Frost", IsDark: false, new PanelStyleColors(
            PanelBackground: "#FFFFFF", PanelBackgroundEnd: "#D5ECF7", PanelBorder: "#D5E7EF",
            SlotBackground: "#F1F9FC", SlotBorder: "#D8E8F1",
            SlotHoverBackground: "#E2F3FB", SlotHoverBorder: "#6FAFC8", Accent: "#6FAFC8",
            TextPrimary: "#2A3D47", TextSecondary: "#475B65", TextMuted: "#8AA4AE", TextFaint: "#B0C4CC",
            ToolHoverBackground: "#E6F2F7", CurrentTabBackground: "#6FAFC8", TextOnAccent: "#FFFFFF")),

        new("paperglow", "柔纸微光 Paperglow", IsDark: false, new PanelStyleColors(
            PanelBackground: "#FFFCF5", PanelBackgroundEnd: "#E9DEC5", PanelBorder: "#D8CFB8",
            SlotBackground: "#FFFFFF", SlotBorder: "#E4DCC9",
            SlotHoverBackground: "#FBF2E2", SlotHoverBorder: "#B54735", Accent: "#B54735",
            TextPrimary: "#252820", TextSecondary: "#4A473E", TextMuted: "#8A8677", TextFaint: "#ADA99A",
            ToolHoverBackground: "#E7DFCB", CurrentTabBackground: "#B54735", TextOnAccent: "#FFFFFF")),

        new("obsidiannight", "曜石夜幕 Obsidian Night", IsDark: true, new PanelStyleColors(
            PanelBackground: "#1C2A33", PanelBackgroundEnd: "#060A0D", PanelBorder: "#35545A",
            SlotBackground: "#1F2B31", SlotBorder: "#33474D",
            SlotHoverBackground: "#273B41", SlotHoverBorder: "#63D9CA", Accent: "#63D9CA",
            TextPrimary: "#E8F0EF", TextSecondary: "#C3D6D4", TextMuted: "#85A09E", TextFaint: "#5D7674",
            ToolHoverBackground: "#2A3B41", CurrentTabBackground: "#1B7C74", TextOnAccent: "#0B2220")),

        new("grovemist", "林间晨雾 Grove Mist", IsDark: false, new PanelStyleColors(
            PanelBackground: "#FAFCF6", PanelBackgroundEnd: "#DCE9CF", PanelBorder: "#C6D6BA",
            SlotBackground: "#FFFFFF", SlotBorder: "#DCE7D2",
            SlotHoverBackground: "#EEF6E7", SlotHoverBorder: "#54764D", Accent: "#54764D",
            TextPrimary: "#263B2D", TextSecondary: "#415A46", TextMuted: "#7C8F76", TextFaint: "#A2B099",
            ToolHoverBackground: "#E1EBD7", CurrentTabBackground: "#54764D", TextOnAccent: "#FFFFFF")),

        new("glacierlight", "冰川冷光 Glacier Light", IsDark: false, new PanelStyleColors(
            PanelBackground: "#F1FBFF", PanelBackgroundEnd: "#C6E2F2", PanelBorder: "#B4D5E5",
            SlotBackground: "#FFFFFF", SlotBorder: "#D5E9F3",
            SlotHoverBackground: "#E2F5FF", SlotHoverBorder: "#176B8A", Accent: "#176B8A",
            TextPrimary: "#163745", TextSecondary: "#2F5566", TextMuted: "#6E8C9B", TextFaint: "#9BB4C1",
            ToolHoverBackground: "#CFE6F2", CurrentTabBackground: "#176B8A", TextOnAccent: "#FFFFFF")),

    ];

   /// <summary>全部可选风格（顺序即下拉框顺序：辉光系在前，经典四款改名后排在末尾）。</summary>
   /// <summary>
   /// 当前生效的风格列表（可由 <c>Data/styles.json</c> 覆盖）。
   /// 默认 = 内置目录；<see cref="UseAll"/> 后 = 配置文件内容。
   /// </summary>
    public static IReadOnlyList<PanelStyleProfile> All => _all;

    private static IReadOnlyList<PanelStyleProfile> _all = Presets;

   /// <summary>编译期内置目录（「一份默认配置」，仅在文件读不到/解析失败时使用）。</summary>
    public static IReadOnlyList<PanelStyleProfile> BuiltIn => Presets;

   /// <summary>用外部配置替换生效列表（空列表则保持内置，避免 UI 出现空下拉）。</summary>
    public static void UseAll(IEnumerable<PanelStyleProfile>? styles)
    {
        var list = styles?.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Id)).ToList();
        _all = list is { Count: > 0 } ? list : Presets;
    }

   /// <summary>回退到内置目录（配置文件损坏时调用）。</summary>
    public static void ResetToBuiltIn() => _all = Presets;

   /// <summary>
   /// 默认风格 Id = 深海辉光 Deepglow（；原为柔纸微光）。
   /// </summary>
    public static string DefaultId => StyleIdMigration.DefaultId;

   /// <summary>
   /// 按 Id 解析风格：旧 Id（paper / obsidian / grove / glacier / brushshelf）先经
   /// <see cref="StyleIdMigration"/> 映射到新 Id；未知/空值回退 <see cref="DefaultId"/>。
   /// ★ 外部配置里可能删掉了默认款，所以二级兜底改为「第一款」而不是硬找 DefaultId。
   /// </summary>
    public static PanelStyleProfile Resolve(string? id)
    {
        string key = StyleIdMigration.Normalize(id, DefaultId);

        var found = All.FirstOrDefault(p => string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;

        return All.FirstOrDefault(p => p.Id == DefaultId) ?? All[0];
    }

   /// <summary>是否深色风格（供 UI 判断图标/预览底色）。</summary>
    public static bool IsDark(string? id) => Resolve(id).IsDark;
}
