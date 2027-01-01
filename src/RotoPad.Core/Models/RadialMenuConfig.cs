using System;
using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>轮盘 3D 立体展示样式（与轮盘配色风格 WheelStyle 正交，可自由组合）。</summary>
public enum Radial3DStyle
{
   /// <summary>方向 A：精密阶梯机械盘（正圆实体厚壁 + 同心圈层 Z 轴阶梯 + 悬浮圆柱子键簇）。</summary>
    MachinedDeck = 0,

   /// <summary>方向 C：实体键帽转盘（外凸 CNC 表圈 + 铣槽键帽 + 半程预压微灯 + 金属托盘方圆键柱；配色与微灯跟随轮盘风格主题派生）。</summary>
    TactileHardware = 1,

   /// <summary>方向 B：微倾透视全息转盘（真 3D 透视悬浮盘 + 法线拔高 + 空中 3D 晶体子翼与光柱）。</summary>
    TiltedHolo = 2,

   /// <summary>经典平面（关闭 3D 立体展示，沿用原 2D 轮盘外观）。</summary>
    Flat = 3
}

/// <summary>触发轮盘菜单的鼠标键（按住该键并立即移动鼠标弹出）。</summary>
public enum RadialTriggerButton
{
   /// <summary>不绑定鼠标键（仅可用热键/面板菜单触发）。</summary>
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
/// 轮盘菜单配置。
/// 采用「内圈 / 外圈 / 扩展圈」三圈结构，每圈默认 8 个位置；位置按角度固定，
/// 索引 0 在正上方，顺时针递增。每位置存储一个动作 Id 链接（存链接不存动作本身，
/// 运行全局动作页中已配置的动作）。
/// </summary>
public class RadialMenuConfig
{
   /// <summary>内圈位置数（固定 8）。</summary>
    public const int InnerCount = 8;

   /// <summary>外圈位置数（8 或开启 16 格时为 16）。</summary>
    public const int OuterCount = 8;

   /// <summary>外圈开启 16 格时的位置数。</summary>
    public const int OuterCount16 = 16;

   /// <summary>扩展圈位置数（固定 8：运行时不可见，按 8 个方向触发，不随外圈16/第三圈改变）。</summary>
    public const int ExtensionCount = 8;

   /// <summary>内侧第三圈默认位置数（与内圈/外圈组成 8+8+8）。</summary>
    public const int ThirdCount = 8;

   /// <summary>勾选外圈16时第三圈位置数（构成内三圈 8+16+24）。</summary>
    public const int ThirdCount24 = 24;

   /// <summary>子动作槽位上限（最多 7 项）。</summary>
    public const int MaxSubActions = 7;

    /// <summary>轮盘尺寸默认值（逻辑直径 DIP）。</summary>
    public const double DefaultRingSize = 480;

    /// <summary>轮盘尺寸下限（逻辑直径 DIP）。</summary>
    public const double MinRingSize = 300;

    /// <summary>轮盘尺寸上限（逻辑直径 DIP）；高分辨率屏幕最多也只能设到 1200。</summary>
    public const double MaxRingSize = 1200;

    /// <summary>超时取消默认值（毫秒）。</summary>
    public const int DefaultTimeoutMs = 20000;

    /// <summary>超时取消上限（毫秒）。</summary>
    public const int MaxTimeoutMs = 100000;

    /// <summary>触发轮盘的鼠标键。None 表示不绑定鼠标键。</summary>
    public RadialTriggerButton TriggerButton { get; set; } = RadialTriggerButton.Right;

   /// <summary>轮盘尺寸（逻辑直径单位，DIP）。默认 480，范围 300–1200；运行时还会按触发点所在屏幕工作区进一步缩小。</summary>
    public double RingSize { get; set; } = DefaultRingSize;

   /// <summary>超时取消：触发后超过该毫秒数仍未选定则自动取消。默认 20000，范围 1–100000。</summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

   /// <summary>把轮盘尺寸钳制到 [MinRingSize, MaxRingSize] 并取整（非法值回退默认 480）。</summary>
    public static double ClampRingSize(double size)
        => !double.IsFinite(size)
            ? DefaultRingSize
            : Math.Clamp(Math.Round(size), MinRingSize, MaxRingSize);

