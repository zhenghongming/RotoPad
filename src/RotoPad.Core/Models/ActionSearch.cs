using System;
using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core.Models;

/// <summary>
/// 全局动作搜索。纯逻辑、零 WPF 依赖、可单测。
/// 按 名称 / 分组 / 快捷键 / 类型 模糊匹配，前缀优先排序；
/// 增强：子序列 / 编辑距离模糊命中，最近使用（MRU）置顶与加权。
/// </summary>
public static class ActionSearch
{
   /// <summary>最近使用列表封顶（与 AppConfig.RecentActionIds 一致）。</summary>
    public const int MaxRecentIds = 12;

   /// <summary>
   /// 在 actions 中按 query 模糊搜索动作。
   /// 空查询：若给定 recentIds 则按最近使用排序（近期在前），否则保持原顺序返回全部。
   /// 非空查询：每个词都必须命中某字段（AND 语义）；命中方式含 前缀 / 包含 / 子序列 / 编辑距离。
   /// recentIds 非空时，最近使用的动作在相关度相同时获得加权置顶。
   /// </summary>
    public static IReadOnlyList<ActionBase> Search(
        IEnumerable<ActionBase>? actions,
        string? query,
        IReadOnlyList<string>? recentIds = null)
    {
        if (actions is null)
        {
            return Array.Empty<ActionBase>();
        }

        var list = new List<ActionBase>(actions);
        var q = (query ?? string.Empty).Trim();
        if (q.Length == 0)
        {
            return OrderByRecency(list, recentIds);
        }

        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return OrderByRecency(list, recentIds);
        }

   // 预先把 recentIds 建成 id→排名 字典，O(1) 查询最近使用加权。
        Dictionary<string, int>? recencyMap = null;
        if (recentIds is { Count: > 0 })
        {
            recencyMap = new Dictionary<string, int>(recentIds.Count);
            for (int ri = 0; ri < recentIds.Count; ri++)
            {
                recencyMap.TryAdd(recentIds[ri], ri);
            }
        }

        var scored = new List<(ActionBase action, int score)>();
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            int tokenScore = 0;
            bool allMatched = true;
            foreach (var raw in tokens)
            {
                int s = ScoreAction(a, raw);
                if (s == 0)
                {
                    allMatched = false;
                    break;
                }

                tokenScore += s;
            }

