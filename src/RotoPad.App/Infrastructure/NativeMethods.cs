using System;
using System.Runtime.InteropServices;
using RotoPad.Core.Input;

namespace RotoPad.App.Infrastructure;

/// <summary>Win32 P/Invoke 声明（鼠标钩子 / 全局热键 / 光标位置）。</summary>
internal static class NativeMethods
{
   // ---- 低级鼠标钩子 ----
    public const int WH_MOUSE_LL = 14;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_XBUTTONDOWN = 0x020B;
    public const int WM_XBUTTONUP = 0x020C;

   /// <summary>本程序 SendInput 重放事件的魔法标记（放在 dwExtraInfo）。
   /// 钩子据此区分“自己的重放”（忽略，防循环）与“驱动/宏软件注入的侧键事件”（正常处理）。</summary>
    public static readonly IntPtr ROTOPAD_REPLAY_MAGIC = new IntPtr(0x5250444D);

    public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    // Win32 允许 lpModuleName 为 null（返回当前进程 exe 模块句柄），因此签名标为可空
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

   /// <summary>低级鼠标钩子事件中 flags 的注入标记：本事件由 SendInput 等注入，而非真实硬件。</summary>
    public const uint LLMHF_INJECTED = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

   // ---- 前台窗口 / 窗口信息 ----
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

   /// <summary>WM_COPY 兜底：部分 Win32 编辑器不响应模拟 Ctrl+C，但直接给焦点子控件发 WM_COPY 可以复制。</summary>
    [DllImport("user32.dll", CharSet = CharSet.Auto, EntryPoint = "SendMessageTimeout")]
    public static extern IntPtr SendMessageTimeoutForCopy(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

   /// <summary>
   /// 剪贴板序号：每次有程序**写入**剪贴板都会 +1（即使写入的内容与原来一模一样）。
   /// 「获取选中文本」靠它判断复制是否真的发生过 —— 比对比“内容有没有变”可靠：
   /// 内容比对在「选中的文字恰好等于剪贴板里的文字」时会误判成“没复制”。
   /// </summary>
    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT Point);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

   // ---- Shell 就绪检测（开机自启精确判断 Explorer 是否初始化完成）----
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    public static extern IntPtr GetShellWindow();

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

