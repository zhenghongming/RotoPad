using System;
using System.Threading;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 标记「本程序自己刚写过剪贴板」的时间窗，供 <c>ClipboardChangedSource</c> 忽略自己造成的剪贴板变化。
/// <para>
/// 粘贴流程（写入载荷 → Ctrl+V → 还原）每跑一次就产生两次剪贴板变化，「剪贴板变化」事件规则会被自己触发：
/// 轻则多跑一遍，重则「变化 → 处理 → 写回剪贴板」无限循环。
/// </para>
/// 写入方在动剪贴板前调一次 <see cref="Mark"/>；监听方在 <see cref="IsRecent"/> 为真时丢弃这次变化。
/// 窗口取得较短（毫秒级的消息投递延迟足够），只为兜住「剪贴板所有者不是本进程」的写入方式；
/// 常规情况靠所有者进程判定，不受这个时间窗影响。
/// </summary>
internal static class ClipboardSelfWrite
{
    private static readonly long SuppressMs = 1500;
    private static long _suppressUntilTick;

    /// <summary>标记一次本程序发起的剪贴板写入（从现在起一小段时间内的剪贴板变化视为自己造成）。</summary>
    public static void Mark()
    {
        long until = Environment.TickCount64 + SuppressMs;
        Interlocked.Exchange(ref _suppressUntilTick, Math.Max(until, Interlocked.Read(ref _suppressUntilTick)));
    }

    /// <summary>是否处在刚刚由本程序写入剪贴板的时间窗内。</summary>
    public static bool IsRecent => Environment.TickCount64 < Volatile.Read(ref _suppressUntilTick);
}
