using System;

namespace RotoPad.Core;

/// <summary>
/// 十六进制颜色小工具。
///
/// 用途：浮层里「悬停底色」与「选中底色」原本都取同一套 SlotHoverBackground，
/// 导致选中项几乎看不出来。选中态改成「强调色 + 半透明」叠在浮层背景上即可一眼区分，
/// 而主题里只存不透明色，所以需要在这里合成 ARGB。
/// </summary>
public static class ColorHex
{
   /// <summary>
   /// 给 <c>#RRGGBB</c> / <c>#AARRGGBB</c> 换一个 alpha，返回 <c>#AARRGGBB</c>。
   /// 传入非法值时原样返回（调用方据此保留默认画笔，不抛异常）。
   /// </summary>
    public static string WithAlpha(string? hex, byte alpha)
    {
        string rgb = Normalize(hex);
        if (rgb.Length != 6)
        {
            return hex ?? string.Empty;
        }

        return $"#{alpha:X2}{rgb}";
    }

   /// <summary>
   /// 取纯色部分（去掉 '#' 与可能的 alpha），返回 6 位大写十六进制；非法值返回空串。
   /// </summary>
    public static string Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return string.Empty;
        }

        string s = hex.Trim();
        if (s.StartsWith('#'))
        {
            s = s[1..];
        }

        if (s.Length == 8)
        {
            s = s[2..];   // 丢掉原 alpha
        }

        if (s.Length != 6)
        {
            return string.Empty;
        }

        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c))
            {
                return string.Empty;
            }
        }

        return s.ToUpperInvariant();
    }
}
