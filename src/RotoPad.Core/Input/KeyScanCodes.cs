namespace RotoPad.Core.Input;

/// <summary>
/// 合成键盘输入（SendInput）用的按键分类，纯查表、放 Core 以便离线测试。
/// <para>
/// SendInput 的 <c>KEYBDINPUT</c> 只填虚拟键码时，部分程序（远程桌面、游戏、个别 Java / Qt 程序）
/// 会因为扫描码为 0 而忽略这次按键；方向键、Home/End/PageUp/PageDown/Insert/Delete 这类「扩展键」
/// 还必须带 <c>KEYEVENTF_EXTENDEDKEY</c>，否则会被对方当成小键盘上的同名键。
/// </para>
/// </summary>
public static class KeyScanCodes
{
   /// <summary>
    /// 该虚拟键码是否为扩展键（键盘上以 E0 前缀扫描码上报的键）。
    /// 发送这些键时必须同时置 <c>KEYEVENTF_EXTENDEDKEY</c>（按下与抬起都要）。
    /// </summary>
    public static bool IsExtendedKey(int vk) => vk switch
    {
        0x21 or 0x22 or 0x23 or 0x24 => true,   // PageUp / PageDown / End / Home
        0x25 or 0x26 or 0x27 or 0x28 => true,   // ← ↑ → ↓
        0x2D or 0x2E => true,                   // Insert / Delete
        0x5B or 0x5C or 0x5D => true,           // 左 Win / 右 Win / 应用菜单键
        0x6C or 0x6F => true,                   // 小键盘回车 / 小键盘除号（小键盘数字与小键盘运算符不是扩展键）
        0x90 => true,                           // NumLock
        0xA3 or 0xA5 => true,                   // 右 Ctrl / 右 Alt（通用 VK_CONTROL / VK_MENU 是左边的，不是扩展键）
        0x2C => true,                           // PrintScreen
        0x03 => true,                           // Ctrl+Break
        >= 0xA6 and <= 0xB7 => true,            // 浏览器 / 音量 / 媒体键
        _ => false
    };
}
