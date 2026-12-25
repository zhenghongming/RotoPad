using System;
using System.IO;
using System.Text.Json;
using RotoPad.Core.Input;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 轮盘 3D 立体样式配置与方向 B（微倾透视全息转盘）3D 透视投影/逆透视命中离线测试。
/// </summary>
internal static class Radial3DStyleTests
{
    public static void Run()
    {
        Console.WriteLine("轮盘 3D 立体样式与 3D 透视投影:");

   // 1) 默认配置与顺序校验（方向 A → 方向 C → 方向 B → 经典平面）
        var cfg = new RadialMenuConfig();
        EngineSmokeTests.AssertEq("默认 3D 样式为方向 A（精密阶梯机械盘）", cfg.Wheel3DStyle, Radial3DStyle.MachinedDeck);
        EngineSmokeTests.AssertEq("方向 A 枚举值=0", (int)Radial3DStyle.MachinedDeck, 0);
        EngineSmokeTests.AssertEq("方向 C 枚举值=1", (int)Radial3DStyle.TactileHardware, 1);
        EngineSmokeTests.AssertEq("方向 B 枚举值=2", (int)Radial3DStyle.TiltedHolo, 2);
        EngineSmokeTests.AssertEq("经典平面枚举值=3", (int)Radial3DStyle.Flat, 3);
        EngineSmokeTests.AssertEq("方向 B 视差微倾默认关闭", cfg.HoloParallaxTilt, false);

   // 非法枚举值自动回退默认值
        cfg.Wheel3DStyle = (Radial3DStyle)99;
        EngineSmokeTests.AssertEq("非法 3D 样式回退默认方向 A", cfg.Effective3DStyle, Radial3DStyle.MachinedDeck);

   // 2) JSON 序列化往返 + 旧配置缺少 wheel3DStyle 字段兼容
        cfg.Wheel3DStyle = Radial3DStyle.TiltedHolo;
        cfg.HoloParallaxTilt = true;
        string json = JsonSerializer.Serialize(cfg);
        var roundTrip = JsonSerializer.Deserialize<RadialMenuConfig>(json);
        EngineSmokeTests.Assert("3D 样式配置往返非 null", roundTrip is not null);
        if (roundTrip is not null)
        {
            EngineSmokeTests.AssertEq("往返保留 Wheel3DStyle=TiltedHolo", roundTrip.Wheel3DStyle, Radial3DStyle.TiltedHolo);
            EngineSmokeTests.AssertEq("往返保留 HoloParallaxTilt=true", roundTrip.HoloParallaxTilt, true);
        }

   // 模拟旧配置 JSON（未写 wheel3DStyle / holoParallaxTilt，或仍带已移除的 hardwareChassis）→ 正常反序列化并取默认值
        var legacy = JsonSerializer.Deserialize<RadialMenuConfig>("{\"RingSize\":480,\"WheelStyle\":\"frost\",\"HardwareChassis\":1}");
        EngineSmokeTests.Assert("旧配置反序列化成功", legacy is not null);
        if (legacy is not null)
        {
            EngineSmokeTests.AssertEq("旧配置缺字段默认方向 A", legacy.Effective3DStyle, Radial3DStyle.MachinedDeck);
            EngineSmokeTests.AssertEq("旧配置缺字段视差默认关闭", legacy.HoloParallaxTilt, false);
        }

   // 3) 方向 B 3D 透视投影 + 逆透视射线求交精度校验
        var cam = HoloCamera.CreateDefault(420, 360);
        var topP = cam.Project(0, -180, 0);   // 12 点远端
        var botP = cam.Project(0, 180, 0);   // 6 点近端
        EngineSmokeTests.Assert("透视近大远小：6 点缩放大于 12 点", botP.Scale > topP.Scale,
            $"bot={botP.Scale:F3}, top={topP.Scale:F3}");
        EngineSmokeTests.Assert("透视深度：6 点比 12 点更靠近相机", botP.Depth > topP.Depth,
            $"bot={botP.Depth:F1}, top={topP.Depth:F1}");

   // 盘面多点往返误差 < 0.05px
        double maxErr = 0;
        foreach (double z in new[] { 0.0, 6.0, 13.0, 40.0 })
        {
            for (int deg = -180; deg < 180; deg += 30)
            {
                double rad = deg * Math.PI / 180.0;
                double r = (deg % 60 == 0) ? 140.0 : 80.0;
                double u = Math.Cos(rad) * r, v = Math.Sin(rad) * r;
                var p = cam.Project(u, v, z);
                var (u2, v2) = cam.Unproject(p.X, p.Y, z);
                double err = Math.Sqrt((u - u2) * (u - u2) + (v - v2) * (v - v2));
                if (err > maxErr) maxErr = err;
            }
        }
        EngineSmokeTests.Assert("逆透视往返误差 < 0.05px", maxErr < 0.05, $"maxErr={maxErr:F4}");

   // 极坐标方向命中角度误差 < 0.1°（测试 12 点=-90°、3 点=0°、6 点=90°、9 点=180°）
        var pTop = cam.Project(0, -140, 6);
        cam.TryHitPolar(pTop.X, pTop.Y, 6, out double dTop, out double aTop);
        EngineSmokeTests.Assert("12 点逆透视距离精确", Math.Abs(dTop - 140.0) < 0.05, $"dist={dTop:F3}");
        EngineSmokeTests.Assert("12 点逆透视角度=-90°", Math.Abs(aTop - (-90.0)) < 0.1, $"ang={aTop:F3}");

        var pRight = cam.Project(160, 0, 6);
        cam.TryHitPolar(pRight.X, pRight.Y, 6, out double dRight, out double aRight);
        EngineSmokeTests.Assert("3 点逆透视距离精确", Math.Abs(dRight - 160.0) < 0.05, $"dist={dRight:F3}");
        EngineSmokeTests.Assert("3 点逆透视角度=0°", Math.Abs(aRight) < 0.1, $"ang={aRight:F3}");

   // 屏幕外接框缩放系数：倾斜盘面垂直高度小于原始直径
        var (sx, sy) = cam.EstimateScreenExtentScale(200);
        EngineSmokeTests.Assert("透视垂直占空比 < 0.92", sy < 0.92 && sy > 0.55, $"sy={sy:F3}");
        EngineSmokeTests.Assert("透视水平占空比合理", sx > 0.80 && sx < 1.20, $"sx={sx:F3}");

   // 4) 3D 几何采样与背面剔除校验
        var circle = RadialHoloGeometry.SampleCircle(180, 36);
        EngineSmokeTests.AssertEq("圆周采样点数=36", circle.Count, 36);

        var sec = RadialHoloGeometry.SampleAnnularSector(40, 120, -108, -72, 4);
        EngineSmokeTests.AssertEq("扇环采样点数=10", sec.Count, 10);

        var sq = RadialHoloGeometry.SampleRoundedSquare(0, 0, 22, 6);
        EngineSmokeTests.AssertEq("圆角方片采样点数=12", sq.Count, 12);

   // 位于近端（v > 0）的外侧壁面向相机可见；远端（v < 0）的外侧壁背对相机被剔除
        var b0 = cam.Project(20, 180, 0);
        var b1 = cam.Project(-20, 180, 0);
        var t1 = cam.Project(-20, 180, 14);
        bool frontVisible = RadialHoloGeometry.TryEvaluateWall(b0, b1, t1, 20, 180, -20, 180, out _);

        var rb0 = cam.Project(-20, -180, 0);
        var rb1 = cam.Project(20, -180, 0);
        var rt1 = cam.Project(20, -180, 14);
        bool backVisible = RadialHoloGeometry.TryEvaluateWall(rb0, rb1, rt1, -20, -180, 20, -180, out _);
        EngineSmokeTests.Assert("背面剔除：近端侧壁可见、远端侧壁剔除", frontVisible && !backVisible,
            $"front={frontVisible}, back={backVisible}");
    }
}