            if (allMatched)
            {
   // 同分时保持原始顺序稳定（乘以大权重后减去索引）。
                int recencyBonus = RecencyBonus(a.Id, recencyMap);
                scored.Add((a, tokenScore * 10000 - i + recencyBonus));
            }
        }

        scored.Sort((x, y) => y.score.CompareTo(x.score));
        var result = new List<ActionBase>(scored.Count);
        foreach (var s in scored)
        {
            result.Add(s.action);
        }

        return result;
    }

   /// <summary>空查询时按最近使用排序：recentIds 中的在前（保持 recentIds 顺序），其余按原顺序追加。</summary>
    private static IReadOnlyList<ActionBase> OrderByRecency(
        List<ActionBase> list, IReadOnlyList<string>? recentIds)
    {
        if (recentIds is null || recentIds.Count == 0)
        {
            return list;
        }

        var byId = list.ToDictionary(a => a.Id, a => a);
        var ordered = new List<ActionBase>(list.Count);
        foreach (var id in recentIds)
        {
            if (byId.TryGetValue(id, out var a))
            {
                ordered.Add(a);
                byId.Remove(id);
            }
        }

   // 其余动作按原顺序追加（保持分组/网格顺序稳定）。
        foreach (var a in list)
        {
            if (byId.ContainsKey(a.Id))
            {
                ordered.Add(a);
            }
        }

        return ordered;
    }

   /// <summary>最近使用加权：越近使用加分越多，用于打破同分、将常用动作置顶。</summary>
    private static int RecencyBonus(string id, Dictionary<string, int>? recencyMap)
    {
        if (recencyMap is null || recencyMap.Count == 0)
        {
            return 0;
        }

        if (!recencyMap.TryGetValue(id, out int idx))
        {
            return 0;
        }

   // 距现在越近（idx 越小）加分越高；量级远小于 tokenScore*10000，仅作同分加权。
        return (recencyMap.Count - idx) * 250;
    }

   /// <summary>
   /// 对单个动作计算某关键词的匹配分（0 表示不命中）。
   /// 名称前缀 &gt; 名称包含 &gt; 分组前缀 &gt; 快捷键包含 &gt; 分组包含 &gt; 类型包含；
   /// 以上皆不中时，降级尝试 名称子序列 / 名称编辑距离（容忍拼写/缩写）。
   /// </summary>
    private static int ScoreAction(ActionBase a, string token)
    {
        var t = token.Trim().ToLowerInvariant();
        if (t.Length == 0)
        {
            return 0;
        }

        int score = 0;
        string name = (a.Name ?? string.Empty).ToLowerInvariant();
        string group = (a.Group ?? string.Empty).ToLowerInvariant();
        string hotkey = (a.Hotkey ?? string.Empty).ToLowerInvariant();
        string kind = a.Kind.ToString().ToLowerInvariant();

        if (name.Length > 0)
        {
            if (name.StartsWith(t))
            {
                score += 100;
            }
            else if (name.Contains(t))
            {
                score += 55;
            }
        }

        if (group.Length > 0)
        {
            if (group.StartsWith(t))
            {
                score += 45;
            }
            else if (group.Contains(t))
            {
                score += 30;
            }
        }

        if (hotkey.Contains(t))
        {
            score += 35;
        }

        if (kind.Contains(t))
        {
            score += 15;
        }

   // 直接包含均不命中时，尝试模糊匹配（子序列 / 编辑距离）。
        if (score == 0)
        {
            int fuzzy = FuzzyScore(name, t);
            if (fuzzy > 0)
            {
                score = fuzzy;
            }
            else
            {
                int gf = FuzzyScore(group, t);
                if (gf > 0)
                {
                    score = gf; // 分组模糊命中权重低于名称，但高于类型。
                }
            }
        }

        return score;
    }

   /// <summary>
   /// 模糊命中分：优先子序列（容忍缩写/漏字），其次编辑距离（容忍拼写错）。
   /// 返回 0 表示完全不相似。分数量级低于直接包含，确保精确匹配优先。
   /// </summary>
    private static int FuzzyScore(string text, string token)
    {
        if (text.Length == 0)
        {
            return 0;
        }

   // 子序列：token 的字符按序出现在 text 中（去除空格后再比，容忍 "open notepad" 与 "opnpad"）。
        string compact = text.Replace(" ", string.Empty);
        if (IsSubsequence(compact, token))
        {
   // 越短越紧凑的命中越可信：长度比接近给更高分（40 封顶）。
            double ratio = (double)token.Length / compact.Length;
            return 25 + (int)(15 * ratio);
        }

   // 编辑距离：容忍少量错字；阈值随 token 长度放宽。
        int dist = Levenshtein(compact, token);
        int allowed = token.Length <= 3 ? 1 : token.Length / 3;
        if (dist <= allowed && dist > 0)
        {
            return Math.Max(5, 20 - dist * 6);
        }

        return 0;
    }

   /// <summary>判断 pattern 是否为 text 的子序列（字符按序出现，可不连续）。空 pattern 视为不匹配。</summary>
    private static bool IsSubsequence(string text, string pattern)
    {
        if (pattern.Length == 0)
        {
            return false;
        }

        int ti = 0, pi = 0;
        while (ti < text.Length && pi < pattern.Length)
        {
            if (text[ti] == pattern[pi])
            {
                pi++;
            }

            ti++;
        }

        return pi == pattern.Length;
    }

   /// <summary>经典 Levenshtein 编辑距离（插入/删除/替换各计 1）。</summary>
    private static int Levenshtein(string a, string b)
    {
        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

   // 复用两行滚动数组，避免大矩阵分配。
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int del = prev[j] + 1;
                int ins = cur[j - 1] + 1;
                int sub = prev[j - 1] + cost;
                cur[j] = del < ins ? (del < sub ? del : sub) : (ins < sub ? ins : sub);
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }
}
