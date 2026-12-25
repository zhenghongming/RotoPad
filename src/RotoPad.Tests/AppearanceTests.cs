using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>动作面板外观（风格档案）离线测试（纯 Core，无 WPF 依赖）。</summary>
public static class AppearanceTests
{
   /// <summary>
   /// 与轮盘风格（RadialWheelTheme）对齐的 9 个 Id，顺序即下拉框顺序。
   /// 移除「羊皮纸 Parchment」，默认风格改为深色的「深海辉光 Deepglow」。
   /// </summary>
    private static readonly string[] ExpectedIds =
    [
        "deepglow", "neon", "aurora", "ember", "frost",
        "paperglow", "obsidiannight", "grovemist", "glacierlight"
    ];

    public static void Run()
    {
        Console.WriteLine("Appearance(外观风格):");

   // 值：深海辉光 Deepglow；面板默认 4 列 5 行、透明度 95%；弹出位置恒跟随光标
        var cfg = new AppConfig();
        AssertEq("默认风格为 DefaultId", cfg.PanelStyle, PanelStyles.DefaultId);
        AssertEq("默认风格 Id", PanelStyles.DefaultId, "deepglow");
        AssertEq("默认动作页面板透明度 95%", cfg.PanelOpacity, 0.95);
        AssertEq("默认面板列数 4", cfg.PanelColumns, 4);
        AssertEq("默认面板行数 5", cfg.PanelRows, 5);
        AssertEq("默认弹框界面色调为深色", cfg.UiTheme, "dark");   // 深浅双主题默认改为深色

   // 目录本身：移除羊皮纸后共 9 款
        var all = PanelStyles.All;
        Assert("共 9 款风格", all.Count == 9, $"count={all.Count}");
        Assert("风格 Id 与轮盘风格一一对应", all.Select(s => s.Id).SequenceEqual(ExpectedIds),
            string.Join(",", all.Select(s => s.Id)));
        Assert("羊皮纸已从动作页风格移除", all.All(s => s.Id != "parchment"));
        Assert("风格 Id 唯一", all.Select(s => s.Id).Distinct().Count() == all.Count);
        Assert("风格名唯一", all.Select(s => s.Name).Distinct().Count() == all.Count);

   // 默认项为深色的深海辉光（位于列表第一项）
        AssertEq("默认项为深海辉光且位于第一项", all[0].Id, PanelStyles.DefaultId);
        Assert("默认项为深色", PanelStyles.Resolve(PanelStyles.DefaultId).IsDark);
        AssertEq("旧羊皮纸配置回退深海辉光", PanelStyles.Resolve("parchment").Id, "deepglow");

   // 旧 Id 映射到新 Id（改名不做静默回退，否则用户的选择会丢）
        AssertEq("旧 Id paper → paperglow", PanelStyles.Resolve("paper").Id, "paperglow");
        AssertEq("旧 Id obsidian → obsidiannight", PanelStyles.Resolve("obsidian").Id, "obsidiannight");
        AssertEq("旧 Id grove → grovemist", PanelStyles.Resolve("grove").Id, "grovemist");
        AssertEq("旧 Id glacier → glacierlight", PanelStyles.Resolve("glacier").Id, "glacierlight");
        AssertEq("旧 Id brushshelf → deepglow", PanelStyles.Resolve("brushshelf").Id, "deepglow");
        AssertEq("旧 Id 映射大小写不敏感", PanelStyles.Resolve("PAPER").Id, "paperglow");

   // 未知/空值回退默认项（而不是第一项）
        AssertEq("未知 Id 回退默认项", PanelStyles.Resolve("classic").Id, PanelStyles.DefaultId);
        AssertEq("空 Id 回退默认项", PanelStyles.Resolve(null).Id, PanelStyles.DefaultId);
        AssertEq("空白 Id 回退默认项", PanelStyles.Resolve("  ").Id, PanelStyles.DefaultId);
        AssertEq("Id 解析大小写不敏感", PanelStyles.Resolve("PAPERGLOW").Id, "paperglow");

   // 每款：色值合法、悬停边框=强调色、背景与文字对比足够、背景确为渐变
        foreach (var style in all)
        {
            var c = style.Colors;
            Assert($"{style.Id} 色值均为 #RRGGBB", new[]
            {
                c.PanelBackground, c.PanelBackgroundEnd, c.PanelBorder, c.SlotBackground, c.SlotBorder,
                c.SlotHoverBackground, c.SlotHoverBorder, c.Accent, c.TextPrimary, c.TextSecondary,
                c.TextMuted, c.TextFaint, c.ToolHoverBackground, c.CurrentTabBackground, c.TextOnAccent
            }.All(IsHexColor), "存在非法色值");

            Assert($"{style.Id} 悬停边框与强调色一致", c.SlotHoverBorder == c.Accent,
                $"{c.SlotHoverBorder} vs {c.Accent}");

            Assert($"{style.Id} 背景为双色渐变", c.HasGradient
                && c.PanelBackgroundEnd != c.PanelBackground, c.PanelBackgroundEnd);

            double lightest = Math.Max(Luma(c.PanelBackground), Luma(c.PanelBackgroundEnd));
            double darkest = Math.Min(Luma(c.PanelBackground), Luma(c.PanelBackgroundEnd));
            double primary = Luma(c.TextPrimary);
            double deltaFar = Math.Abs(lightest - primary);
            double deltaNear = Math.Abs(darkest - primary);
            Assert($"{style.Id} 文字与渐变两端对比足够", deltaFar > 0.35 && deltaNear > 0.3,
                $"far={deltaFar:F2}, near={deltaNear:F2}");

   // 卡片底色与主文字也要能看清（深色风格卡片偏暗、浅色风格卡片偏亮）
            Assert($"{style.Id} 卡片文字对比足够", Math.Abs(Luma(c.SlotBackground) - primary) > 0.35,
                $"{c.SlotBackground} vs {c.TextPrimary}");

   // 明暗标记应与背景亮度一致（供 UI 判断图标/预览底色）
            bool darkByLuma = Luma(c.PanelBackground) < 0.4;
            Assert($"{style.Id} 明暗标记与背景亮度一致", darkByLuma == style.IsDark,
                $"IsDark={style.IsDark}, luma={Luma(c.PanelBackground):F2}");
        }

   // 强调色互不相同（便于肉眼区分风格）
        var accents = all.Select(s => s.Colors.Accent).ToList();
        Assert($"{all.Count} 款强调色互不相同", accents.Distinct().Count() == accents.Count,
            string.Join(",", accents));

   // Id 迁移表的纯逻辑
        AssertEq("Normalize 空值取默认", StyleIdMigration.Normalize(null, "paperglow"), "paperglow");
        AssertEq("Normalize 旧值映射（大小写不敏感）",
            StyleIdMigration.Normalize("Grove", "x"), "grovemist");
        AssertEq("Normalize 新值原样返回", StyleIdMigration.Normalize("neon", "x"), "neon");
        Assert("IsLegacy 只认旧 Id",
            StyleIdMigration.IsLegacy("brushshelf") && !StyleIdMigration.IsLegacy("deepglow"));

   // 浮层「选中底色」用强调色 + 半透明合成，验证工具函数
        AssertEq("WithAlpha：#RRGGBB 加 alpha", RotoPad.Core.ColorHex.WithAlpha("#4C8BF5", 0x40), "#404C8BF5");
        AssertEq("WithAlpha：已带 alpha 时替换", RotoPad.Core.ColorHex.WithAlpha("#FF4C8BF5", 0x40), "#404C8BF5");
        AssertEq("WithAlpha：小写转大写", RotoPad.Core.ColorHex.WithAlpha("#4c8bf5", 0x40), "#404C8BF5");
        AssertEq("WithAlpha：非法值原样返回", RotoPad.Core.ColorHex.WithAlpha("oops", 0x40), "oops");
        AssertEq("WithAlpha：空值返回空串", RotoPad.Core.ColorHex.WithAlpha(null, 0x40), string.Empty);
        AssertEq("Normalize：去 # 并大写", RotoPad.Core.ColorHex.Normalize("#4c8bf5"), "4C8BF5");
        AssertEq("Normalize：非法长度返回空串", RotoPad.Core.ColorHex.Normalize("#FFF"), string.Empty);
        AssertEq("Normalize：非十六进制字符返回空串", RotoPad.Core.ColorHex.Normalize("#GGGGGG"), string.Empty);
    }

   /// <summary>#RRGGBB / #AARRGGBB 形态校验。</summary>
    private static bool IsHexColor(string hex)
        => !string.IsNullOrEmpty(hex) && hex[0] == '#' && (hex.Length == 7 || hex.Length == 9)
           && hex.Skip(1).All(Uri.IsHexDigit);

   /// <summary>0~1 粗亮度（仅用于对比度断言，不做严格 sRGB 换算）。</summary>
    private static double Luma(string hex)
    {
        int offset = hex.Length == 9 ? 3 : 1;   // 跳过 # 与可选 alpha
        int r = Convert.ToInt32(hex.Substring(offset, 2), 16);
        int g = Convert.ToInt32(hex.Substring(offset + 2, 2), 16);
        int b = Convert.ToInt32(hex.Substring(offset + 4, 2), 16);
        return (r + g + b) / 3.0 / 255.0;
    }

    private static void Assert(string name, bool ok, string? detail = null)
        => EngineSmokeTests.Assert(name, ok, detail);

    private static void AssertEq<T>(string name, T actual, T expected)
        => EngineSmokeTests.AssertEq(name, actual, expected);
}
