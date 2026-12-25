using System;
using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core.Models;

/// <summary>
/// 热键冲突检测（纯逻辑、零依赖、可单测）。
/// 把每条热键组合字符串归一到规范形式——统一 Win/Windows 写法、统一修饰键顺序（排序）、
/// 主键小写——从而让 "Ctrl+Alt+Q" 与 "Alt+Ctrl+Q"、"Win+X" 与 "Windows+X" 判定为同一物理键。
/// 按归一键分组，组内多于一条即视为冲突。
/// </summary>
public static class HotkeyConflictDetector
{
   /// <summary>
   /// 检测一组热键中的内部冲突（指向同一物理键的多个条目）。
   /// 临时键（IsTransient，如扩展模式的 Esc）与空组合不参与。
   /// </summary>
    public static IReadOnlyList<HotkeyConflict> DetectConflicts(IEnumerable<HotkeyEntry> entries)
    {
        var byKey = new Dictionary<string, List<HotkeyEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in entries)
        {
            if (e.IsTransient)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(e.Combo))
            {
                continue;
            }

            var key = Normalize(e.Combo);
            if (key is null)
            {
                continue; // 纯修饰键或无法解析，跳过
            }

            if (!byKey.TryGetValue(key, out var list))
            {
                list = new List<HotkeyEntry>();
                byKey[key] = list;
            }

            list.Add(e);
        }

        var conflicts = new List<HotkeyConflict>();
        foreach (var kv in byKey)
        {
            if (kv.Value.Count > 1)
            {
                conflicts.Add(new HotkeyConflict { NormalizedKey = kv.Key, Entries = kv.Value });
            }
        }

   // 稳定排序：按归一键名，便于一览展示时分组连续。
        conflicts.Sort((a, b) => string.CompareOrdinal(a.NormalizedKey, b.NormalizedKey));
        return conflicts;
    }

   /// <summary>
   /// 把组合键字符串归一到规范小写形式。
   /// 纯修饰键（无主键）或空串返回 null（无法构成可注册的键）。
   /// </summary>
    public static string? Normalize(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo))
        {
            return null;
        }

        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mods = new List<string>();
        string? main = null;

        foreach (var raw in parts)
        {
            var p = raw.Trim();
            if (p.Length == 0)
            {
                continue;
            }

            switch (p.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    mods.Add("ctrl");
                    break;
                case "alt":
                    mods.Add("alt");
                    break;
                case "shift":
                    mods.Add("shift");
                    break;
                case "win":
                case "windows":
                    mods.Add("win");
                    break;
                default:
   // 主键（如 Q / D1 / Return / F1 / Oem1）：小写保持唯一标识。
                    main = p.ToLowerInvariant();
                    break;
            }
        }

        if (main is null)
        {
            return null; // 只有修饰键，不能注册
        }

        mods.Sort(StringComparer.Ordinal); // 固定顺序，使 Ctrl+Alt 与 Alt+Ctrl 一致
        var all = new List<string>(mods) { main };
        return string.Join("+", all);
    }
}
