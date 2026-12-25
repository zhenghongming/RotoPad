using System;
using System.Windows.Forms;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 解析热键组合字符串（如 "Ctrl+Alt+Q"）为修饰键 + 虚拟键码。
/// </summary>
internal static class HotkeyParser
{
    public static (uint modifiers, uint virtualKey) Parse(string combo)
    {
        uint mod = 0;
        uint vk = 0;

        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    mod |= NativeMethods.MOD_CONTROL;
                    break;
                case "alt":
                    mod |= NativeMethods.MOD_ALT;
                    break;
                case "shift":
                    mod |= NativeMethods.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    mod |= NativeMethods.MOD_WIN;
                    break;
                default:
                    if (Enum.TryParse<Keys>(raw, true, out var k))
                    {
                        vk = (uint)k;
                    }
                    break;
            }
        }

        return (mod, vk);
    }

   /// <summary>
   /// 把组合键字符串转为易读显示：数字键 "D1"→"1"、"D0"→"0"，
   /// "Escape"→"Esc"、"Return"→"Enter"、"Oem..." 等保持原样。用于面板位置键提示。
   /// </summary>
    public static string FormatForDisplay(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo))
        {
            return string.Empty;
        }

        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i];
            if (p.Length == 2 && p[0] == 'D' && p[1] is >= '0' and <= '9')
            {
                parts[i] = p[1].ToString();
            }
            else if (string.Equals(p, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                parts[i] = "Esc";
            }
            else if (string.Equals(p, "Return", StringComparison.OrdinalIgnoreCase))
            {
                parts[i] = "Enter";
            }
        }

        return string.Join("+", parts);
    }
}