   // ---- Shell 就绪：窗口响应探测（精确判断 Explorer 主线程是否初始化完成）----
   // WM_NULL 是"无操作"消息，发往目标窗口可探测其线程是否空闲响应。
    public const uint WM_NULL = 0x0000;
   // 目标线程挂起时立即中止（返回 0），不阻塞等待——用于判断 Explorer 是否仍在初始化。
    public const uint SMTO_ABORTIFHUNG = 0x0002;
   // 目标线程未挂起时不强制超时，立即返回——与 ABORTIFHUNG 配合：挂起→失败，未挂起→成功。
    public const uint SMTO_NOTIMEOUTIFNOTHUNG = 0x0008;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint Msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);

   // ---- 全局热键 ----
    public const int MOD_ALT = 0x0001;
    public const int MOD_CONTROL = 0x0002;
    public const int MOD_SHIFT = 0x0004;
    public const int MOD_WIN = 0x0008;
    public const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

   /// <summary>把光标移到屏幕坐标（设备像素，原点为主屏左上角，跨所有显示器）。用于「移动到坐标」。</summary>
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

   // ---- 焦点 / 线程附加（可靠置前）----
    [DllImport("user32.dll")]
    public static extern bool SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

   // ---- 窗口状态 / 样式（可靠置前 + 非激活面板）----
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

   // ---- 窗口位置（同步移动，绕过 WPF 布局引擎，用于拖动中即时定位） ----
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const int HWND_TOPMOST = -1;
    public const int HWND_NOTOPMOST = -2;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

   // ---- Per-Monitor V2 下可靠的 DPI 查询（Graphics.FromHwnd 在 PMv2 下恒定返回 96，导致坐标换算整体偏移）----
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

   /// <summary>取窗口的 DPI 缩放因子（物理像素 / DIP）。PMv2 下使用 GetDpiForWindow 取每个窗口真实 DPI，可靠。</summary>
    public static (double sx, double sy) GetScale(IntPtr hwnd)
    {
        try
        {
            if (hwnd != IntPtr.Zero)
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) return (dpi / 96.0, dpi / 96.0);
            }
        }
        catch { /* 极少数不支持的系统中回落到 1.0 */ }
        return (1.0, 1.0);
    }

   // ---- 窗口未创建句柄（Show 前）时的 DPI 查询：按物理坐标所在显示器取 DPI ----
    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

   /// <summary>
   /// 取指定物理坐标所在显示器的 DPI 缩放因子（物理像素 / DIP）。
   /// 用于窗口尚未 Show（无 HWND）时的定位换算：呼出面板/启动器跟随光标，
   /// 光标所在显示器的 DPI 即为目标 DPI。
   /// </summary>
    public static (double sx, double sy) GetScaleForPoint(POINT p)
    {
        try
        {
            IntPtr hmon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
            if (hmon != IntPtr.Zero && GetDpiForMonitor(hmon, 0 /* MDT_EFFECTIVE_DPI */, out uint dx, out uint dy) == 0)
            {
                if (dx > 0 && dy > 0) return (dx / 96.0, dy / 96.0);
            }
        }
        catch { /* 老系统无 shcore 时回落到 1.0 */ }
        return (1.0, 1.0);
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    public const int GWL_EXSTYLE = -20;
    public const int GWL_STYLE = -16;
    public const int WS_MAXIMIZE = 0x01000000;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    /// <summary>鼠标事件穿透到下层窗口（用于拖拽幽灵图标等纯视觉覆盖层）。</summary>
    public const int WS_EX_TRANSPARENT = 0x00000020;
   /// <summary>从 Alt-Tab 与任务栏彻底隐藏窗口（用于轨迹覆盖层/Toast/轮盘等不抢焦点的覆盖层）。</summary>
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int SW_RESTORE = 9;
    public const uint SPI_GETFOREGROUNDLOCKTIMEOUT = 0x2000;
    public const uint SPI_SETFOREGROUNDLOCKTIMEOUT = 0x2001;
    public const uint SPIF_SENDCHANGE = 0x0002;

   // ---- 键盘模拟（SendInput / 直发窗口）----
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_UNICODE = 0x0004;
    public const uint KEYEVENTF_SCANCODE = 0x0008;
    public const int INPUT_KEYBOARD = 1;

   // 直接把按键/字符发到目标窗口（不依赖“前台焦点”）。
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_KEYUP = 0x0101;
    public const uint WM_CHAR = 0x0102;

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

   // 注意：Windows 的 INPUT 在 x64 下大小为 40 字节（union 实际按最大的
   // MOUSEINPUT=32 字节对齐）。直接内嵌 KEYBDINPUT(24) 后需补 8 字节，
   // 否则 SendInput 的 cbSize 失真会导致注入全部失败（返回 0）。
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public int type;
        public KEYBDINPUT ki;
        private long _unionPad; // 补足 union 到 32 字节
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

   // ---- 鼠标模拟（SendInput，用于“短按透传、长按拦截”时把被吞掉的中键单击重放给前台窗口）----
    public const uint INPUT_TYPE_MOUSE = 0;
    public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    public const uint MOUSEEVENTF_XDOWN = 0x0080;
    public const uint MOUSEEVENTF_XUP = 0x0100;
    public const uint XBUTTON1 = 0x0001;
    public const uint XBUTTON2 = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

   // 与 INPUT 等价的鼠标版本：type(0) + union(32) = 40 字节（x64）。
   // 采用 Explicit 布局显式把 union 落在偏移 8 并固定总大小，避免补位歧义。
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct INPUT_MOUSE
    {
        [FieldOffset(0)] public int type;   // 0 = INPUT_MOUSE
        [FieldOffset(8)] public MOUSEINPUT mi;   // union 位于偏移 8，长度 32
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT_MOUSE[] pInputs, int cbSize);

   // ---- 鼠标事件附加标志（用于移动/滚轮/绝对坐标）----
    public const uint MOUSEEVENTF_MOVE = 0x0001;
    public const uint MOUSEEVENTF_WHEEL = 0x0800;
    public const uint MOUSEEVENTF_HWHEEL = 0x01000;
    public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

   // ---- 键盘 INPUT（与 INPUT_MOUSE 对齐显式布局，固定 40 字节，避免 SendInput 大小失真）----
   // 注：INPUT_KEYBOARD = 1 常量已在上方“键盘模拟”段声明，此处复用，不再重复定义。
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct KEYBOARD_INPUT
    {
        [FieldOffset(0)] public int type;   // 1 = INPUT_KEYBOARD
        [FieldOffset(8)] public KEYBDINPUT ki;   // union 位于偏移 8，长度 24（补齐到 32）
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, KEYBOARD_INPUT[] pInputs, int cbSize);

   /// <summary>
   /// 合成一次鼠标事件（单击/双击/右击/滚轮）。flags 为 MOUSEEVENTF_* 组合，滚轮量走 mouseData。
   /// 事件带本程序的重放标记：此前这里留的是 0，模块合成的点击会被自己的低级鼠标钩子当成真实点击
   /// （触发手势状态机、重置按住计时器）；钩子只认「已注入 + 带标记」为本程序重放并直接放行。
   /// </summary>
    public static void MouseEvent(uint flags, uint mouseData = 0)
    {
        var input = new INPUT_MOUSE
        {
            type = (int)INPUT_TYPE_MOUSE,
            mi = new MOUSEINPUT
            {
                dx = 0,
                dy = 0,
                mouseData = mouseData,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = ROTOPAD_REPLAY_MAGIC
            }
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT_MOUSE>());
    }

   /// <summary>MAPVK_VK_TO_VSC：虚拟键码 → 扫描码。</summary>
    public const uint MAPVK_VK_TO_VSC = 0;

   /// <summary>
   /// 取虚拟键对应的扫描码。扩展键（方向键、Home/End、Insert/Delete、小键盘除号等）返回的是基础扫描码，
   /// 调用方须另置 <see cref="KEYEVENTF_EXTENDEDKEY"/>（是否扩展键见 Core 的 KeyScanCodes.IsExtendedKey）。
   /// </summary>
    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

   /// <summary>合成一次键盘事件（按下或抬起）。vk 为虚拟键码（如 VK_CONTROL）。带上扫描码与扩展键标志。</summary>
    public static void KeyEvent(ushort vk, bool up)
    {
        var input = new KEYBOARD_INPUT
        {
            type = INPUT_KEYBOARD,
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                dwFlags = (up ? KEYEVENTF_KEYUP : 0u)
                          | (KeyScanCodes.IsExtendedKey(vk) ? KEYEVENTF_EXTENDEDKEY : 0u),
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<KEYBOARD_INPUT>());
    }

   // ---- 低级键盘钩子（WH_KEYBOARD_LL，文本指令用）----
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;

   /// <summary>低级键盘钩子事件中 flags 的注入标记：本事件由 SendInput 等注入，而非真实硬件。</summary>
    public const uint LLKHF_INJECTED = 0x10;

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

   // 常用虚拟键（文本指令识别用）
    public const uint VK_BACK = 0x08;
    public const uint VK_TAB = 0x09;
    public const uint VK_RETURN = 0x0D;
    public const uint VK_SPACE = 0x20;
    public const uint VK_SHIFT = 0x10;
    public const uint VK_CONTROL = 0x11;
    public const uint VK_MENU = 0x12;   // Alt
    public const uint VK_CAPITAL = 0x14;   // CapsLock
    public const uint VK_NUMLOCK = 0x90;   // NumLock
    public const uint VK_SCROLL = 0x91;   // ScrollLock
    public const uint VK_END = 0x23;
    public const uint VK_HOME = 0x24;
    public const uint VK_LEFT = 0x25;
    public const uint VK_UP = 0x26;
    public const uint VK_RIGHT = 0x27;
    public const uint VK_DOWN = 0x28;
    public const uint VK_DELETE = 0x2E;
    public const uint VK_LWIN = 0x5B;
    public const uint VK_RWIN = 0x5C;
    public const uint VK_LCONTROL = 0xA2; // 左 Ctrl（低级键盘钩子可能返回此具体值）
    public const uint VK_RCONTROL = 0xA3; // 右 Ctrl
    public const uint VK_PROCESSKEY = 0xE5; // IME 合成中的按键（忽略，不缓冲）

   /// <summary>把虚拟键转为字符（考虑 Shift/CapsLock 等键盘状态）。返回写入缓冲的字符数；0 表示无字符 / dead key / IME 处理中。</summary>
    [DllImport("user32.dll")]
    public static extern int ToUnicode(
        uint wVirtKey,
        uint wScanCode,
        [MarshalAs(UnmanagedType.LPArray, SizeConst = 256)] byte[] lpKeyState,
        [Out][MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pwszBuff,
        int cchBuff,
        uint wFlags);

   /// <summary>取当前键盘状态（256 字节，含 Shift/CapsLock/各键按下状态）。</summary>
    [DllImport("user32.dll")]
    public static extern bool GetKeyboardState([MarshalAs(UnmanagedType.LPArray, SizeConst = 256)] byte[] lpKeyState);

   /// <summary>取按键的实时异步状态（不依赖消息队列）。返回值高位(0x8000)为 1 表示当前按下。</summary>
    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

   /// <summary>取按键的同步状态（基于调用线程消息队列快照）。返回值低位(0x0001)为 1 表示切换状态（如 CapsLock/NumLock 锁定）。</summary>
    [DllImport("user32.dll")]
    public static extern short GetKeyState(int vKey);
}
