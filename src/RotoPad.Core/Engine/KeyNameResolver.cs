using System;
using System.Collections.Generic;

namespace RotoPad.Core.Engine;

/// <summary>
/// 按键名 → 虚拟键码（Virtual-Key Code，ushort）纯逻辑解析器。
/// 用于「按键操作」模块把用户在组合里填的按键名（如 A / Enter / F1 / Ctrl / 0x41 / 65 / VK_A）解析成可直接交给 SendInput/GetAsyncKeyState 的 VK。
/// 本类不依赖任何 Windows API，可完全离线单元测试。
/// </summary>
public static class KeyNameResolver
{
    private static readonly Dictionary<string, ushort> NamedKeys = BuildNamedKeys();

   /// <summary>
   /// 把按键名解析为虚拟键码。返回 null 表示无法识别。
   /// 支持的写法：
   ///  - 单字母 a-z / A-Z → 0x41..0x5A
   ///  - 单数字 0-9 → 0x30..0x39
   ///  - 功能键 F1..F24 → 0x70..0x87
   ///  - 命名键（不区分大小写）：Enter / Space / Tab / Ctrl / Shift / Alt / Win / CapsLock / NumLock / Left / Up / ...
   ///  - 数字字面量：十进制（如 65）或十六进制（如 0x41）
   ///  - VK_XXX 形式（如 VK_A / VK_CONTROL / vk_return），大小写不敏感
   /// </summary>
    public static ushort? Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var s = name!.Trim();

