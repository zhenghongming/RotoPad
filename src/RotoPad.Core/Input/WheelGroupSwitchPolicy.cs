using System;

namespace RotoPad.Core.Input;

/// <summary>
/// 面板“滚轮切换分组”的防误触策略。
/// 背景：中键与滚轮一体的鼠标，按下中键时会顺带发出一两个 <c>WM_MOUSEWHEEL</c>；
/// 动作面板正好弹在光标下，于是刚呼出就被切到下一个分组（用户观感是“打开就跳到 test 分组”）。
/// 规则：面板**刚变为可见**后的一小段时间内收到的滚轮，一律视为呼出手势的噪声，不切分组。
/// </summary>
public static class WheelGroupSwitchPolicy
{
   /// <summary>弹出后多少毫秒内的滚轮忽略（不含用户真正想翻页的场景：忍住这一下再滚即可）。</summary>
    public const double GraceMs = 380;

   /// <summary>该滚轮是否应当被忽略（距面板变为可见不足 <see cref="GraceMs"/>）。</summary>
    public static bool ShouldIgnore(double millisecondsSinceShown)
        => double.IsNaN(millisecondsSinceShown) || millisecondsSinceShown < GraceMs;

   /// <summary>
   /// 综合判定：宽限期内、或**中键仍按住**时应忽略滚轮。
   /// 按住中键的同时不可能是在“翻页”，那只会是鼠标驱动顺带发出的滚轮噪声。
   /// </summary>
    public static bool ShouldIgnore(double millisecondsSinceShown, bool middleButtonHeld)
        => middleButtonHeld || ShouldIgnore(millisecondsSinceShown);
}
