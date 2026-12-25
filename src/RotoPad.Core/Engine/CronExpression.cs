using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RotoPad.Core.Engine;

/// <summary>
/// 极简六字段 Cron 表达式解析器（秒 分 时 日 月 周几），零依赖、可离线测试。
/// 支持：*（任意）、*/n（步长）、a/n（从 a 到该字段上限按 n 步长）、a-b（区间）、a-b/n（区间步长）、a,b（枚举）、单值。
/// 周几：0=周日 … 6=周六（也接受 7=周日，取值范围 0-7），支持六字段 Cron 格式。
/// 用于自动运行的“定时”任务周期性判定，以及生成器预览「接下来几次运行时间」。
/// </summary>
public sealed class CronExpression
{
   // 各字段取值范围
    private static readonly (int Min, int Max)[] Ranges =
    {
        (0, 59),   // 秒
        (0, 59),   // 分
        (0, 23),   // 时
        (1, 31),   // 日
        (1, 12),   // 月
        (0, 6)   // 周几（输入允许 0-7，7 等于周日，内部归一化到 0-6）
    };

    private readonly bool[][] _allowed = new bool[6][];
    private readonly bool _domRestricted;
    private readonly bool _dowRestricted;

   /// <summary>解析 Cron 表达式；格式非法时抛 <see cref="FormatException"/>。</summary>
    public CronExpression(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new FormatException("Cron 表达式为空");
        }

