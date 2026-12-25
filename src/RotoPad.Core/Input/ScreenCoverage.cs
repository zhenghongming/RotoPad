namespace RotoPad.Core.Input;

/// <summary>
/// 「窗口是否铺满它所在的那块显示器」的几何判定，纯计算、放 Core 以便离线测试。
/// 用于全屏应用检测（全屏时禁用中键面板）。
/// </summary>
public static class ScreenCoverage
{
   /// <summary>默认的边缘容差（像素）：最大化窗口的边框会略超出显示器工作区，不应因此不算铺满。</summary>
    public const int DefaultTolerance = 4;

    /// <summary>
    /// 判断窗口矩形是否覆盖整块显示器。必须与窗口**所在显示器**的 bounds 比较，而不是与 (0,0) 比较：
    /// 副屏在左方或上方时坐标为负，写死原点的话副屏上的全屏窗口永远判为非全屏。
    /// </summary>
    /// <param name="tolerance">允许的边缘误差（像素）。</param>
    public static bool CoversScreen(
        int left, int top, int right, int bottom,
        int screenLeft, int screenTop, int screenRight, int screenBottom,
        int tolerance = DefaultTolerance)
    {
        if (tolerance < 0)
        {
            tolerance = 0;
        }

        return left <= screenLeft + tolerance
               && top <= screenTop + tolerance
               && right >= screenRight - tolerance
               && bottom >= screenBottom - tolerance;
    }
}
