using System.Collections.Generic;
using RotoPad.Core.Input;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>鼠标手势识别器离线测试（纯 Core，无 WPF 依赖）。</summary>
public static class GestureRecognizerTests
{
    public static void Run()
    {
        Console.WriteLine("GestureRecognizer(鼠标手势识别):");

        const double tol = 30;
        const double min = 14;

   // 构造一条从 (x0,y0) 到 (x1,y1) 的等距采样点列
        static List<GPoint> Line(double x0, double y0, double x1, double y1, int n = 12)
        {
            var pts = new List<GPoint>(n + 1);
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                pts.Add(new GPoint(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t));
            }

            return pts;
        }

   // 1) 纯方向识别
        AssertEq("向上=U", MouseGestureRecognizer.Recognize(Line(100, 300, 100, 100, 12), tol, min), "U");
        AssertEq("向右=R", MouseGestureRecognizer.Recognize(Line(100, 200, 400, 200, 12), tol, min), "R");
        AssertEq("向下=D", MouseGestureRecognizer.Recognize(Line(100, 100, 100, 300, 12), tol, min), "D");
        AssertEq("向左=L", MouseGestureRecognizer.Recognize(Line(400, 200, 100, 200, 12), tol, min), "L");

   // 2) 对角方向
        AssertEq("右上=UR", MouseGestureRecognizer.Recognize(Line(100, 300, 300, 100, 12), tol, min), "UR");
        AssertEq("左上=UL", MouseGestureRecognizer.Recognize(Line(300, 300, 100, 100, 12), tol, min), "UL");
        AssertEq("右下=DR", MouseGestureRecognizer.Recognize(Line(100, 100, 300, 300, 12), tol, min), "DR");
        AssertEq("左下=DL", MouseGestureRecognizer.Recognize(Line(300, 100, 100, 300, 12), tol, min), "DL");

   // 3) 两笔组合（先左后右）：验证锚点推进后能识别反向第二笔
        var two = Line(400, 200, 100, 200, 8);
        two.AddRange(Line(100, 200, 400, 200, 8));
        AssertEq("左后右=L,R", MouseGestureRecognizer.Recognize(two, tol, min), "L,R");

   // 4) 先上后下
        var ud = Line(100, 300, 100, 100, 8);
        ud.AddRange(Line(100, 100, 100, 300, 8));
        AssertEq("上后下=U,D", MouseGestureRecognizer.Recognize(ud, tol, min), "U,D");

   // 5) 位移过小 → 空串
        AssertEq("抖动为空", MouseGestureRecognizer.Recognize(Line(100, 100, 105, 102, 4), tol, min), string.Empty);

   // 6) 容差内微偏仍识别为原方向
        AssertEq("容差内仍=U", MouseGestureRecognizer.Recognize(Line(100, 300, 110, 100, 12), tol, min), "U");

   // 7) 小幅来回抖动不影响主方向
        var jitter = new List<GPoint>
        {
            new(100, 300), new(102, 290), new(99, 270), new(101, 240), new(100, 200), new(100, 160)
        };
        AssertEq("带抖仍=U", MouseGestureRecognizer.Recognize(jitter, tol, min), "U");

   // 8) 小容差（15°）下，20° 直线仍只应得到一个 R
   //    （回归：修复前同档位因与中轴夹角 20° > 容差 15° 而反复“换向”，被识别成 R,R,R,…）
        double rad = 20 * Math.PI / 180.0;
        var slanted = Line(100, 300, 100 + 200 * Math.Cos(rad), 300 + 200 * Math.Sin(rad), 20);
        AssertEq("小容差下 20° 直线=R", MouseGestureRecognizer.Recognize(slanted, 15, min), "R");

   // 9) 先向右再向右下（45°）：默认容差与小容差下都应识别为 R,DR（确认修复没有吞掉真正的换向）
        var rd = Line(100, 200, 300, 200, 8);
        rd.AddRange(Line(300, 200, 400, 300, 8));
        AssertEq("右后右下=R,DR", MouseGestureRecognizer.Recognize(rd, tol, min), "R,DR");
        AssertEq("右后右下=R,DR（容差 15°）", MouseGestureRecognizer.Recognize(rd, 15, min), "R,DR");

   // ---- Match 最长前缀匹配 ----
        var gestures = new Dictionary<string, string?>
        {
            ["U"] = "actU",
            ["U,R"] = "actUR",
            ["L,R"] = "actLR"
        };
        AssertEq("匹配 U", MouseGestureRecognizer.Match("U", gestures), "actU");
        AssertEq("最长前缀匹配 U,R", MouseGestureRecognizer.Match("U,R", gestures), "actUR");
        AssertEq("未配置返回 null", MouseGestureRecognizer.Match("D", gestures), null);
        AssertEq("空串返回 null", MouseGestureRecognizer.Match("", gestures), null);
        AssertEq("空字典返回 null", MouseGestureRecognizer.Match("U", new Dictionary<string, string?>()), null);

   // ---- GPoint ----
        Assert("GPoint 相等", new GPoint(1, 2).Equals(new GPoint(1, 2)));
        Assert("GPoint 不等", !new GPoint(1, 2).Equals(new GPoint(2, 1)));
    }

    private static void Assert(string name, bool ok, string? detail = null)
        => EngineSmokeTests.Assert(name, ok, detail);

    private static void AssertEq<T>(string name, T actual, T expected)
        => EngineSmokeTests.AssertEq(name, actual, expected);
}
