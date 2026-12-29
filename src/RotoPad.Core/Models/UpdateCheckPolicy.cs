using System;

namespace RotoPad.Core.Models;

/// <summary>自动检查更新的频率策略：启动时自动检查每 24 小时最多执行一次。</summary>
public static class UpdateCheckPolicy
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>当前是否应当执行自动检查：从未检查过，或距上次检查已满 24 小时。
    /// 时钟回拨（上次时间晚于当前时间）时也允许检查一次，避免永远跳过。</summary>
    public static bool IsAutoCheckDue(DateTimeOffset? lastCheckUtc, DateTimeOffset nowUtc)
    {
        if (lastCheckUtc is null) return true;
        var elapsed = nowUtc - lastCheckUtc.Value;
        return elapsed < TimeSpan.Zero || elapsed >= Interval;
    }
}
