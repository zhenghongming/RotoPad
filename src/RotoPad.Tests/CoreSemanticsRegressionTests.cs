using System;
using System.Collections.Generic;
using RotoPad.Core.Engine;

namespace RotoPad.Tests;

/// <summary>表达式数值类型覆盖与标准 Cron 日/周几 OR 语义回归。</summary>
public static class CoreSemanticsRegressionTests
{
    public static void Run()
    {
        Console.WriteLine("Core 语义回归:");
        TestExpressionNumericTypes();
        TestCronDayOfMonthOrDayOfWeek();
        TestCronToStringRoundTrip();
    }

    private static DateTime Local(int y, int m, int d, int hh, int mm = 0) =>
        new(y, m, d, hh, mm, 0, DateTimeKind.Unspecified);

    private static void TestExpressionNumericTypes()
    {
        var decimalVars = new Dictionary<string, object?> { ["x"] = 10m, ["zero"] = 0m };
        EngineSmokeTests.Assert("decimal 参与比较", ExpressionEngine.Eval("x > 5", decimalVars) is true);
        EngineSmokeTests.Assert("decimal 参与算术",
            ExpressionEngine.Eval("x + 1", decimalVars) is double d && Math.Abs(d - 11d) < 0.0001);
        EngineSmokeTests.Assert("decimal 的 Num() 不再变成 0",
            ExpressionEngine.Eval("Num(x)", decimalVars) is double n && Math.Abs(n - 10d) < 0.0001);
        EngineSmokeTests.Assert("decimal 0 与 0 相等", ExpressionEngine.Eval("zero == 0", decimalVars) is true);
        EngineSmokeTests.Assert("decimal 0 取反为真", ExpressionEngine.Eval("!zero", decimalVars) is true);

        var ushortVars = new Dictionary<string, object?> { ["x"] = (ushort)10 };
        EngineSmokeTests.Assert("ushort 参与比较", ExpressionEngine.Eval("x > 5", ushortVars) is true);
        EngineSmokeTests.Assert("ushort 参与算术",
            ExpressionEngine.Eval("x + 1", ushortVars) is double u && Math.Abs(u - 11d) < 0.0001);
    }

    private static void TestCronDayOfMonthOrDayOfWeek()
    {
        var cron = new CronExpression("0 0 9 1 * 1");
        EngineSmokeTests.Assert("Cron：每月 1 日命中（即使不是周一）", cron.IsHit(Local(2026, 12, 1, 9)));
        EngineSmokeTests.Assert("Cron：每周一命中（即使不是 1 日）", cron.IsHit(Local(2026, 12, 21, 9)));
        EngineSmokeTests.Assert("Cron：既非 1 日也非周一不命中", !cron.IsHit(Local(2026, 12, 22, 9)));

        var next1 = cron.NextHit(new DateTime(2026, 12, 20, 10, 0, 0));
        var next2 = next1 is null ? null : cron.NextHit(next1.Value);
        var next3 = next2 is null ? null : cron.NextHit(next2.Value);
        EngineSmokeTests.Assert("Cron：NextHit 不再跳过中间的周一",
            next1 == new DateTime(2026, 12, 21, 9, 0, 0)
            && next2 == new DateTime(2026, 12, 28, 9, 0, 0)
            && next3 == new DateTime(2027, 1, 1, 9, 0, 0),
            $"{next1} / {next2} / {next3}");
    }

    private static void TestCronToStringRoundTrip()
    {
        var onlyMonday = new CronExpression("0 0 9 * * 1");
        var rtMonday = new CronExpression(onlyMonday.ToString());
        EngineSmokeTests.Assert("Cron ToString：通配日 + 限定周几重解析后仍只周一命中",
            rtMonday.IsHit(Local(2026, 12, 21, 9)) && !rtMonday.IsHit(Local(2026, 12, 22, 9)),
            onlyMonday.ToString());

        var oddDayAndMonday = new CronExpression("0 0 9 */2 * 1");
        var rtOdd = new CronExpression(oddDayAndMonday.ToString());
        EngineSmokeTests.Assert("Cron ToString：*/n 与周几同时限定仍保持 AND",
            rtOdd.IsHit(Local(2026, 12, 21, 9)) && !rtOdd.IsHit(Local(2026, 12, 28, 9)),
            oddDayAndMonday.ToString());

        var bothRestricted = new CronExpression("0 0 9 1 * 1");
        var rtBoth = new CronExpression(bothRestricted.ToString());
        EngineSmokeTests.Assert("Cron ToString：日/周几同时限定重解析后仍保持 OR",
            rtBoth.IsHit(Local(2026, 12, 1, 9)) && rtBoth.IsHit(Local(2026, 12, 21, 9)),
            bothRestricted.ToString());
    }
}
