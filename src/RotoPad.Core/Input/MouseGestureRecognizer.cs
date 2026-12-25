using System;
using System.Collections.Generic;
using System.Globalization;
using RotoPad.Core.Models;

namespace RotoPad.Core.Input;

/// <summary>
/// 鼠标手势识别器（纯逻辑，可离线单测）。
/// 把采样得到的屏幕轨迹点识别为 8 向（U/D/L/R + 对角线 UL/UR/DL/DR）序列字符串，
/// 多笔画用逗号分隔（如 "U"、"UR"、"L,R"）。再与配置的手势→动作映射做“最长前缀”匹配。
/// 坐标系：屏幕坐标，x 向右、y 向下（与 Windows 一致）。
/// </summary>
public static class MouseGestureRecognizer
{
   /// <summary>8 个方向及其标准角度（度，0=右，90=下，270=上）。按每 45° 一档排列。</summary>
    private static readonly (string Token, double Angle)[] Directions =
    {
        ("R", 0), ("DR", 45), ("D", 90), ("DL", 135),
        ("L", 180), ("UL", 225), ("U", 270), ("UR", 315)
    };

   /// <summary>
   /// 由采样点识别手势序列。
   /// </summary>
   /// <param name="points">屏幕轨迹采样点（至少 2 个才有意义）。</param>
   /// <param name="toleranceDeg">方向容差（度）；某段与 8 向轴夹角超过该值则暂不确定方向，继续累积。</param>
   /// <param name="minStep">提交一个方向所需的最小位移（像素）；小于该值视为抖动忽略。</param>
   /// <returns>8 向序列字符串（逗号分隔），无有效轨迹返回空串。</returns>
    public static string Recognize(IReadOnlyList<GPoint> points, double toleranceDeg, double minStep)
    {
        if (points is null || points.Count < 2)
        {
            return string.Empty;
        }

        var tokens = new List<string>();
        GPoint anchor = points[0];
        int currentIdx = -1; // 当前方向的索引（-1 表示尚未确定方向）

        for (int i = 1; i < points.Count; i++)
        {
            double dx = points[i].X - anchor.X;
            double dy = points[i].Y - anchor.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < minStep)
            {
                continue; // 位移过小，继续累积（滤掉抖动）
            }

            double ang = Math.Atan2(dy, dx) * 180.0 / Math.PI; // -180..180
            if (ang < 0)
            {
                ang += 360.0; // 归一到 0..360
            }

   // 最近的 45° 档位
            int idx = (int)Math.Round(ang / 45.0, MidpointRounding.AwayFromZero) % 8;
            string tok = Directions[idx].Token;

            if (currentIdx < 0)
            {
                tokens.Add(tok);
                currentIdx = idx;
                anchor = points[i];
                continue;
            }

   // 与当前方向同档位：视为同向，只推进锚点，不重复追加相同 token
   //（否则小容差下，同一条直线会因与中轴夹角超出容差而被拆成 R,R,R,…）
            if (idx == currentIdx)
            {
                anchor = points[i];
                continue;
            }

   // 与“当前方向”中轴的夹角：容差内视为同向（抖动/漂移），推进锚点消除漂移；
   // 超出容差才真正换向。关键：同向时也要推进锚点，否则反向第二笔（如 L→R）
   // 相对陈旧锚点仍被判定为同向，导致多笔手势丢失。
            double errCur = Math.Abs(NormalizeAngle(ang - Directions[currentIdx].Angle));
            if (errCur <= toleranceDeg)
            {
                anchor = points[i]; // 同向：保持锚点“新鲜”
                continue;
            }

            tokens.Add(tok);
            currentIdx = idx;
            anchor = points[i];
        }

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(",", tokens);
    }

   /// <summary>
   /// 把识别出的轨迹序列与配置的手势映射做“最长前缀”匹配，返回最具体的动作 Id。
   /// 例如绘制 "U,R"：若同时配置 "U" 与 "U,R"，优先命中更具体的 "U,R"。
   /// </summary>
   /// <param name="drawn">识别出的轨迹序列（逗号分隔的 8 向 token）。</param>
   /// <param name="gestures">手势→动作 Id 映射（键为 8 向序列字符串，值为动作 Id；空值忽略）。</param>
   /// <returns>命中的动作 Id；无命中返回 null。</returns>
    public static string? Match(string drawn, IReadOnlyDictionary<string, string?> gestures)
    {
        if (string.IsNullOrEmpty(drawn) || gestures is null)
        {
            return null;
        }

        var drawnTokens = MouseGestureConfig.Tokenize(drawn);
        if (drawnTokens.Count == 0)
        {
            return null;
        }

        string? bestAction = null;
        int bestLen = -1;

        foreach (var kv in gestures)
        {
            if (string.IsNullOrWhiteSpace(kv.Value))
            {
                continue;
            }

            var cfgTokens = MouseGestureConfig.Tokenize(kv.Key);
            if (cfgTokens.Count == 0 || cfgTokens.Count > drawnTokens.Count)
            {
                continue;
            }

            bool isPrefix = true;
            for (int i = 0; i < cfgTokens.Count; i++)
            {
                if (!string.Equals(cfgTokens[i], drawnTokens[i], StringComparison.Ordinal))
                {
                    isPrefix = false;
                    break;
                }
            }

            if (isPrefix && cfgTokens.Count > bestLen)
            {
                bestLen = cfgTokens.Count;
                bestAction = kv.Value;
            }
        }

        return bestAction;
    }

   /// <summary>把角度归一到 (-180, 180]。</summary>
    private static double NormalizeAngle(double a)
    {
        while (a <= -180.0) a += 360.0;
        while (a > 180.0) a -= 360.0;
        return a;
    }
}

/// <summary>轻量二维点（避免引入 System.Drawing / WPF 依赖，便于 Core 单测）。</summary>
public readonly struct GPoint : IEquatable<GPoint>
{
    public double X { get; }
    public double Y { get; }

    public GPoint(double x, double y)
    {
        X = x;
        Y = y;
    }

    public bool Equals(GPoint other) => X.Equals(other.X) && Y.Equals(other.Y);

    public override bool Equals(object? obj) => obj is GPoint other && Equals(other);

    public override int GetHashCode() => (X, Y).GetHashCode();

    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0},{1})", X, Y);
}