   /// <summary>把超时毫秒数钳制到 [1, MaxTimeoutMs]；≤0 时使用 <paramref name="fallbackMs"/>（默认 20000）。</summary>
    public static int ClampTimeoutMs(int timeoutMs, int fallbackMs = DefaultTimeoutMs)
        => timeoutMs <= 0
            ? Math.Clamp(fallbackMs, 1, MaxTimeoutMs)
            : Math.Min(timeoutMs, MaxTimeoutMs);

   /// <summary>
   /// 轮盘外沿半径相对 RingSize 的比例（含最外不可见扩展圈的 8 方向命中区）。
   /// 与 RadialMenuWindow.SetRings 的半径分配保持一致：
   /// _hubR=0.06s，maxActionR=0.43s，_ringW=(0.43-0.06)s/ringCount，
   /// _extOuterR = _thirdOuterR + _ringW = 0.06s + (ringCount+1)*_ringW。
   /// </summary>
    public static double ExtOuterRadiusFactor(bool thirdRingEnabled)
    {
        int ringCount = thirdRingEnabled ? 3 : 2;
        return 0.06 + (ringCount + 1) * (0.43 - 0.06) / ringCount;
    }

   /// <summary>
   /// 按屏幕工作区（DIP）计算可完整容纳轮盘的最大 RingSize：
   /// 2 × (ExtOuterRadiusFactor × RingSize + marginDip) ≤ min(工作区宽, 工作区高)，
   /// 结果向下取整并钳制到 [MinRingSize, MaxRingSize]。
   /// 例：1920×1080 屏幕工作区 1920×1040 DIP、开启第三圈时约 928（设 940 会略微超出上下边缘被截断）。
   /// </summary>
    public static double ComputeMaxRingSizeForScreen(
        double workAreaWidthDip, double workAreaHeightDip, bool thirdRingEnabled, double marginDip = 6)
    {
        double half = Math.Min(workAreaWidthDip, workAreaHeightDip) / 2.0;
        double factor = ExtOuterRadiusFactor(thirdRingEnabled);
        if (!double.IsFinite(half) || !double.IsFinite(factor) || half <= 0 || factor <= 0)
        {
            return MaxRingSize;
        }

        double fit = (half - marginDip) / factor;
        if (!double.IsFinite(fit) || fit <= 0)
        {
            return MinRingSize;
        }

        return Math.Clamp(Math.Floor(fit), MinRingSize, MaxRingSize);
    }

   /// <summary>
   /// 外圈/第三圈动作数切换（界面「外圈显示更多动作」，默认勾选）：
   /// 配合 <see cref="ThirdRingEnabled"/> 使内三圈为 8+8+8 或 8+16+24
   /// （false：外圈8、第三圈8；true：外圈16、第三圈24）。最外的扩展圈始终固定 8 个方向、不参与变化。
   /// </summary>
    public bool OuterRing16 { get; set; } = true;

   /// <summary>
   /// 内侧增加第三圈（位于外圈与扩展圈之间，默认关闭）。
   /// 关闭：动作层仍为内圈 + 外圈两圈；开启：三圈动作层 8+8+8 或 8+16+24。
   /// 最外的扩展圈始终固定 8 个方向、不显示、不受影响。
   /// </summary>
    public bool ThirdRingEnabled { get; set; }

   /// <summary>动作有图标时隐藏文字标签。默认关。</summary>
    public bool HideLabelIfIcon { get; set; } = false;

   /// <summary>显示限定在屏幕范围内：屏幕边缘触发时把轮盘中心向屏幕中心移动。默认开。</summary>
    public bool ConstrainToScreen { get; set; } = true;

   /// <summary>屏幕边缘触发且限定屏幕内时，自动把鼠标指针移动到轮盘中心。默认开。</summary>
    public bool AutoMovePointer { get; set; } = true;

   // ===== 外观个性化=====
   // 外观由 WheelStyle 主题统一驱动，
   // 透明度收敛为单一的整窗语义。历史遗留的 classic 颜色字段已删除（旧 JSON 中的多余键被反序列化忽略）。