   // 数字字面量：十六进制 0x.. 或多位数字十进制（单数字 0-9 视为按键 '0'..'9'，走下方单字符分支）
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (ushort.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out var hex))
                return hex;
            return null;
        }
        if (s.Length > 1 && IsAllDigits(s))
        {
            if (ushort.TryParse(s, out var dec))
                return dec;
            return null;
        }

   // VK_XXX 形式
        if (s.StartsWith("VK_", StringComparison.OrdinalIgnoreCase))
        {
            var key = s.Substring(3).ToLowerInvariant();
            return NamedKeys.TryGetValue(key, out var vk) ? vk : null;
        }

   // 单字符字母 / 数字
        if (s.Length == 1)
        {
            var ch = s[0];
            if (ch >= 'a' && ch <= 'z') return (ushort)(0x41 + (ch - 'a'));
            if (ch >= 'A' && ch <= 'Z') return (ushort)(0x41 + (ch - 'A'));
            if (ch >= '0' && ch <= '9') return (ushort)(0x30 + (ch - '0'));
   // 单字符标点也交给命名表（如 "," / "." / "["）
        }

   // 命名键（小写匹配）
        var lower = s.ToLowerInvariant();
        return NamedKeys.TryGetValue(lower, out var named) ? named : null;
    }

   /// <summary>同 <see cref="Resolve"/>，但以 out 参数返回是否成功。</summary>
    public static bool TryResolve(string? name, out ushort vk)
    {
        var r = Resolve(name);
        if (r.HasValue)
        {
            vk = r.Value;
            return true;
        }
        vk = 0;
        return false;
    }

    private static bool IsAllDigits(string s)
    {
        foreach (var c in s)
        {
            if (c < '0' || c > '9') return false;
        }
        return s.Length > 0;
    }

    private static Dictionary<string, ushort> BuildNamedKeys()
    {
        var d = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);

   // 单字母 / 单数字（供 VK_XXX 形式回查，如 VK_A / VK_0；直接填 "A"/"0" 走下方单字符分支，结果一致）
        for (char c = 'a'; c <= 'z'; c++)
            d[c.ToString()] = (ushort)(0x41 + (c - 'a'));
        for (char c = '0'; c <= '9'; c++)
            d[c.ToString()] = (ushort)(0x30 + (c - '0'));

   // ---- 修饰键 ----
        d["ctrl"] = 0x11; d["control"] = 0x11; d["lcontrol"] = 0xA2; d["rcontrol"] = 0xA3;
        d["shift"] = 0x10; d["lshift"] = 0xA0; d["rshift"] = 0xA1;
        d["alt"] = 0x12; d["menu"] = 0x12; d["lalt"] = 0xA4; d["ralt"] = 0xA5;
        d["win"] = 0x5B; d["lwin"] = 0x5B; d["rwin"] = 0x5C;

   // ---- 功能键 F1..F24 ----
        for (int i = 1; i <= 24; i++)
            d["f" + i] = (ushort)(0x70 + (i - 1));

   // ---- 导航 / 编辑 ----
        d["left"] = 0x25; d["up"] = 0x26; d["right"] = 0x27; d["down"] = 0x28;
        d["home"] = 0x24; d["end"] = 0x23;
        d["pgup"] = 0x21; d["pageup"] = 0x21; d["prior"] = 0x21;
        d["pgdn"] = 0x22; d["pagedown"] = 0x22; d["next"] = 0x22;
        d["insert"] = 0x2D; d["ins"] = 0x2D;
        d["delete"] = 0x2E; d["del"] = 0x2E;
        d["back"] = 0x08; d["backspace"] = 0x08;

   // ---- 常用字符键 ----
        d["enter"] = 0x0D; d["return"] = 0x0D;
        d["space"] = 0x20; d["spacebar"] = 0x20;
        d["tab"] = 0x09;
        d["esc"] = 0x1B; d["escape"] = 0x1B;
        d["capslock"] = 0x14; d["capital"] = 0x14;
        d["numlock"] = 0x90;
        d["scrolllock"] = 0x91; d["scroll"] = 0x91;
        d["printscreen"] = 0x2C; d["printscrn"] = 0x2C; d["prtsc"] = 0x2C;
        d["pause"] = 0x13; d["break"] = 0x13;
        d["apps"] = 0x5D; d["appskey"] = 0x5D; d["menukey"] = 0x5D;
        d["lbutton"] = 0x01; d["rbutton"] = 0x02; d["mbutton"] = 0x04;

   // ---- 标点（同时支持符号与英文别名）----
        d[","] = 0xBC; d["comma"] = 0xBC;
        d["."] = 0xBE; d["period"] = 0xBE; d["dot"] = 0xBE;
        d["/"] = 0xBF; d["slash"] = 0xBF;
        d["\\"] = 0xDC; d["backslash"] = 0xDC;
        d[";"] = 0xBA; d["semicolon"] = 0xBA;
        d["'"] = 0xDE; d["quote"] = 0xDE; d["apostrophe"] = 0xDE;
        d["["] = 0xDB; d["bracketleft"] = 0xDB; d["openbracket"] = 0xDB;
        d["]"] = 0xDD; d["bracketright"] = 0xDD; d["closebracket"] = 0xDD;
        d["-"] = 0xBD; d["minus"] = 0xBD;
        d["="] = 0xBB; d["equal"] = 0xBB;
        d["`"] = 0xC0; d["backquote"] = 0xC0; d["tilde"] = 0xC0;

   // ---- 小键盘（Add 等别名区分）----
        d["numpad0"] = 0x60; d["numpad1"] = 0x61; d["numpad2"] = 0x62; d["numpad3"] = 0x63;
        d["numpad4"] = 0x64; d["numpad5"] = 0x65; d["numpad6"] = 0x66; d["numpad7"] = 0x67;
        d["numpad8"] = 0x68; d["numpad9"] = 0x69;
        d["multiply"] = 0x6A; d["numpadmult"] = 0x6A;
        d["add"] = 0x6B; d["numpadadd"] = 0x6B;
        d["subtract"] = 0x6D; d["numpadsub"] = 0x6D;
        d["decimal"] = 0x6E; d["numpaddecimal"] = 0x6E;
        d["divide"] = 0x6F; d["numpaddiv"] = 0x6F;

        return d;
    }
}
