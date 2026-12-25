using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RotoPad.Core.Engine;

/// <summary>
/// 事件触发的条件匹配 / 参数插值 / 真值判定（设计文档 §11.4）。
/// 从 EventTriggerEngine 抽出到 Core，便于离线测试且不依赖 WPF/WinForms。
/// </summary>
public static class TriggerMatcher
{
   /// <summary>
   /// 用户正则的单次匹配超时。条件由用户随手填写，写出生灾难性回溯的模式（如 <c>(a+)+$</c> 配长串）时
   /// 会无限期卡住，而条件匹配跑在事件源的回调上（剪贴板 / 前台窗口事件源就是界面线程）。
   /// 超时按「不匹配」处理，与非法模式一致。
   /// </summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

   /// <summary>逐条件匹配（忽略大小写；; 多值任一匹配；regex: 正则匹配）。</summary>
    public static bool MatchConditions(
        IReadOnlyDictionary<string, string> conditions,
        IReadOnlyDictionary<string, object?> output)
    {
        foreach (var (key, condVal) in conditions)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (!output.TryGetValue(key, out var actualObj))
            {
                return false;
            }

            var actual = actualObj?.ToString() ?? string.Empty;
            var expected = NormalizeConditionValue(key, condVal);
            if (!MatchValue(expected, actual))
            {
                return false;
            }
        }

        return true;
    }

   /// <summary>
   /// 条件值容错：容忍把字段名也写进值里（如 <c>format=Text</c> 写成条件值），
   /// 自动剥离前导的 “&lt;key&gt;=” 或 “&lt;key&gt;:”，使 <c>format=Text</c> 等价于 <c>Text</c>。
   /// 这样用户即便误把字段名带进值里，规则仍可按预期匹配，避免“填了没反应”却无提示。
   /// </summary>
    private static string NormalizeConditionValue(string key, string condVal)
    {
        if (string.IsNullOrWhiteSpace(condVal)) return condVal;
        var eqPrefix = key + "=";
        var colonPrefix = key + ":";
        if (condVal.StartsWith(eqPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return condVal.Substring(eqPrefix.Length).Trim();
        }

        if (condVal.StartsWith(colonPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return condVal.Substring(colonPrefix.Length).Trim();
        }

        return condVal;
    }

   /// <summary>把 template 中的 {键} 用输出参数替换。</summary>
    public static string? Interpolate(string? template, IReadOnlyDictionary<string, object?> output)
    {
        if (string.IsNullOrWhiteSpace(template)) return template;
        var result = template;
        foreach (var (k, v) in output)
        {
            if (string.IsNullOrWhiteSpace(k)) continue;
            result = result.Replace("{" + k + "}", v?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }

        return result;
    }

   /// <summary>判定值是否为“真”（与 ExpressionEngine 求值结果语义一致）。</summary>
    public static bool IsTruthy(object? v) => v switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        double d => d != 0,
        int i => i != 0,
        long l => l != 0,
        ICollection col => col.Count > 0,
        _ => true
    };

    private static bool MatchValue(string condVal, string actual)
    {
        if (string.IsNullOrWhiteSpace(condVal)) return true;

        if (condVal.Contains(';'))
        {
            foreach (var part in condVal.Split(';'))
            {
                if (MatchSingle(part.Trim(), actual)) return true;
            }

            return false;
        }

        return MatchSingle(condVal, actual);
    }

    private static bool MatchSingle(string condVal, string actual)
    {
        if (condVal.StartsWith("regex:", System.StringComparison.OrdinalIgnoreCase))
        {
            var pattern = condVal.Substring(6);
            try { return Regex.IsMatch(actual, pattern, RegexOptions.IgnoreCase, RegexTimeout); }
            catch { return false; }   // 模式非法或匹配超时
        }

        return string.Equals(
            NormalizeProc(condVal), NormalizeProc(actual), System.StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>进程名比较时去掉 .exe 后缀，使 "notepad" 与 "notepad.exe" 等价。</summary>
    private static string NormalizeProc(string s) =>
        s.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;
}