   /// <summary>
   /// 轮盘外观主题 Id：取值见 RadialWheelTheme.All（deepglow / neon / aurora / ember /
   /// frost / paperglow / obsidiannight / grovemist / glacierlight；移除羊皮纸）。
   /// 旧 Id（paper/obsidian/grove/glacier/brushshelf/parchment）由 <c>StyleIdMigration</c> 自动映射；
   /// 默认主题为深海辉光 deepglow，未知/空值回退默认主题。
   /// </summary>
    public string WheelStyle { get; set; } = "deepglow";

   /// <summary>
   /// 弹出轮盘的动作文字布局：true（默认）= 与设置页轮盘预览一致——图标在内侧、
   /// 文字放在扇区外层较宽处并沿扇区切线排列，字号按可用宽度自适应缩小以容纳更多文字且不越界；
   /// false = 旧版：图标居中、文字水平放在图标下方。
   /// </summary>
    public bool OuterTextLayout { get; set; } = true;

   /// <summary>
   /// 轮盘窗口整体透明度（0.4 ~ 1.0）。语义与预览画布统一为整窗透明
   /// （取代原 WindowOpacity 与"扇区底色调制"两个互相叠加的透明度）。
   /// </summary>
    public double PanelOpacity { get; set; } = 0.92;

   /// <summary>
   /// 轮盘展示样式（默认经典平面 2D；可选精密阶梯机械盘 / 实体键帽转盘 / 微倾透视全息转盘）。
   /// 旧配置缺少该字段时反序列化自动取默认值 <see cref="Radial3DStyle.Flat"/>。
   /// </summary>
    public Radial3DStyle Wheel3DStyle { get; set; } = Radial3DStyle.Flat;

   /// <summary>
   /// 方向 B（微倾透视全息转盘）在指针模式下是否启用轻微的鼠标视差微倾（默认开启；关闭则保持固定倾角）。
   /// </summary>
    public bool HoloParallaxTilt { get; set; } = true;

   /// <summary>校验后的有效样式（非法枚举值自动回退默认经典平面 2D）。</summary>
    public Radial3DStyle Effective3DStyle
        => Enum.IsDefined(Wheel3DStyle) ? Wheel3DStyle : Radial3DStyle.Flat;

   // ===== 2D（经典平面）视觉优化选项（旧 config.json 缺字段自动取新默认）=====
   //   注：「跟随鼠标的轻量名称浮签」「子动作扇环贴合展开」已固定为默认行为，不再提供开关
   //   （旧配置里的 FollowCursorHint / CompactSubMenu 字段读取时被忽略）。

   /// <summary>空槽退底与轻量阴影：空槽退为暗一档凹槽底（无独立投影），有动作扇区保持亮色薄板。默认开。</summary>
    public bool CleanEmptySlots { get; set; } = true;

   /// <summary>图标统一底座：有图标的槽位在图标下垫一层主题色淡底圆角底板，收编第三方 exe 图标色差。默认关。</summary>
    public bool UniformIconTile { get; set; } = false;

   /// <summary>
   /// 盘缘外全名胶囊铭牌：悬停动作（含子项）时在可见外圈之外的透明环带显示「图标+完整水平名称」，
   /// 且 16/24 格密圈不再绘制 8.5px 旋转截断小字。默认关（未勾选时走跟随鼠标的轻量名称浮签）。
   /// </summary>
    public bool ShowFullNameHint { get; set; } = false;

   /// <summary>2D 过渡动效：悬停高亮淡入 + 图标微放大、子菜单弹入。默认开（呼出不做淡入，直接全不透明显示）。</summary>
    public bool WheelAnimationsEnabled { get; set; } = true;

   // ===== 3D（机械盘 / 实体键帽 / 全息）视觉优化选项（旧 config.json 缺字段自动取新默认）=====
   //   注：3D / 2D 子菜单展开时的「子簇外扩 + 非父扇区压暗聚焦」、3D「收敛常态微灯（仅悬停发光）」均已固定为默认行为，
   //   不再提供开关（旧配置里的 FocusSubMenu3D / CleanLed3D 字段读取时被忽略）。

