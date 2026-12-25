using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 低级键盘钩子（WH_KEYBOARD_LL，文本指令）。
/// 监听全局按键、维护「当前词」缓冲区，并在用户敲下终止符（空格/回车/Tab）时
/// 把缓冲词提交出去（<see cref="WordCommitted"/>），由订阅者决定是否抑制该终止符。
///
/// 钩子回调在安装的 UI 线程上执行，仅做极轻量的字符缓冲与匹配判定，避免阻塞系统输入。
/// 参考 <see cref="LowLevelMouseHook"/> 的模式与异常防护。
/// </summary>
public sealed class LowLevelKeyboardHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    public bool IsStarted => _hookId != IntPtr.Zero;

   /// <summary>当前词缓冲区（从最近的终止符 / 光标移动之后起）。</summary>
    private readonly StringBuilder _buffer = new();
   /// <summary>当前缓冲词所属的前台顶层窗口；焦点切走时旧词必须作废。</summary>
    private IntPtr _bufferHwnd = IntPtr.Zero;

   /// <summary>
   /// 提交一个词时触发。参数携带词文本与终止符类型；返回 true 表示已处理并应抑制该终止符
   /// （不插入空格/回车/Tab），返回 false 表示放行。
   /// </summary>
    public event Func<KeyboardWordEventArgs, bool>? WordCommitted;

   /// <summary>
   /// 原始按键广播（down/up 均触发，忽略本程序通过 SendInput 注入的事件）。
   /// 供「单击 Ctrl 激活面板」等需要监听任意按键的功能使用，不干扰文本指令的缓冲/匹配逻辑。
   /// </summary>
    public event Action<uint, bool>? RawKey;

   /// <summary>原始按键过滤器（仅按下）：返回 true 会消费该按键，不再传给当前前台窗口。</summary>
    public Func<uint, bool>? RawKeyDownFilter { get; set; }

    public LowLevelKeyboardHook()
    {
        _proc = HookCallback;
    }

    public void Start()
    {
        if (_hookId != IntPtr.Zero)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule!;
        _hookId = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _proc,
            NativeMethods.GetModuleHandle(module.ModuleName!),
            0);

        if (_hookId == IntPtr.Zero)
        {
            Logger.Error("键盘钩子安装失败（WH_KEYBOARD_LL 返回 0），文本指令将无法监听输入");
        }
        else
        {
            Logger.Info("键盘钩子已安装（WH_KEYBOARD_LL），开始监听全局输入");
        }
    }

    public void Stop()
    {
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }

        _buffer.Clear();
        _bufferHwnd = IntPtr.Zero;
    }

    /// <summary>鼠标点击/控件切换后调用：同一顶层窗口内切换输入框也必须丢弃旧词。</summary>
    public void ResetBuffer()
    {
        _buffer.Clear();
        _bufferHwnd = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);

   // 忽略由本程序通过 SendInput 注入的事件（如删除指令词的 Backspace 序列），
   // 否则会再次进入缓冲/匹配逻辑，造成误删除或回环。
                if ((kb.flags & NativeMethods.LLKHF_INJECTED) != 0)
                {
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                uint vk = kb.vkCode;
                int msg = (int)wParam;
                bool isDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;

   // 广播原始按键（忽略注入事件），不干扰文本指令缓冲逻辑。
                RawKey?.Invoke(vk, isDown);
                if (isDown && RawKeyDownFilter?.Invoke(vk) == true)
                {
                    return new IntPtr(1);
                }

                if (!isDown)
                {
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

   // 缓冲词只属于输入它时所在的前台窗口。用户先用鼠标或 Alt-Tab 切到别处，
   // 再按终止符时绝不能把上一个窗口的旧词拿来删除当前窗口的文字。
                IntPtr foreground = NativeMethods.GetForegroundWindow();
                if (foreground != _bufferHwnd)
                {
                    _buffer.Clear();
                    _bufferHwnd = foreground;
                }

   // 退格：删除缓冲末字符
                if (vk == NativeMethods.VK_BACK)
                {
                    if (_buffer.Length > 0) _buffer.Length--;
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

   // 光标移动 / 删除：清空缓冲（词边界已改变）
                if (vk == NativeMethods.VK_DELETE || vk == NativeMethods.VK_HOME || vk == NativeMethods.VK_END
                        || vk == NativeMethods.VK_LEFT || vk == NativeMethods.VK_RIGHT || vk == NativeMethods.VK_UP || vk == NativeMethods.VK_DOWN)
                {
                    _buffer.Clear();
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

   // 终止符：提交当前词
                if (vk == NativeMethods.VK_TAB)
                {
                    return CommitWord(TextCommandTrigger.Tab, nCode, wParam, lParam);
                }

                if (vk == NativeMethods.VK_RETURN)
                {
                    return CommitWord(TextCommandTrigger.Enter, nCode, wParam, lParam);
                }

                if (vk == NativeMethods.VK_SPACE)
                {
                    return CommitWord(TextCommandTrigger.Space, nCode, wParam, lParam);
                }

   // 修饰键 / 系统键不缓冲（但照常放行，否则 Alt+Tab 等失效）
                if (vk == NativeMethods.VK_SHIFT || vk == NativeMethods.VK_CONTROL || vk == NativeMethods.VK_MENU
                        || vk == NativeMethods.VK_CAPITAL || vk == NativeMethods.VK_LWIN || vk == NativeMethods.VK_RWIN)
                {
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

   // IME 合成中的按键：跳过，避免缓冲到无意义的字符
                if (vk == NativeMethods.VK_PROCESSKEY)
                {
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

   // 其余：尝试转成可打印字符并追加（ToUnicode 返回 <=0 表示 dead key / 无字符，跳过）
                string? ch = VkToChar(vk, kb.scanCode);
                if (!string.IsNullOrEmpty(ch))
                {
                    _buffer.Append(ch);
                }
            }
        }
        catch (Exception ex)
        {
   // 回调中绝不能让异常外泄，否则 Windows 会卸载低级钩子，导致后续所有键盘事件失效。
            Logger.Error(ex, "键盘钩子回调异常（已忽略，钩子保持有效）");
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private IntPtr CommitWord(TextCommandTrigger terminator, int nCode, IntPtr wParam, IntPtr lParam)
    {
        string word = _buffer.ToString();
        _buffer.Clear();

        bool suppress = false;
        if (!string.IsNullOrEmpty(word) && WordCommitted is not null)
        {
            suppress = WordCommitted.Invoke(new KeyboardWordEventArgs(word, terminator));
        }

        return suppress ? new IntPtr(1) : NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

   /// <summary>把虚拟键（含 Shift/CapsLock 状态）转为字符；无字符 / dead key / IME 返回 null。</summary>
    private static string? VkToChar(uint vk, uint scan)
    {
        byte[] state = new byte[256];
        if (!NativeMethods.GetKeyboardState(state))
        {
            return null;
        }

        var sb = new StringBuilder(16);
        int rc = NativeMethods.ToUnicode(vk, scan, state, sb, sb.Capacity, 0);
        return rc > 0 ? sb.ToString(0, rc) : null;
    }

    public void Dispose() => Stop();
}

/// <summary>键盘钩子提交一个词时携带的事件数据。</summary>
public sealed class KeyboardWordEventArgs : EventArgs
{
    public string Word { get; }
    public TextCommandTrigger Terminator { get; }

    public KeyboardWordEventArgs(string word, TextCommandTrigger terminator)
    {
        Word = word;
        Terminator = terminator;
    }
}
