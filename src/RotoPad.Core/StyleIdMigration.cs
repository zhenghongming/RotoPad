using System;
using System.Collections.Generic;

namespace RotoPad.Core;

/// <summary>
/// 外观风格 Id 的旧值映射：经典四款与「笔刷架」在这一版改名并换 Id，
/// 旧配置里仍写着旧 Id 时自动指向新风格，避免用户的选择被静默回退成默认款。
///
/// 只影响「Id」，配色与渲染参数不变；轮盘（RadialWheelTheme）与动作页（PanelStyles）共用这一张表，
/// 保证两边同名同序、迁移一致。
/// </summary>
public static class StyleIdMigration
{
   /// <summary>默认风格 Id（深海辉光 Deepglow，替换原默认柔纸微光）。</summary>
    public const string DefaultId = "deepglow";

   /// <summary>旧 Id → 新 Id（大小写不敏感）。</summary>
    public static IReadOnlyDictionary<string, string> Legacy { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["paper"] = "paperglow",   // 纸感极简 → 柔纸微光
            ["obsidian"] = "obsidiannight",   // 曜石科技 → 曜石夜幕
            ["grove"] = "grovemist",   // 森林柔和 → 林间晨雾
            ["glacier"] = "glacierlight",   // 冰川玻璃 → 冰川冷光
            ["brushshelf"] = "deepglow",   // 笔刷架 → 深海辉光
            ["parchment"] = "deepglow",   // 移除羊皮纸 → 默认深海辉光
        };

   /// <summary>
   /// 规范化 Id：空值 → <paramref name="fallback"/>；命中旧 Id → 新 Id；其余原样返回（由调用方再校验存在性）。
   /// </summary>
    public static string Normalize(string? id, string fallback)
    {
        if (string.IsNullOrWhiteSpace(id)) return fallback;
        string key = id.Trim();
        return Legacy.TryGetValue(key, out var mapped) ? mapped : key;
    }

   /// <summary>是否为需要迁移的旧 Id（供日志/提示判断）。</summary>
    public static bool IsLegacy(string? id)
        => !string.IsNullOrWhiteSpace(id) && Legacy.ContainsKey(id.Trim());
}
