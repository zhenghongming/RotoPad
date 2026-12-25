using System;
using System.Collections.Generic;

namespace RotoPad.Core.Input;

/// <summary>
/// 方向 B（微倾透视全息转盘）的纯数学 3D 透视投影与逆透视命中引擎（无 WPF 依赖，可离线测试）。
///
/// 局部盘面坐标系：
///   u：向右（像素）；v：向下（像素，12 点方向为 -90°）；z：垂直盘面向上（指向观察者）。
/// 相机变换：
///   先绕 Z 轴偏航 <see cref="YawDeg"/>，再绕 X 轴向后俯仰 <see cref="PitchDeg"/>，
///   最后以焦距 <see cref="FocalLength"/> 做近大远小透视投影到 2D 屏幕。
/// </summary>
public readonly record struct HoloCamera(
    double CenterX,
    double CenterY,
    double FocalLength = 940.0,
    double PitchDeg = 26.0,
    double YawDeg = -5.5)
{
   /// <summary>默认推荐视角：26° 俯视透视倾角 + -5.5° 微偏航（立体纵深强且 24 格文字依然清晰）。</summary>
    public static HoloCamera CreateDefault(double centerX, double centerY)
        => new(centerX, centerY, FocalLength: 940.0, PitchDeg: 26.0, YawDeg: -5.5);

   /// <summary>将盘面局部 3D 坐标 (u, v, z) 投影到 2D 屏幕坐标，并返回透视缩放比与相机深度。</summary>
    public HoloPoint2D Project(double u, double v, double z)
    {
        double p = PitchDeg * Math.PI / 180.0;
        double y = YawDeg * Math.PI / 180.0;
        double cosP = Math.Cos(p), sinP = Math.Sin(p);
        double cosY = Math.Cos(y), sinY = Math.Sin(y);

        double x1 = u * cosY - v * sinY;
        double y1 = u * sinY + v * cosY;
        double y2 = y1 * cosP - z * sinP;
        double zCam = y1 * sinP + z * cosP;

        double denom = FocalLength - zCam;
        double s = denom > 60.0 ? FocalLength / denom : 4.0;
        return new HoloPoint2D(CenterX + x1 * s, CenterY + y2 * s, s, zCam);
    }

   /// <summary>
   /// 逆透视射线求交：将 2D 屏幕坐标 (sx, sy) 反算到指定高度 <paramref name="zPlane"/> 的盘面局部坐标 (u, v)。
   /// 采用 6 步不动点迭代，精度优于 0.01px，保证 3D 倾斜盘面指哪打哪。
   /// </summary>
    public (double U, double V) Unproject(double sx, double sy, double zPlane = 0.0)
    {
        double p = PitchDeg * Math.PI / 180.0;
        double y = YawDeg * Math.PI / 180.0;
        double cosP = Math.Cos(p), sinP = Math.Sin(p);
        double cosY = Math.Cos(y), sinY = Math.Sin(y);
        if (Math.Abs(cosP) < 1e-4) cosP = 1e-4;

        double u = sx - CenterX;
        double v = (sy - CenterY) / cosP;

        for (int k = 0; k < 6; k++)
        {
            double y1 = u * sinY + v * cosY;
            double zCam = y1 * sinP + zPlane * cosP;
            double denom = FocalLength - zCam;
            double s = denom > 60.0 ? FocalLength / denom : 4.0;
            double x1 = (sx - CenterX) / s;
            double y2 = (sy - CenterY) / s;
            double y1New = (y2 + zPlane * sinP) / cosP;
            u = x1 * cosY + y1New * sinY;
            v = -x1 * sinY + y1New * cosY;
        }

        return (u, v);
    }

   /// <summary>将屏幕坐标 (sx, sy) 逆透视映射到盘面极坐标（相对圆心的距离与角度，单位：度，-180..180）。</summary>
    public bool TryHitPolar(double sx, double sy, double zPlane, out double dist, out double angleDeg)
    {
        var (u, v) = Unproject(sx, sy, zPlane);
        dist = Math.Sqrt(u * u + v * v);
        angleDeg = Math.Atan2(v, u) * 180.0 / Math.PI;
        return true;
    }

   /// <summary>
   /// 计算透视倾斜后整盘在屏幕空间中的半宽/半高缩放系数，
   /// 供 <c>PositionNearPoint</c> 精确夹紧屏幕边界，避免透明留白提前顶偏或边缘截断。
   /// </summary>
    public (double ScaleX, double ScaleY) EstimateScreenExtentScale(double wheelRadius)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < 16; i++)
        {
            double a = i * Math.PI / 8.0;
            var pt = Project(Math.Cos(a) * wheelRadius, Math.Sin(a) * wheelRadius, 0);
            if (pt.X < minX) minX = pt.X;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.Y > maxY) maxY = pt.Y;
        }

        double halfW = Math.Max(1.0, (maxX - minX) * 0.5);
        double halfH = Math.Max(1.0, (maxY - minY) * 0.5);
        double r = Math.Max(1.0, wheelRadius);
        return (halfW / r, halfH / r);
    }
}