        var fields = expression.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 6)
        {
            throw new FormatException($"Cron 需六字段（秒 分 时 日 月 周几），实际 {fields.Length} 字段：\"{expression}\"");
        }

        for (int i = 0; i < 6; i++)
        {
            var (min, max) = Ranges[i];
            _allowed[i] = new bool[max - min + 1];
            ParseField(fields[i], min, max, _allowed[i], i == 5);
        }

   // 标准 Cron：日与周几同时被限定时取 OR；字段以 * 开头（含 */n）视为未限定该字段。
        _domRestricted = !fields[3].StartsWith("*", StringComparison.Ordinal);
        _dowRestricted = !fields[5].StartsWith("*", StringComparison.Ordinal);
    }

    private static void ParseField(string field, int min, int max, bool[] allowed, bool isDow)
    {
   // 周几允许 0-7（7 等于周日 0）；其余字段的上限即 max
        int up = isDow ? 7 : max;

        foreach (var part in field.Split(','))
        {
            if (part == "*")
            {
                for (int v = min; v <= max; v++) allowed[v - min] = true;
                continue;
            }

            string rangePart = part;
            int step = 1;
            int slash = part.IndexOf('/');
            if (slash >= 0)
            {
                if (!int.TryParse(part.AsSpan(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out step) || step < 1)
                {
                    throw new FormatException($"Cron 步长非法：\"{part}\"");
                }

                rangePart = part.Substring(0, slash);
            }

            int lo, hi;
            if (rangePart == "*")
            {
                lo = min;
                hi = max;
            }
            else
            {
                int dash = rangePart.IndexOf('-');
                if (dash > 0)
                {
                    lo = ParseInt(rangePart.AsSpan(0, dash));
                    hi = ParseInt(rangePart.AsSpan(dash + 1));
                }
                else
                {
                    lo = ParseInt(rangePart);
   // a/n（不带区间）：按 a-上限/n 展开，与标准 cron 语义一致（如分钟 0/5 等价于 0-59/5）
                    hi = slash >= 0 ? up : lo;
                }
            }

            if (lo < min || hi > up || lo > hi)
            {
                throw new FormatException($"Cron 字段越界：\"{part}\"（范围 {min}-{up}）");
            }

            for (int v = lo; v <= hi; v += step)
            {
   // 周几 7 归一化为 0（周日）
                allowed[(isDow && v == 7 ? 0 : v) - min] = true;
            }
        }
    }

    private static int ParseInt(ReadOnlySpan<char> s)
    {
        if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            throw new FormatException($"Cron 数值非法：\"{s.ToString()}\"");
        }

        return v;
    }

   /// <summary>判断给定时刻是否命中该 Cron 表达式。</summary>
    public bool IsHit(DateTime dt)
    {
        DateTime local = ToClock(dt);
        return _allowed[0][local.Second] && MatchesMinute(local);
    }

   /// <summary>
   /// 在 <c>[from, to]</c>（闭区间，精确到秒）里找**最晚**的命中时刻；区间内没有命中返回 null。
   /// <para>
   /// 供调度器按「上次轮询 → 这次轮询」的时间区间补判：轮询间隔被睡眠、线程池拥塞拉长时，
   /// 只判「此刻」会把整段错过。按分钟粗筛——分/时/日/月/周几不命中的整分钟直接跳过，
   /// 所以间隔很长（睡了一夜）也不会逐秒扫描。
   /// </para>
   /// </summary>
    public DateTime? LatestHit(DateTime from, DateTime to)
    {
        from = TruncateToSecond(ToClock(from));
        to = TruncateToSecond(ToClock(to));
        if (from > to)
        {
            return null;
        }

        DateTime? latest = null;
        DateTime firstMinute = TruncateToMinute(from);
        DateTime lastMinute = TruncateToMinute(to);
        for (DateTime minute = firstMinute; minute <= lastMinute; minute = minute.AddMinutes(1))
        {
            if (!MatchesMinute(minute))
            {
                continue;
            }

   // 首尾两个分钟只扫区间内的秒；从晚到早找，命中即停
            int first = minute == firstMinute ? from.Second : 0;
            int last = minute == lastMinute ? to.Second : 59;
            for (int second = last; second >= first; second--)
            {
                if (_allowed[0][second])
                {
                    latest = minute.AddSeconds(second);
                    break;
                }
            }
        }

        return latest;
    }

   /// <summary>
   /// <paramref name="after"/> 之后（不含）最早的命中时刻；<paramref name="maxYears"/> 年内没有命中返回 null。
   /// <para>
   /// 逐级跳跃而不是逐秒扫描：日/月/周几不命中的整天、时不命中的整小时、分不命中的整分钟直接跳过，
   /// 所以「仅 2 月 29 日零点」这种极低频表达式也只需几千次比较。
   /// 生成器的「接下来 N 次运行时间」用它计算，不再在界面线程上逐秒扫到两千万次。
   /// </para>
   /// </summary>
    public DateTime? NextHit(DateTime after, int maxYears = 10)
    {
        DateTime t = TruncateToSecond(ToClock(after)).AddSeconds(1);
        if (t > DateTime.MaxValue.AddYears(-Math.Max(1, maxYears)))
        {
            return null;
        }

        DateTime limit = t.AddYears(maxYears);
        while (t < limit)
        {
            if (!MatchesDay(t))
            {
                t = new DateTime(t.Year, t.Month, t.Day, 0, 0, 0, t.Kind).AddDays(1);
                continue;
            }

            if (!_allowed[2][t.Hour])
            {
                t = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Kind).AddHours(1);
                continue;
            }

            if (!_allowed[1][t.Minute])
            {
                t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Kind).AddMinutes(1);
                continue;
            }

            if (_allowed[0][t.Second])
            {
                return t;
            }

            t = t.AddSeconds(1);
        }

        return null;
    }

   /// <summary><paramref name="after"/> 之后（不含）最早的 <paramref name="count"/> 次命中时刻（不足时为实际找到的个数）。</summary>
    public IReadOnlyList<DateTime> GetNextHits(DateTime after, int count)
    {
        var hits = new List<DateTime>(Math.Max(0, count));
        if (count <= 0)
        {
            return hits;
        }

        DateTime t = TruncateToSecond(ToClock(after));
        while (hits.Count < count && NextHit(t) is { } next)
        {
            hits.Add(next);
            t = next;
        }

        return hits;
    }

   /// <summary>
    /// 归一到本地时钟。只转换 Kind=Utc 的值：未指定 Kind 的时间直接按表面时刻使用
   /// （<see cref="DateTime.ToLocalTime"/> 会把它当成 UTC，在东八区 09:00 就变成了 17:00）。
   /// </summary>
    private static DateTime ToClock(DateTime dt) => dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt;

    /// <summary>秒以外的五个字段（分/时/日/月/周几）是否命中。</summary>
    private bool MatchesMinute(DateTime dt) =>
        _allowed[1][dt.Minute]
        && _allowed[2][dt.Hour]
        && MatchesDay(dt);

   /// <summary>
   /// 日/月/周几三个字段是否命中（决定「这一天」有没有计划）。
   /// 标准 Cron 的日与周几同时限定时是并集：每月 1 日或每周一都命中。
   /// </summary>
    private bool MatchesDay(DateTime dt)
    {
        bool month = _allowed[4][dt.Month - 1];   // 月范围 1-12（索引 0-11）
        bool dom = _allowed[3][dt.Day - 1];       // 日范围 1-31（索引 0-30）
        bool dow = _allowed[5][(int)dt.DayOfWeek]; // DayOfWeek: Sunday=0
        if (!month) return false;
        return _domRestricted && _dowRestricted ? dom || dow : dom && dow;
    }

    private static DateTime TruncateToSecond(DateTime dt) =>
        new(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second, dt.Kind);

    private static DateTime TruncateToMinute(DateTime dt) =>
        new(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, 0, dt.Kind);

    public override string ToString()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 6; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(FormatField(i));
        }

        return sb.ToString();
    }

    /// <summary>
    /// 输出等价的字段文本。日和周的“是否以 * 开头”会改变 AND/OR 语义，
    /// 所以非限定且部分命中的字段（只来自 */n）要还原成 */n，不能展开成显式列表。
    /// </summary>
    private string FormatField(int index)
    {
        var allowed = _allowed[index];
        var (min, max) = Ranges[index];
        int length = max - min + 1;
        bool full = true;
        for (int k = 0; k < length; k++)
        {
            if (!allowed[k]) { full = false; break; }
        }

        if (index is 3 or 5)
        {
            bool restricted = index == 3 ? _domRestricted : _dowRestricted;
            if (!restricted)
            {
                if (full) return "*";
                int step = DetectStep(allowed, length);
                if (step > 0) return "*/" + step.ToString(CultureInfo.InvariantCulture);
            }
        }
        else if (full)
        {
            return "*";
        }

        var parts = new List<string>();
        for (int v = min; v <= max; v++)
        {
            if (allowed[v - min]) parts.Add(v.ToString(CultureInfo.InvariantCulture));
        }
        return parts.Count == 0 ? "-" : string.Join(",", parts);
    }

    private static int DetectStep(bool[] allowed, int length)
    {
        if (!allowed[0]) return -1;
        int step = 0;
        for (int i = 1; i < length; i++)
        {
            if (allowed[i]) { step = i; break; }
        }
        if (step == 0) return length;
        for (int i = 0; i < length; i++)
        {
            if (allowed[i] != (i % step == 0)) return -1;
        }
        return step;
    }
}
