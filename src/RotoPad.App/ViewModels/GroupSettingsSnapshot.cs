using RotoPad.Core.Models;

namespace RotoPad.App.ViewModels;

/// <summary>
/// 「分组与动作管理」窗口下半部分（轮盘 / 手势设置）在窗口打开那一刻的取值。
/// <para>
/// 这个窗口里动作页区域的编辑是即时生效的，而轮盘 / 手势设置是「保存并关闭」才生效——
/// 其中一部分（外圈 16 格、第三圈、文字布局、3D 样式等）为了即时预览会直接写进配置对象。
/// 所以此前点「取消」再关窗时，关窗流程把界面上的值照单全收写回配置，「取消」与「保存」没有区别。
/// 现在取消时按这份快照把设置改回去；动作页的改动（含轮盘扇区分配与子动作）不在快照里，保持即时生效。
/// </para>
/// </summary>
public sealed class GroupSettingsSnapshot
{
    public bool RadialMenuEnabled { get; init; }
    public string? RadialMenuHotkey { get; init; }
    public RadialTriggerButton TriggerButton { get; init; }
    public double RingSize { get; init; }
    public int TimeoutMs { get; init; }
    public bool OuterRing16 { get; init; }
    public bool ThirdRingEnabled { get; init; }
    public bool OuterTextLayout { get; init; }
    public bool HideLabelIfIcon { get; init; }
    public bool ConstrainToScreen { get; init; }
    public bool AutoMovePointer { get; init; }
    public string WheelStyle { get; init; } = string.Empty;
    public double PanelOpacity { get; init; }
    public Radial3DStyle Wheel3DStyle { get; init; }
    public bool HoloParallaxTilt { get; init; }
    public bool GesturesEnabled { get; init; }
    public GestureTriggerButton GestureTrigger { get; init; }
    public int ToleranceDeg { get; init; }
    public double MinMovement { get; init; }

   /// <summary>记下当前取值。</summary>
    public static GroupSettingsSnapshot Capture(AppConfig config)
    {
        var r = config.Radial;
        var g = config.MouseGestures;
        return new GroupSettingsSnapshot
        {
            RadialMenuEnabled = config.RadialMenuEnabled,
            RadialMenuHotkey = config.RadialMenuHotkey,
            TriggerButton = r.TriggerButton,
            RingSize = r.RingSize,
            TimeoutMs = r.TimeoutMs,
            OuterRing16 = r.OuterRing16,
            ThirdRingEnabled = r.ThirdRingEnabled,
            OuterTextLayout = r.OuterTextLayout,
            HideLabelIfIcon = r.HideLabelIfIcon,
            ConstrainToScreen = r.ConstrainToScreen,
            AutoMovePointer = r.AutoMovePointer,
            WheelStyle = r.WheelStyle,
            PanelOpacity = r.PanelOpacity,
            Wheel3DStyle = r.Wheel3DStyle,
            HoloParallaxTilt = r.HoloParallaxTilt,
            GesturesEnabled = g.Enabled,
            GestureTrigger = g.TriggerButton,
            ToleranceDeg = g.ToleranceDeg,
            MinMovement = g.MinMovement
        };
    }

   /// <summary>把取值原样写回配置对象（就地修改，持有该对象的运行时组件随之回到原状）。</summary>
    public void Restore(AppConfig config)
    {
        var r = config.Radial;
        var g = config.MouseGestures;
        config.RadialMenuEnabled = RadialMenuEnabled;
        config.RadialMenuHotkey = RadialMenuHotkey;
        r.TriggerButton = TriggerButton;
        r.RingSize = RingSize;
        r.TimeoutMs = TimeoutMs;
        r.OuterRing16 = OuterRing16;
        r.ThirdRingEnabled = ThirdRingEnabled;
        r.OuterTextLayout = OuterTextLayout;
        r.HideLabelIfIcon = HideLabelIfIcon;
        r.ConstrainToScreen = ConstrainToScreen;
        r.AutoMovePointer = AutoMovePointer;
        r.WheelStyle = WheelStyle;
        r.PanelOpacity = PanelOpacity;
        r.Wheel3DStyle = Wheel3DStyle;
        r.HoloParallaxTilt = HoloParallaxTilt;
        g.Enabled = GesturesEnabled;
        g.TriggerButton = GestureTrigger;
        g.ToleranceDeg = ToleranceDeg;
        g.MinMovement = MinMovement;
    }
}