/// <summary>3D 透视投影后的 2D 屏幕点与深度信息。</summary>
public readonly record struct HoloPoint2D(double X, double Y, double Scale, double Depth);

/// <summary>方向 B 的 3D 多边形采样、背面剔除侧壁判定与光照工具。</summary>
public static class RadialHoloGeometry
{
   /// <summary>按顺时针采样圆周多边形（用于玻璃底盘、中心旋钮棱柱）。</summary>
    public static List<(double U, double V)> SampleCircle(double radius, int segments = 48)
    {
        int n = Math.Max(8, segments);
        var pts = new List<(double U, double V)>(n);
        for (int i = 0; i < n; i++)
        {
            double ang = i * (Math.PI * 2.0 / n);
            pts.Add((Math.Cos(ang) * radius, Math.Sin(ang) * radius));
        }
        return pts;
    }

   /// <summary>按顺时针采样圆角环形扇区边界点（外弧正向 + 内弧反向闭合）。</summary>
    public static List<(double U, double V)> SampleAnnularSector(
        double rIn, double rOut, double startDeg, double endDeg, int arcSegments = 5)
    {
        int segs = Math.Max(2, arcSegments);
        var pts = new List<(double U, double V)>((segs + 1) * 2);
        double sweep = endDeg - startDeg;
        for (int i = 0; i <= segs; i++)
        {
            double ang = (startDeg + sweep * i / segs) * Math.PI / 180.0;
            pts.Add((Math.Cos(ang) * rOut, Math.Sin(ang) * rOut));
        }
        for (int i = segs; i >= 0; i--)
        {
            double ang = (startDeg + sweep * i / segs) * Math.PI / 180.0;
            pts.Add((Math.Cos(ang) * rIn, Math.Sin(ang) * rIn));
        }
        return pts;
    }

   /// <summary>按顺时针采样 3D 空中晶体方片（圆角正方形）。</summary>
    public static List<(double U, double V)> SampleRoundedSquare(double cu, double cv, double half, double cornerR)
    {
        double r = Math.Max(1.0, Math.Min(cornerR, half * 0.9));
        var pts = new List<(double U, double V)>(12);
        (double ox, double oy, double s, double e)[] corners =
        [
            (cu + half - r, cv - half + r, -Math.PI / 2.0, 0.0),
            (cu + half - r, cv + half - r, 0.0, Math.PI / 2.0),
            (cu - half + r, cv + half - r, Math.PI / 2.0, Math.PI),
            (cu - half + r, cv - half + r, Math.PI, Math.PI * 1.5)
        ];
        foreach (var (ox, oy, s, e) in corners)
        {
            for (int k = 0; k <= 2; k++)
            {
                double a = s + (e - s) * k / 2.0;
                pts.Add((ox + Math.Cos(a) * r, oy + Math.Sin(a) * r));
            }
        }
        return pts;
    }

   /// <summary>
   /// 判断投影后的侧面四边形 (p0→p1→p2→p3) 是否朝向相机可见，并输出受光系数（-1..1）。
   /// </summary>
    public static bool TryEvaluateWall(
        HoloPoint2D bot0, HoloPoint2D bot1, HoloPoint2D top1,
        double u0, double v0, double u1, double v1,
        out double lightFactor)
    {
        lightFactor = 0;
        double cross = (bot1.X - bot0.X) * (top1.Y - bot0.Y) - (bot1.Y - bot0.Y) * (top1.X - bot0.X);
        if (cross <= 0.15) return false;

        double du = u1 - u0, dv = v1 - v0;
        double len = Math.Sqrt(du * du + dv * dv);
        if (len < 1e-6) return false;

        double nx = dv / len, ny = -du / len;
   // 主光来自左上偏前 (+0.55, -0.55) 与屏幕视角方向叠加，突出棱柱立体反差
        lightFactor = Math.Clamp(nx * 0.65 + ny * 0.75, -1.0, 1.0);
        return true;
    }
}