   /// <summary>
   /// 3D 空槽浅槽化：机械盘空槽沉到槽底并去斜角高光/裙边/投影；实体键帽空槽画成深色铣槽孔（去键裙与空槽灯珠）；
   /// 全息空棱柱降低高度并弱化描边。关闭恢复旧版满格立体键块。默认开。
   /// </summary>
    public bool CleanEmpty3D { get; set; } = true;

   /// <summary>
   /// 3D 盘下立体全名铭牌与密圈文字精简：悬停动作在轮盘正下方外侧固定弹出立体全名铭牌（不遮扇区），
   /// 同时 16/24 格密圈省略斜排小字让图标居中；关闭（默认，不勾选）回退旧版盘面文字与中心 hub 小框提示。
   /// </summary>
    public bool FullName3DPill { get; set; } = false;

   /// <summary>内圈：位置索引 → 动作 Id（null/空表示未设置）。索引 0..7 顺时针。</summary>
    public Dictionary<int, string?> Inner { get; set; } = new();

   /// <summary>外圈：位置索引 → 动作 Id。</summary>
    public Dictionary<int, string?> Outer { get; set; } = new();

   /// <summary>扩展圈：固定 8 个方向，运行时不可见（默认通用操作/可覆盖），始终不变。</summary>
    public Dictionary<int, string?> Extension { get; set; } = new();

   /// <summary>可选内侧第三圈：位置索引 → 动作 Id（ThirdRingEnabled 时 8 或 24 格）。</summary>
    public Dictionary<int, string?> Third { get; set; } = new();

   /// <summary>
   /// 轮盘动作项的子动作配置：键 = <see cref="SlotKey"/>(圈层, 索引)，值 = 子动作 Id 列表（最多 7 项）。
   /// 鼠标悬停父动作项时以该项为中心展开子项。
   /// </summary>
    public Dictionary<string, List<string>> SubActions { get; set; } = new();

   /// <summary>当前外圈实际位置数（受 OuterRing16 控制：8 / 16）。</summary>
    public int EffectiveOuterCount => OuterRing16 ? OuterCount16 : OuterCount;

   /// <summary>扩展圈实际位置数（固定 8，始终不变）。</summary>
    public int EffectiveExtensionCount => ExtensionCount;

   /// <summary>内侧第三圈实际位置数（未开启返回 0；开启后 8 或 24）。</summary>
    public int EffectiveThirdCount => ThirdRingEnabled ? (OuterRing16 ? ThirdCount24 : ThirdCount) : 0;

   /// <summary>
   /// 当前动作层圈格布局文字（用于界面提示）：未开第三圈显示两层（如 8+8 / 8+16），
   /// 开启第三圈显示三圈（8+8+8 / 8+16+24）。扩展圈固定 8 方向不参与。
   /// </summary>
    public static string DescribeRingLayout(bool outerRing16, bool thirdRingEnabled)
    {
        int outer = outerRing16 ? OuterCount16 : OuterCount;
        if (!thirdRingEnabled)
            return $"{InnerCount}+{outer}";
        int third = outerRing16 ? ThirdCount24 : ThirdCount;
        return $"{InnerCount}+{outer}+{third}";
    }

   /// <summary>按圈层取位置映射。</summary>
    public Dictionary<int, string?> GetRingMap(RadialRing ring) => ring switch
    {
        RadialRing.Inner => Inner,
        RadialRing.Outer => Outer,
        RadialRing.Third => Third,
        RadialRing.Extension => Extension,
        _ => Extension
    };

   /// <summary>槽位子动作字典键（圈层 + 索引）。</summary>
    public static string SlotKey(RadialRing ring, int index) => $"{ring}:{index}";

   /// <summary>读取某槽位已配置的子动作 Id（无则空列表）。</summary>
    public IReadOnlyList<string> GetSubActionIds(RadialRing ring, int index)
    {
        return SubActions.TryGetValue(SlotKey(ring, index), out var ids) && ids is not null
            ? ids
            : Array.Empty<string>();
    }

