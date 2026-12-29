using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>触发鼠标手势的按键（按住该键并拖动绘制轨迹）。</summary>
public enum GestureTriggerButton
{
   /// <summary>不绑定按键（仅可用面板「打开鼠标手势」入口，若有）。</summary>
    None = 0,
    Left,
    Right,
    Middle,
   /// <summary>鼠标侧键前进（X1）。</summary>
    X1,
   /// <summary>鼠标侧键后退（X2）。</summary>
    X2
}

/// <summary>
/// 鼠标手势配置：按住触发键并绘制方向轨迹，抬起时按轨迹匹配动作。
/// 手势以 8 向（U/D/L/R + 对角线 UL/UR/DL/DR）序列字符串表示，多笔画用逗号分隔，
/// 例如 "U"（上）、"UR"（右上）、"L,R"（先左后右）。键存动作 Id（不存动作本身）。
/// </summary>
public class MouseGestureConfig
{
   /// <summary>鼠标手势总开关。默认关闭（需用户显式开启），避免误触。</summary>
    public bool Enabled { get; set; }

   /// <summary>触发手势的鼠标键。默认 X1（前进侧键），避免与轮盘默认 Right、面板默认 Middle 冲突。</summary>
    public GestureTriggerButton TriggerButton { get; set; } = GestureTriggerButton.X1;

   /// <summary>方向识别容差（度）。轨迹段与 8 向轴夹角超过此值才切换方向；越小越严格。默认 30。</summary>
    public int ToleranceDeg { get; set; } = 30;

   /// <summary>
   /// 实际生效的方向容差。8 向相邻方向相隔 45°，容差到 45 及以上时任何方向都落在相邻方向的容差内
   /// （先右再右下会被合并成一个“右”），识别结果失去意义，所以钳制到 1–44。
   /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveToleranceDeg => System.Math.Clamp(ToleranceDeg, 1, 44);

   /// <summary>进入手势模式的移动阈值（像素）。按住后移动超过该距离才视为绘图，否则按原键行为（重放）。默认 14。</summary>
    public double MinMovement { get; set; } = 14;

   /// <summary>手势→动作 Id 映射（键为 8 向序列字符串）。值为动作 Id；空表示未绑定。</summary>
    public Dictionary<string, string?> Gestures { get; set; } = new();

   /// <summary>深拷贝一份手势配置，供编辑窗口在「工作副本」上修改（保存才写回运行配置，取消即丢弃）。</summary>
    public MouseGestureConfig Clone()
    {
        var copy = new MouseGestureConfig();
        copy.CopyFrom(this);
        return copy;
    }

   /// <summary>把另一份手势配置（含绑定表）深拷贝写入当前实例。</summary>
    public void CopyFrom(MouseGestureConfig other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));

        Enabled = other.Enabled;
        TriggerButton = other.TriggerButton;
        ToleranceDeg = other.ToleranceDeg;
        MinMovement = other.MinMovement;
        Gestures = other.Gestures is null
            ? new Dictionary<string, string?>()
            : new Dictionary<string, string?>(other.Gestures);
    }

   /// <summary>8 个基础方向（用于设置界面与默认建议）。</summary>
    public static IReadOnlyList<string> BaseDirections { get; } =
        new[] { "U", "D", "L", "R", "UL", "UR", "DL", "DR" };

   /// <summary>常用双笔画组合（用于设置界面快速绑定）。</summary>
    public static IReadOnlyList<string> CommonCombos { get; } =
        new[] { "L,R", "U,D", "U,R", "D,L", "L,U", "R,D" };

   /// <summary>把 8 向序列字符串转为方向 token 列表（逗号分隔）。空串返回空列表。</summary>
    public static IReadOnlyList<string> Tokenize(string gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture))
        {
            return System.Array.Empty<string>();
        }

        var parts = gesture.Split(',');
        var list = new List<string>(parts.Length);
        foreach (var p in parts)
        {
            var t = p.Trim();
            if (t.Length > 0)
            {
                list.Add(t);
            }
        }

        return list;
    }
}
