namespace RotoPad.Core.Models;

/// <summary>
/// 一组被判定为冲突（指向同一物理键）的热键条目。
/// 同一 NormalizedKey 下多于一条即说明它们无法同时注册（系统只接受其中一个）。
/// </summary>
public sealed class HotkeyConflict
{
   /// <summary>归一后的键标识（小写、修饰键排序），如 "alt+ctrl+q"。</summary>
    public string NormalizedKey { get; init; } = string.Empty;

   /// <summary>参与冲突的全部热键条目（≥2）。</summary>
    public List<HotkeyEntry> Entries { get; init; } = new();
}