   /// <summary>
   /// 设置某槽位子动作（自动去空、去重、截断到最多 7 项）；结果为空时移除该键。
   /// 返回实际保存的条数。
   /// </summary>
    public int SetSubActionIds(RadialRing ring, int index, IEnumerable<string?>? ids)
    {
        var list = new List<string>();
        if (ids is not null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in ids)
            {
                if (list.Count >= MaxSubActions) break;
                string? id = raw?.Trim();
                if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                list.Add(id!);
            }
        }

        if (list.Count == 0)
        {
            SubActions.Remove(SlotKey(ring, index));
        }
        else
        {
            SubActions[SlotKey(ring, index)] = list;
        }

        return list.Count;
    }

   /// <summary>清除某槽位子动作配置。</summary>
    public void ClearSubActions(RadialRing ring, int index) => SubActions.Remove(SlotKey(ring, index));

   /// <summary>深拷贝一份配置，供编辑窗口在「工作副本」上修改（保存才写回运行配置，取消即丢弃）。</summary>
    public RadialMenuConfig Clone()
    {
        var copy = new RadialMenuConfig();
        copy.CopyFrom(this);
        return copy;
    }

   /// <summary>把另一份配置的全部字段（含各圈槽位与子动作）深拷贝写入当前实例。</summary>
    public void CopyFrom(RadialMenuConfig other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));

        TriggerButton = other.TriggerButton;
        RingSize = other.RingSize;
        TimeoutMs = other.TimeoutMs;
        OuterRing16 = other.OuterRing16;
        ThirdRingEnabled = other.ThirdRingEnabled;
        HideLabelIfIcon = other.HideLabelIfIcon;
        ConstrainToScreen = other.ConstrainToScreen;
        AutoMovePointer = other.AutoMovePointer;
        WheelStyle = other.WheelStyle;
        OuterTextLayout = other.OuterTextLayout;
        PanelOpacity = other.PanelOpacity;
        Wheel3DStyle = other.Wheel3DStyle;
        HoloParallaxTilt = other.HoloParallaxTilt;
        CleanEmptySlots = other.CleanEmptySlots;
        UniformIconTile = other.UniformIconTile;
        ShowFullNameHint = other.ShowFullNameHint;
        WheelAnimationsEnabled = other.WheelAnimationsEnabled;
        CleanEmpty3D = other.CleanEmpty3D;
        FullName3DPill = other.FullName3DPill;

        Inner = CloneRingMap(other.Inner);
        Outer = CloneRingMap(other.Outer);
        Third = CloneRingMap(other.Third);
        Extension = CloneRingMap(other.Extension);
        SubActions = CloneSubActions(other.SubActions);
    }

    private static Dictionary<int, string?> CloneRingMap(Dictionary<int, string?>? source)
        => source is null ? new Dictionary<int, string?>() : new Dictionary<int, string?>(source);

    private static Dictionary<string, List<string>> CloneSubActions(Dictionary<string, List<string>>? source)
    {
        var copy = new Dictionary<string, List<string>>();
        if (source is null) return copy;
        foreach (var (key, value) in source)
        {
            copy[key] = value is null ? new List<string>() : new List<string>(value);
        }
        return copy;
    }

   /// <summary>
   /// 校验候选子动作 Id 是否与同父槽位的其它子动作槽位重复。
   /// 返回已存在的重复槽位索引（0..Count-1）；无重复或候选为空返回 -1。
   /// 同槽位自身覆盖选择不视为重复。
   /// </summary>
    public static int FindDuplicateSubActionSlot(IReadOnlyList<string?>? slotIds, int targetSlot, string? candidateId)
    {
        if (slotIds is null || string.IsNullOrWhiteSpace(candidateId)) return -1;
        string trimmed = candidateId.Trim();
        for (int i = 0; i < slotIds.Count; i++)
        {
            if (i == targetSlot) continue;
            if (string.Equals(slotIds[i]?.Trim(), trimmed, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }
}

/// <summary>轮盘圈层（内圈 / 外圈 / 扩展圈）。从 App 迁入 Core 供离线测试。</summary>
public enum RadialRing
{
    Inner,
    Outer,
   /// <summary>可选内侧第三圈（位于外圈与扩展圈之间；默认关闭，开启后 8/24 格）。</summary>
    Third,
   /// <summary>最外扩展圈：固定 8 方向、运行时不可见、不参与扩容。</summary>
    Extension
}
