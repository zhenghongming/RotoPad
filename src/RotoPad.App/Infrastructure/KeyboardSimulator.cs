using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using RotoPad.Core.Input;
using INPUT = RotoPad.App.Infrastructure.NativeMethods.INPUT;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 键盘模拟（SendInput 版）：
/// 用 SendInput 把“真实”的键盘事件注入系统输入流——它会正确设置键盘修饰键状态
/// （Ctrl/Shift/Alt），且事件会送达“当前前台窗口获得焦点的控件”。
///
/// 这正是 Ctrl+C / Ctrl+V 在记事本等程序中能真正生效的关键：
/// 用 SendMessage 直发 WM_KEYDOWN 不会设置全局键盘状态，记事本“看不见”Ctrl 被按下，
/// 于是复制 / 粘贴 / 全选全部失效（日志里看着已发送，实际无效）。
///
/// 前置条件：目标窗口必须处于前台并取得焦点。调用方在隐藏面板后应已通过 FocusHelper
/// 把目标窗口设为前台；此处再兜底确认一次。
/// </summary>
internal static class KeyboardSimulator
{
    public static bool SendKeys(IntPtr target, string keys)
    {
        if (string.IsNullOrEmpty(keys))
        {
            return true;
        }

        EnsureForeground(target);
        try
        {
            var inputs = new List<INPUT>();
            int i = 0;
            while (i < keys.Length)
            {
                bool ctrl = false, shift = false, alt = false;
                while (i < keys.Length && (keys[i] == '^' || keys[i] == '+' || keys[i] == '%'))
                {
                    if (keys[i] == '^') ctrl = true;
                    else if (keys[i] == '+') shift = true;
                    else if (keys[i] == '%') alt = true;
                    i++;
                }

                if (i >= keys.Length)
                {
                    break;
                }

                if (keys[i] == '{')
                {
                    int j = keys.IndexOf('}', i);
                    if (j < 0)
                    {
                        i++;
                        continue;
                    }

                    string token = keys.Substring(i + 1, j - i - 1);
                    i = j + 1;
                    AppendBraced(inputs, token, ctrl, shift, alt);
                }
                else
                {
                    char ch = keys[i];
                    i++;
                    AppendCharOrKey(inputs, ch, ctrl, shift, alt);
                }
            }

            bool sent = Send(inputs);
            if (sent) Logger.Info($"SendKeys 已发送：{keys}");
            return sent;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "SendKeys 发送失败");
            return false;
        }
    }

   /// <summary>
   /// 逐字符键入时在字符之间插入的最小间隔（毫秒）。
   /// 原因：SendInput 在“单次批量”注入连续相同字符时，输入子系统会按“按键重复”把两次按键合并，
   /// 导致 "22" 被吞成 "2"、"00" 被吞成 "0"（日志里发送的是正确定长串，目标窗口却收到缩短串）。
   /// 改为逐字符发送并在字符间留间隔，可打断重复合并，保证每个字符都落到位。
   /// </summary>
    private const int TextCharDelayMs = 10;

    public static bool SendText(IntPtr target, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        EnsureForeground(target);
        try
        {
        bool allSent = true;
   // 逐字符发送：每个字符单独 SendInput，字符间留极小间隔，
   // 避免连续相同字符被输入子系统合并吞掉（如时间串 "22:52:27" 的小时 "22" 变 "2"）。
            foreach (char c in text)
            {
                if (c == '\r')
                {
                    continue; // 与 \n 配对，避免重复回车
                }

                var inputs = new List<INPUT>(2);
                if (c == '\n')
                {
                    AppendVk(inputs, 0x0D); // VK_RETURN
                }
                else
                {
                    AppendUnicode(inputs, c);
                }

                if (!Send(inputs))
                {
                    allSent = false;
                    break;
                }

                Thread.Sleep(TextCharDelayMs);
            }

            if (allSent) Logger.Info($"SendText 已发送：{text}");
            return allSent;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "SendText 发送失败");
            return false;
        }
    }

   /// <summary>
   /// 确保目标窗口处于前台（SendInput 只把事件发给前台窗口）。
   /// </summary>
    private static void EnsureForeground(IntPtr target)
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (target != IntPtr.Zero && target != fg)
        {
            FocusHelper.TrySetForeground(target);
        }

        Thread.Sleep(30); // 等前台窗口的消息循环真正就绪，再注入
    }

    private static void AppendVk(List<INPUT> list, ushort vk, bool keyUp = false)
    {
        list.Add(new INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = vk,
   // 带上扫描码与扩展键标志。此前 wScan 恒为 0 且不带扩展键标志：方向键 / Home / End / Insert / Delete
   // 这类扩展键会被部分程序当成小键盘上的同名键，个别程序（远程桌面、游戏）直接忽略扫描码为 0 的按键。
                wScan = (ushort)NativeMethods.MapVirtualKey(vk, NativeMethods.MAPVK_VK_TO_VSC),
                dwFlags = (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0u)
                          | (KeyScanCodes.IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0u),
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        });
    }

    private static void AppendUnicode(List<INPUT> list, char c, bool keyUp = false)
    {
        list.Add(new INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = 0,
                wScan = c,
                dwFlags = NativeMethods.KEYEVENTF_UNICODE | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0u),
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        });
    }

    private static void AppendKeyCombo(List<INPUT> list, ushort vk, bool ctrl, bool shift, bool alt)
    {
        AppendModifiers(list, ctrl, shift, alt, false);
        AppendVk(list, vk);
        AppendVk(list, vk, true);
        AppendModifiers(list, ctrl, shift, alt, true);
    }

    private static void AppendModifiers(List<INPUT> list, bool ctrl, bool shift, bool alt, bool keyUp)
    {
        if (ctrl) AppendVk(list, 0x11, keyUp);   // VK_CONTROL
        if (alt) AppendVk(list, 0x12, keyUp);   // VK_MENU
        if (shift) AppendVk(list, 0x10, keyUp);   // VK_SHIFT
    }

    private static void AppendCharOrKey(List<INPUT> list, char ch, bool ctrl, bool shift, bool alt)
    {
        if (ctrl || alt)
        {
            ushort vk = VkFromChar(ch);
            if (vk != 0)
            {
                AppendKeyCombo(list, vk, ctrl, shift, alt);
                return;
            }
   // 没有对应虚拟键（如标点）则退回 Unicode。
        }

        if (shift && !ctrl && !alt)
        {
            AppendVk(list, 0x10);   // Shift 按下
            AppendUnicode(list, char.ToUpperInvariant(ch));
            AppendUnicode(list, char.ToUpperInvariant(ch), true);
            AppendVk(list, 0x10, true);   // Shift 抬起
            return;
        }

        AppendUnicode(list, ch);
        AppendUnicode(list, ch, true);
    }

    private static void AppendBraced(List<INPUT> list, string token, bool ctrl, bool shift, bool alt)
    {
        if (token.Length == 1)
        {
            AppendCharOrKey(list, token[0], ctrl, shift, alt);
            return;
        }

        ushort vk = BracedVk(token);
        if (vk != 0)
        {
            AppendKeyCombo(list, vk, ctrl, shift, alt);
        }
        else
        {
            foreach (char c in token)
            {
                AppendCharOrKey(list, c, ctrl, shift, alt);
            }
        }
    }

   /// <summary>全局单调递增的事件序号，用于给每个 INPUT 事件分配严格递增的时间戳，
   /// 防止输入子系统把连续相同按键（如 "22"）按“按键重复”合并而吞掉字符。</summary>
    private static long _eventSeq;

    private static bool Send(List<INPUT> inputs)
    {
        if (inputs.Count == 0)
        {
            return true;
        }

   // INPUT 是值类型：列表索引返回的是副本，必须先取出改字段再写回。
        for (int k = 0; k < inputs.Count; k++)
        {
            var item = inputs[k];
            item.ki.time = (uint)Interlocked.Increment(ref _eventSeq);
            inputs[k] = item;
        }

        var arr = inputs.ToArray();
        uint sent = NativeMethods.SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
        if (sent != arr.Length)
        {
            Logger.Warn($"SendInput 仅成功注入 {sent}/{arr.Length} 个事件");
            return false;
        }

        return true;
    }

   /// <summary>
   /// 发送 count 次退格键（文本指令命中后删除已输入的指令词用）。
   /// 退格送达当前前台窗口（用户正在输入的程序）。
   /// </summary>
    public static bool SendBackspaces(int count)
    {
        if (count <= 0)
        {
            return true;
        }

        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                EnsureForeground(fg);
            }

            var inputs = new List<INPUT>();
            for (int i = 0; i < count; i++)
            {
                AppendVk(inputs, 0x08);
                AppendVk(inputs, 0x08, true);
            }

            bool sent = Send(inputs);
            if (sent) Logger.Info($"文本指令：已发送 {count} 次退格删除指令文本");
            return sent;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "SendBackspaces 失败");
            return false;
        }
    }

    private static ushort VkFromChar(char c)
    {
        if (c >= 'a' && c <= 'z') return (ushort)(c - 'a' + 0x41);
        if (c >= 'A' && c <= 'Z') return (ushort)(c - 'A' + 0x41);
        if (c >= '0' && c <= '9') return (ushort)(c - '0' + 0x30);
        return 0; // 标点等交给 Unicode
    }

    private static ushort BracedVk(string token)
    {
        switch (token.ToUpperInvariant())
        {
            case "ENTER": case "RETURN": return 0x0D;
            case "TAB": return 0x09;
            case "ESC": case "ESCAPE": return 0x1B;
            case "BACKSPACE": case "BKSP": return 0x08;
            case "DEL": case "DELETE": return 0x2E;
            case "HOME": return 0x24;
            case "END": return 0x23;
            case "LEFT": return 0x25;
            case "RIGHT": return 0x27;
            case "UP": return 0x26;
            case "DOWN": return 0x28;
            case "SPACE": return 0x20;
            case "INS": case "INSERT": return 0x2D;
            case "PGUP": return 0x21;
            case "PGDN": return 0x22;
        }

        if (token.Length > 1 && token[0] == 'F' && int.TryParse(token.Substring(1), out int f) && f >= 1 && f <= 24)
        {
            return (ushort)(0x70 + f - 1);
        }

        return 0;
    }
}
