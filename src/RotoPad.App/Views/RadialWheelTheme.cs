using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RotoPad.Core;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brush = System.Windows.Media.Brush;
using WpfPanel = System.Windows.Controls.Panel;

namespace RotoPad.App.Views;

/// <summary>
/// 轮盘外观主题档案（包含轮盘渲染所需的配色与材质字段）。
/// 「材质-only」：只描述配色、圆角、描边、阴影、装饰与字体，不改变圈层结构与命中检测。
/// </summary>
public sealed class RadialWheelThemeProfile
{
    public string Id { get; set; } = "user-" + Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "自定义主题";
    public bool IsDark { get; set; }

   // ---- 轮盘配色（对应 ArtStylePalette 的 wheel 相关键）----
   /// <summary>有动作扇区的填充色。</summary>
    public string WheelBackground { get; set; } = "#FFFCF5";
   /// <summary>扇区描边 / hub 边框色。</summary>
    public string WheelBorder { get; set; } = "#858373";
   /// <summary>悬停扇区填充色。</summary>
    public string WheelHighlight { get; set; } = "#B54735";
   /// <summary>悬停时扇区上的文字颜色。</summary>
    public string WheelHighlightText { get; set; } = "#FFFFFF";
   /// <summary>扇区文字颜色。</summary>
    public string WheelText { get; set; } = "#252820";
   /// <summary>强调色：指示线、中心提示、无图标徽章、装饰元素。</summary>
    public string Accent { get; set; } = "#B54735";

   // ---- 几何与材质 ----
    public string FontFamily { get; set; } = "Microsoft YaHei UI, Segoe UI";
    public double CornerRadius { get; set; } = 4;
    public double StrokeWidth { get; set; } = 1;
    public double ShadowBlur { get; set; } = 8;
    public double ShadowDepth { get; set; } = 2;
    public double ShadowOpacity { get; set; } = 0.1;
   /// <summary>扇区填充不透明度（0.6~1，冰川冷光用低值营造通透感）。</summary>
    public double WheelOpacity { get; set; } = 0.96;
   /// <summary>外圈装饰：Paper / Orbit / Soft / Glass / Aura（辉光环+亮边+节点） / Halo（辉光环+亮边）。</summary>
    public string Decoration { get; set; } = "Paper";
    public double DecorationStrength { get; set; } = 0.5;
   /// <summary>扇区间隙（按 RingSize=480 的像素值，实际按尺寸缩放）。</summary>
    public double SectorGap { get; set; } = 4;

   // ---- 渐变与辉光（全部可选，留空/0 时渲染结果与旧五风格完全一致）----
   /// <summary>扇区径向渐变的外缘色：非空时整盘按「中心 WheelBackground → 外缘本值」渐变。</summary>
    public string WheelBackgroundEnd { get; set; } = string.Empty;
   /// <summary>
   /// 渐变中段色（可选）。非空时整盘按「中心 → 中段 → 外缘」多段过渡，
   /// 用来还原参考设计里「大片纸心明亮、只在外圈一圈氧化变暗」的层次；
   /// 为空时仍走原来的 0 / 0.45 / 1 三停靠，既有风格渲染结果不变。
   /// </summary>
    public string WheelBackgroundMid { get; set; } = string.Empty;
   /// <summary>中段色所在位置（0~1，默认 0.62）；仅在 <see cref="WheelBackgroundMid"/> 非空时生效。</summary>
    public double WheelBackgroundMidStop { get; set; } = 0.62;
   /// <summary>悬停扇区径向渐变的外缘色（空 = 纯色 WheelHighlight）。</summary>
    public string WheelHighlightEnd { get; set; } = string.Empty;
   /// <summary>辉光色（外圈光环 / 悬停辉光 / hub 辉光共用）；空 = 不发光。</summary>
    public string GlowColor { get; set; } = string.Empty;
   /// <summary>辉光强度 0~1，0 表示无辉光。</summary>
    public double GlowStrength { get; set; }
   /// <summary>
   /// 是否在扇区下方铺一整块实心圆盘（辉光系）。开启后扇区间隙露出的是圆盘本身，
   /// 而不是页面背景，形成参考设计里「一整块玻璃圆盘上刻出分隔线」的观感。
   /// </summary>
    public bool DiscBase { get; set; }

    public RadialWheelThemeProfile Copy() => (RadialWheelThemeProfile)MemberwiseClone();
}

/// <summary>内置轮盘主题目录：四款辉光 + 霜白 + 改名加渐变的经典四款（共 9 款；移除羊皮纸，默认深海辉光；旧 Id 经 <see cref="StyleIdMigration"/> 映射）。</summary>
public static class RadialWheelTheme
{
    private static readonly RadialWheelThemeProfile[] Presets =
    [
   // ---- 辉光系：暗色玻璃圆盘 + 整盘径向渐变 + 外圈辉光环 + 悬停发光；
   //      四款只是换色相，材质语言一致 ----
        new()
        {
            Id = "deepglow", Name = "深海辉光 Deepglow", IsDark = true, CornerRadius = 6,
            ShadowBlur = 18, ShadowDepth = 2, ShadowOpacity = 0.18, WheelOpacity = 0.97,
            Decoration = "Aura", DecorationStrength = 0.9, SectorGap = 3, DiscBase = true,
            WheelBackground = "#1B4058", WheelBackgroundEnd = "#08131E",
            WheelBorder = "#2C6E93", WheelHighlight = "#4FD3F5", WheelHighlightEnd = "#0E6E96",
            WheelHighlightText = "#FFFFFF", WheelText = "#CFE9F7", Accent = "#39C8F2",
            GlowColor = "#2FC4FF", GlowStrength = 0.8
        },
        new()
        {
            Id = "neon", Name = "霓虹赛博 Neon", IsDark = true, CornerRadius = 10,
            ShadowBlur = 20, ShadowDepth = 2, ShadowOpacity = 0.20, WheelOpacity = 0.96,
            Decoration = "Aura", DecorationStrength = 0.85, SectorGap = 3, DiscBase = true,
            WheelBackground = "#2A1440", WheelBackgroundEnd = "#0B0614",
            WheelBorder = "#7A3A9E", WheelHighlight = "#FF5CDD", WheelHighlightEnd = "#8A1F86",
            WheelHighlightText = "#FFFFFF", WheelText = "#EFE2FB", Accent = "#FF4FD8",
            GlowColor = "#FF3DCB", GlowStrength = 0.85
        },
        new()
        {
            Id = "aurora", Name = "极光 Aurora", IsDark = true, CornerRadius = 12,
            ShadowBlur = 22, ShadowDepth = 2, ShadowOpacity = 0.18, WheelOpacity = 0.96,
            Decoration = "Aura", DecorationStrength = 0.8, SectorGap = 3, DiscBase = true,
            WheelBackground = "#123C3A", WheelBackgroundEnd = "#05100F",
            WheelBorder = "#2E6E66", WheelHighlight = "#4CE0B3", WheelHighlightEnd = "#12705A",
            WheelHighlightText = "#04231C", WheelText = "#DAF6EE", Accent = "#45D6B0",
            GlowColor = "#38E0B0", GlowStrength = 0.7
        },
        new()
        {
            Id = "ember", Name = "熔金 Ember", IsDark = true, CornerRadius = 8,
            ShadowBlur = 18, ShadowDepth = 2, ShadowOpacity = 0.18, WheelOpacity = 0.97,
            Decoration = "Aura", DecorationStrength = 0.85, SectorGap = 3, DiscBase = true,
            WheelBackground = "#3E2A12", WheelBackgroundEnd = "#140C04",
            WheelBorder = "#8C6130", WheelHighlight = "#FFBE6C", WheelHighlightEnd = "#B9630F",
            WheelHighlightText = "#2A1503", WheelText = "#FAEAD4", Accent = "#F5A93E",
            GlowColor = "#FFAE4A", GlowStrength = 0.95
        },

   // ---- 霜白 Frost（对照参考设计：整盘近白、边缘泛淡青，细分隔线 + 柔和外晕）----
        new()
        {
            Id = "frost", Name = "霜白 Frost", IsDark = false, CornerRadius = 2,
            ShadowBlur = 12, ShadowDepth = 1, ShadowOpacity = 0.06, WheelOpacity = 1,
            Decoration = "Halo", DecorationStrength = 0.55, SectorGap = 1.5, DiscBase = true,
            WheelBackground = "#FFFFFF", WheelBackgroundEnd = "#D8EDF7",
            WheelBorder = "#D9E9F1", WheelHighlight = "#D1EDF9", WheelHighlightEnd = "#B5DDEF",
            WheelHighlightText = "#1E3945", WheelText = "#35474F", Accent = "#7BB8D2",
            GlowColor = "#AADEF1", GlowStrength = 0.32
        },

   // ---- 经典四款加「一点」渐变并改名，按需求排到列表末尾 ----
   //      paperglow 米白→暖米黄、obsidiannight 深青灰→近黑、grovemist 淡绿→树荫绿、
   //      glacierlight 冰蓝→冷蓝（不透明度同时 0.82→0.88，否则渐变被桌面透掉）----
        new()
        {
            Id = "paperglow", Name = "柔纸微光 Paperglow", CornerRadius = 4,
            ShadowBlur = 8, ShadowDepth = 2, ShadowOpacity = 0.1, WheelOpacity = 0.96,
            Decoration = "Paper", DecorationStrength = 0.5, SectorGap = 4,
            WheelBackground = "#FFFCF5", WheelBackgroundEnd = "#F2E6D0",
            WheelBorder = "#858373", WheelHighlight = "#B54735",
            WheelHighlightText = "#FFFFFF", WheelText = "#252820", Accent = "#B54735"
        },
        new()
        {
            Id = "obsidiannight", Name = "曜石夜幕 Obsidian Night", IsDark = true, CornerRadius = 8,
            ShadowBlur = 14, ShadowDepth = 2, ShadowOpacity = 0.22, WheelOpacity = 0.96,
            Decoration = "Orbit", DecorationStrength = 0.8, SectorGap = 4,
            WheelBackground = "#1E2A31", WheelBackgroundEnd = "#101820",
            WheelBorder = "#456267", WheelHighlight = "#63D9CA",
            WheelHighlightText = "#102421", WheelText = "#E8F0EF", Accent = "#63D9CA"
        },
        new()
        {
            Id = "grovemist", Name = "林间晨雾 Grove Mist", CornerRadius = 18,
            ShadowBlur = 16, ShadowDepth = 2, ShadowOpacity = 0.08, WheelOpacity = 0.96,
            Decoration = "Soft", DecorationStrength = 0.35, SectorGap = 4,
            WheelBackground = "#FAFCF6", WheelBackgroundEnd = "#DDEBCF",
            WheelBorder = "#9DAF91", WheelHighlight = "#54764D",
            WheelHighlightText = "#FFFFFF", WheelText = "#263B2D", Accent = "#54764D"
        },
        new()
        {
            Id = "glacierlight", Name = "冰川冷光 Glacier Light", CornerRadius = 14,
            ShadowBlur = 22, ShadowDepth = 2, ShadowOpacity = 0.15, WheelOpacity = 0.88,
            Decoration = "Glass", DecorationStrength = 0.65, SectorGap = 4,
            WheelBackground = "#EFFAFF", WheelBackgroundEnd = "#CEE9F8",
            WheelBorder = "#97C8DD", WheelHighlight = "#176B8A", WheelHighlightEnd = "#0E4F6B",
            WheelHighlightText = "#FFFFFF", WheelText = "#163745", Accent = "#176B8A"
        }
    ];

   /// <summary>
   /// 当前生效的主题列表（可由 <c>Data/styles.json</c> 覆盖）。
   /// 默认 = 内置目录的副本；<see cref="UseAll"/> 后 = 配置文件内容。
   /// </summary>
    public static IReadOnlyList<RadialWheelThemeProfile> All => _all;

    private static IReadOnlyList<RadialWheelThemeProfile> _all =
        Presets.Select(p => p.Copy()).ToArray();

   /// <summary>编译期内置目录（「一份默认配置」，仅在文件读不到/解析失败时使用）。</summary>
    public static IReadOnlyList<RadialWheelThemeProfile> BuiltIn =>
        Presets.Select(p => p.Copy()).ToArray();

   /// <summary>用外部配置替换生效列表（空列表则保持内置，避免 UI 出现空下拉）。</summary>
    public static void UseAll(IEnumerable<RadialWheelThemeProfile>? styles)
    {
        var list = styles?.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Id)).ToList();
        _all = list is { Count: > 0 } ? list : Presets.Select(p => p.Copy()).ToArray();
    }

   /// <summary>回退到内置目录（配置文件损坏时调用）。</summary>
    public static void ResetToBuiltIn() => _all = Presets.Select(p => p.Copy()).ToArray();

   /// <summary>默认主题 Id = 深海辉光 Deepglow（；原为柔纸微光）。</summary>
    public static string DefaultId => StyleIdMigration.DefaultId;

   /// <summary>
   /// 按 Id 解析主题：旧 Id（paper / obsidian / grove / glacier / brushshelf）先映射到新 Id，
   /// 未知/空值（含历史遗留的 "classic"）回退 <see cref="DefaultId"/>。
   /// ★ 外部配置可能删掉默认款，二级兜底改为「第一款」。
   /// </summary>
    public static RadialWheelThemeProfile Resolve(string? id)
    {
        string key = StyleIdMigration.Normalize(id, DefaultId);

        var found = All.FirstOrDefault(p => string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;

        return All.FirstOrDefault(p => p.Id == DefaultId) ?? All[0];
    }
}

/// <summary>
/// 轮盘扇形几何辅助（支持圆角扇环、圆形与胶囊瓦片几何构建）。
/// 支持圆角扇环（Original）、圆形（Circle）与圆角胶囊（Capsule）三种形状 + 扇区间隙。
/// </summary>
public static class RadialSectorGeometry
{
   /// <summary>
   /// 生成单个扇形几何。shape: "Original"=圆角扇环（cornerRadius&gt;0.8 时圆角，否则标准扇环）、
   /// "Circle"=圆形瓦片、"Capsule"=朝向圆心的圆角矩形瓦片。
   /// gap 为扇区间距（像素，从四条边各收缩 gap/2 的视觉间隙）。
   /// </summary>
    public static Geometry Create(double cx, double cy, double startAngleDeg, double endAngleDeg,
        double innerR, double outerR, string shape, double gap, double cornerRadius)
    {
        double midDeg = (startAngleDeg + endAngleDeg) / 2.0;
        double midRad = midDeg * Math.PI / 180.0;
        double midR = (innerR + outerR) / 2.0;
        double mx = cx + Math.Cos(midRad) * midR;
        double my = cy + Math.Sin(midRad) * midR;
        double sweepDeg = Math.Abs(endAngleDeg - startAngleDeg);
        double halfRad = sweepDeg / 2.0 * Math.PI / 180.0;
        double chord = 2.0 * midR * Math.Sin(halfRad);
        double thickness = Math.Max(12.0, outerR - innerR - gap);
        double width = Math.Max(12.0, chord - gap);

        switch (shape)
        {
            case "Circle":
            {
                double d = Math.Max(12.0, Math.Min(thickness, width) * 0.94);
                return new EllipseGeometry(new Point(mx, my), d / 2.0, d / 2.0);
            }
            case "Capsule":
            {
                double h = Math.Max(16.0, thickness * 0.96);
                double w = Math.Max(16.0, Math.Min(h * 0.82, width * 0.88));
                double r = cornerRadius > 0 ? Math.Min(w / 2.0, cornerRadius + 2.0) : Math.Min(w / 2.0, 10.0);
                var rect = new RectangleGeometry(new Rect(mx - h / 2.0, my - w / 2.0, h, w), r, r)
                {
                    Transform = new RotateTransform(midDeg, mx, my)
                };
                rect.Freeze();
                return rect;
            }
            default:
            {
   // Original：先按 gap 收缩角度（径向间隙），再画圆角扇环
                double s = startAngleDeg, e = endAngleDeg;
                if (gap > 0 && midR > 0)
                {
                    double gapDeg = gap / midR * (180.0 / Math.PI);
                    if (gapDeg < sweepDeg * 0.6)
                    {
                        s += gapDeg / 2.0;
                        e -= gapDeg / 2.0;
                    }
                }
                return CreateRoundedAnnularSector(cx, cy, s, e, innerR, outerR, cornerRadius);
            }
        }
    }

    /// <summary>圆角环形扇区（四角用三次 ArcTo 倒圆，半径自适应收敛）。</summary>
    public static Geometry CreateRoundedAnnularSector(double cx, double cy, double startAngleDeg,
        double endAngleDeg, double innerR, double outerR, double cornerRadius)
    {
        double sweep = endAngleDeg - startAngleDeg;
        if (sweep <= 0) return Geometry.Empty;

        double ringW = outerR - innerR;
        double innerChord = 2.0 * innerR * Math.Sin(sweep / 2.0 * Math.PI / 180.0);
        double maxCr = Math.Max(0.0, Math.Min(ringW / 2.2, innerChord / 2.2));
        double cr = Math.Max(0.0, Math.Min(cornerRadius, maxCr));
        if (cr < 0.8)
            return CreateStandardSector(cx, cy, startAngleDeg, endAngleDeg, innerR, outerR);

        try
        {
            double a0 = startAngleDeg * Math.PI / 180.0;
            double a1 = endAngleDeg * Math.PI / 180.0;
   // 圆角占用的角度余量（外弧/内弧分别按可用半径求 Asin）
            double dOuter = Math.Asin(Math.Min(0.95, cr / Math.Max(1.0, outerR - cr)));
            double dInner = Math.Asin(Math.Min(0.95, cr / Math.Max(1.0, innerR + cr)));

            var p = (double ang, double r) => new Point(cx + Math.Cos(ang) * r, cy + Math.Sin(ang) * r);
            bool isLargeArc = Math.Abs(sweep) > 180.0;
            var cornerSize = new Size(cr, cr);

            var fig = new PathFigure
            {
                StartPoint = p(a0 + dOuter, outerR),
                IsClosed = true,
                IsFilled = true
            };
            fig.Segments.Add(new ArcSegment(p(a1 - dOuter, outerR), new Size(outerR, outerR), 0, isLargeArc, SweepDirection.Clockwise, true));
            fig.Segments.Add(new ArcSegment(p(a1, outerR - cr), cornerSize, 0, false, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(p(a1, innerR + cr), true));
            fig.Segments.Add(new ArcSegment(p(a1 - dInner, innerR), cornerSize, 0, false, SweepDirection.Clockwise, true));
            fig.Segments.Add(new ArcSegment(p(a0 + dInner, innerR), new Size(innerR, innerR), 0, isLargeArc, SweepDirection.Counterclockwise, true));
            fig.Segments.Add(new ArcSegment(p(a0, innerR + cr), cornerSize, 0, false, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(p(a0, outerR - cr), true));
            fig.Segments.Add(new ArcSegment(p(a0 + dOuter, outerR), cornerSize, 0, false, SweepDirection.Clockwise, true));
            return new PathGeometry { Figures = { fig } };
        }
        catch
        {
            return CreateStandardSector(cx, cy, startAngleDeg, endAngleDeg, innerR, outerR);
        }
    }

   /// <summary>标准环形扇区（无圆角，兼容兜底）。</summary>
    public static Geometry CreateStandardSector(double cx, double cy, double startAngleDeg,
        double endAngleDeg, double innerR, double outerR)
    {
        double a0 = startAngleDeg * Math.PI / 180.0;
        double a1 = endAngleDeg * Math.PI / 180.0;
        bool isLargeArc = Math.Abs(endAngleDeg - startAngleDeg) > 180.0;
        var fig = new PathFigure
        {
            StartPoint = new Point(cx + Math.Cos(a0) * outerR, cy + Math.Sin(a0) * outerR),
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment(
            new Point(cx + Math.Cos(a1) * outerR, cy + Math.Sin(a1) * outerR),
            new Size(Math.Max(1.0, outerR), Math.Max(1.0, outerR)), 0, isLargeArc, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(new Point(cx + Math.Cos(a1) * innerR, cy + Math.Sin(a1) * innerR), true));
        fig.Segments.Add(new ArcSegment(
            new Point(cx + Math.Cos(a0) * innerR, cy + Math.Sin(a0) * innerR),
            new Size(Math.Max(1.0, innerR), Math.Max(1.0, innerR)), 0, isLargeArc, SweepDirection.Counterclockwise, true));
        return new PathGeometry { Figures = { fig } };
    }
}

/// <summary>
/// 主题外圈装饰渲染器：
/// Paper=四刻度；Orbit=虚线环+八刻度；Soft=细环+四圆点；Glass=细环+四刻度；Aura=辉光环+贴边亮线+四节点。
/// </summary>
public static class RadialWheelDecorations
{
    public static void Render(Canvas canvas, double cx, double cy, double wheelRadius,
        RadialWheelThemeProfile profile, double strokeScale)
    {
        double strength = profile.DecorationStrength;
        if (strength <= 0) return;

        var ink = HexBrush(profile.Accent, strength * 0.5);
        double r = wheelRadius + 9 * strokeScale;
        string deco = profile.Decoration;

   // 辉光系装饰（外圈光环 + 锐利亮边 [+ 四轨道节点]）自成一套，直接返回
        if (deco is "Aura" or "Halo")
        {
            RenderAura(canvas, cx, cy, wheelRadius, profile, strokeScale, withNodes: deco == "Aura");
            return;
        }

        if (deco is "Orbit" or "Glass" or "Soft")
        {
            var ring = new Ellipse
            {
                Width = r * 2,
                Height = r * 2,
                Stroke = ink,
                StrokeThickness = deco == "Soft" ? 2 * strokeScale : 0.8
            };
            if (deco == "Orbit")
            {
                var dashes = new DoubleCollection { 2, 6 };
                dashes.Freeze();
                ring.StrokeDashArray = dashes;
            }
            Add(ring, cx - r, cy - r);
        }

        int count = deco == "Orbit" ? 8 : 4;
        double stepRad = Math.PI / (deco == "Orbit" ? 4 : 2);
        for (int i = 0; i < count; i++)
        {
            double a = i * stepRad;
            if (deco == "Soft")
            {
                Add(new Ellipse { Width = 4, Height = 4, Fill = ink },
                    cx + Math.Cos(a) * r - 2, cy + Math.Sin(a) * r - 2);
            }
            else
            {
                Add(new Line
                {
                    X1 = cx + Math.Cos(a) * (r - 3),
                    Y1 = cy + Math.Sin(a) * (r - 3),
                    X2 = cx + Math.Cos(a) * (r + 3),
                    Y2 = cy + Math.Sin(a) * (r + 3),
                    Stroke = ink,
                    StrokeThickness = profile.StrokeWidth
                }, 0, 0);
            }
        }

        void Add(Shape shape, double x, double y)
        {
            shape.IsHitTestVisible = false;
            shape.Tag = "Deco_WheelTheme";
            Canvas.SetLeft(shape, x);
            Canvas.SetTop(shape, y);
            WpfPanel.SetZIndex(shape, 0);
            canvas.Children.Add(shape);
        }
    }

   /// <summary>
   /// 辉光装饰：外圈高斯辉光环 + 贴边锐利亮线（Aura 额外加四轨道节点，Halo 只留光环与亮边）。
   /// 全部 IsHitTestVisible=false 且 ZIndex=0（在扇区下层），只露出圆盘外侧的一半，形成发光边缘。
   /// 节点半径刻意压到 RingSize 内（否则被窗口裁掉）。
   /// </summary>
    private static void RenderAura(Canvas canvas, double cx, double cy, double wheelRadius,
        RadialWheelThemeProfile profile, double strokeScale, bool withNodes)
    {
        string glowHex = string.IsNullOrWhiteSpace(profile.GlowColor) ? profile.Accent : profile.GlowColor;
        double strength = Math.Max(0.15, profile.DecorationStrength);

   // 1) 外圈辉光：粗描边 + 高斯模糊（DrawShadowEffect 不适合描边扩散，用 BlurEffect）
        double bloomR = wheelRadius + 8 * strokeScale;
        var bloom = new Ellipse
        {
            Width = bloomR * 2,
            Height = bloomR * 2,
            Stroke = HexBrush(glowHex, 0.28 + 0.34 * strength),
            StrokeThickness = 3.2 * strokeScale,
            Effect = CreateBlur(7 * strokeScale)
        };
        Place(canvas, bloom, cx - bloomR, cy - bloomR);

   // 2) 贴边亮线：参考图里那道清晰的青蓝边
        double rimR = wheelRadius + 2.5 * strokeScale;
        var rim = new Ellipse
        {
            Width = rimR * 2,
            Height = rimR * 2,
            Stroke = HexBrush(glowHex, 0.5 + 0.35 * strength),
            StrokeThickness = Math.Max(0.9, 1.1 * strokeScale)
        };
        Place(canvas, rim, cx - rimR, cy - rimR);

        if (!withNodes) return;

   // 3) 四轨道节点（对角分布，形似参考图外圈的小徽标；只做装饰）
        double nodeR = wheelRadius + 13 * strokeScale;
        double d = Math.Max(5, 7 * strokeScale);
        for (int i = 0; i < 4; i++)
        {
            double a = Math.PI / 4 + i * Math.PI / 2;
            double x = cx + Math.Cos(a) * nodeR;
            double y = cy + Math.Sin(a) * nodeR;
            var dot = new Ellipse
            {
                Width = d,
                Height = d,
                Fill = HexBrush(glowHex, 0.12 + 0.14 * strength),
                Stroke = HexBrush(glowHex, 0.42),
                StrokeThickness = Math.Max(0.8, strokeScale)
            };
            Place(canvas, dot, x - d / 2, y - d / 2);
        }
    }

    private static void Place(Canvas canvas, Shape shape, double x, double y)
    {
        shape.IsHitTestVisible = false;
        shape.Tag = "Deco_WheelTheme";
        Canvas.SetLeft(shape, x);
        Canvas.SetTop(shape, y);
        WpfPanel.SetZIndex(shape, 0);
        canvas.Children.Add(shape);
    }

    private static BlurEffect CreateBlur(double radius)
    {
        var blur = new BlurEffect { Radius = Math.Max(1, radius), KernelType = KernelType.Gaussian };
        blur.Freeze();
        return blur;
    }

   /// <summary>解析 #RRGGBB / #AARRGGBB；失败返回中性灰。</summary>
    public static Color HexColor(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return Color.FromArgb(255, 0x88, 0x88, 0x88);
        }
    }

    public static SolidColorBrush HexBrush(string hex, double opacity = 1)
    {
        try
        {
            var brush = new SolidColorBrush(HexColor(hex)) { Opacity = opacity };
            brush.Freeze();
            return brush;
        }
        catch
        {
            var fallback = new SolidColorBrush(Color.FromArgb(128, 0x88, 0x88, 0x88));
            fallback.Freeze();
            return fallback;
        }
    }

    /// <summary>构建一次并冻结的投影效果。</summary>
    public static DropShadowEffect CreateShadow(Color color, double blur, double depth, double opacity)
    {
        var effect = new DropShadowEffect
        {
            Color = color,
            BlurRadius = blur,
            ShadowDepth = depth,
            Opacity = opacity
        };
        effect.Freeze();
        return effect;
    }
}

/// <summary>
/// 轮盘材质工厂（渐变扇区 / 悬停渐变 / 辉光效果）。
/// 只绘制、不参与命中；返回的画刷/特效全部冻结，可跨 16~24 个扇区共享。
/// </summary>
public static class RadialWheelPaint
{
   /// <summary>
   /// 扇区底色：<see cref="RadialWheelThemeProfile.WheelBackgroundEnd"/> 非空时按
   /// 「中心浅 → 外缘深」的整盘径向渐变（Absolute 映射，坐标与画布一致，多个扇区拼成一个圆盘）；
   /// 否则退回纯色。<paramref name="alpha"/> 由 Brush.Opacity 统一控制（渐变色本身不透明度为 1）。
   /// </summary>
    public static Brush CreateSectorFill(RadialWheelThemeProfile p, double cx, double cy,
        double radius, double alpha)
        => Finish(CreateRadial(p, hover: false, cx, cy, radius), alpha);

   /// <summary>悬停扇区填充：同样的整盘径向渐变，只是换成主题高亮色。</summary>
    public static Brush CreateHoverFill(RadialWheelThemeProfile p, double cx, double cy,
        double radius, double alpha)
        => Finish(CreateRadial(p, hover: true, cx, cy, radius), alpha);

   /// <summary>
   /// 「空槽退底」的空槽凹坑填充（不透明压暗色，直接画在盘底或透明区上）：暗色主题把盘色压暗约 48%（保持色相），
   /// 浅色主题向加深的 WheelBorder 靠拢 55%（呈微灰蓝槽底）——让空槽本身就是真正暗一档的凹坑，
   /// 相邻有动作扇区以亮色 + 抬升投影浮出（避免同色透明叠加或深色渐变外圈压黑后拉不开对比）。
   /// </summary>
    public static Brush CreateRecessedDiscFill(RadialWheelThemeProfile p, double cx, double cy,
        double radius, double alpha)
    {
        Color border = RadialWheelDecorations.HexColor(p.WheelBorder);
        Color target = p.IsDark
            ? Color.FromRgb(0, 0, 0)
            : Color.FromRgb((byte)(border.R * 0.86), (byte)(border.G * 0.86), (byte)(border.B * 0.86));
        double blend = p.IsDark ? 0.48 : 0.55;

        Color Tint(Color c)
        {
            double r = c.R + (target.R - c.R) * blend;
            double g = c.G + (target.G - c.G) * blend;
            double b = c.B + (target.B - c.B) * blend;
            return Color.FromArgb(c.A, (byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(b));
        }
        return Finish(CreateRadial(p, hover: false, cx, cy, radius, Tint), alpha);
    }

   /// <summary>扇区描边：目前恒为纯色（渐变描边在扇环上不好对齐，视觉收益也低）。</summary>
    public static SolidColorBrush CreateBorder(RadialWheelThemeProfile p)
        => RadialWheelDecorations.HexBrush(p.WheelBorder);

   /// <summary>辉光效果；<see cref="RadialWheelThemeProfile.GlowStrength"/> 为 0 或色值空 → null（旧主题原样）。</summary>
    public static DropShadowEffect? CreateGlow(RadialWheelThemeProfile p, double opacityScale = 1.0)
    {
        if (p.GlowStrength <= 0 || string.IsNullOrWhiteSpace(p.GlowColor)) return null;
        var effect = new DropShadowEffect
        {
            Color = RadialWheelDecorations.HexColor(p.GlowColor),
            BlurRadius = Math.Max(8, p.ShadowBlur * 1.6),
            ShadowDepth = 0,   // 辉光必须零偏移，否则看起来像投影
            Opacity = Clamp(p.GlowStrength * opacityScale)
        };
        effect.Freeze();
        return effect;
    }

    private static Brush Finish(Brush brush, double alpha)
    {
   // ★ 必须先设 Opacity 再 Freeze：冻结后的 Freezable 不能再改属性
        brush.Opacity = Clamp(alpha);
        brush.Freeze();
        return brush;
    }

    private static Brush CreateRadial(RadialWheelThemeProfile p, bool hover, double cx, double cy, double radius,
        Func<Color, Color>? tint = null)
    {
        string inner = hover ? p.WheelHighlight : p.WheelBackground;
        string outer = hover ? p.WheelHighlightEnd : p.WheelBackgroundEnd;
   // 中段色只对「盘面底色」生效（悬停块是整块高亮，加中段反而脏）
        string mid = hover ? string.Empty : p.WheelBackgroundMid;
        double midStop = p.WheelBackgroundMidStop;

        if (!string.IsNullOrWhiteSpace(outer) && radius > 1)
        {
            var gradient = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                Center = new Point(cx, cy),
                GradientOrigin = new Point(cx, cy),
                RadiusX = radius,
                RadiusY = radius
            };
            var innerColor = RadialWheelDecorations.HexColor(inner);
            if (tint is not null) innerColor = tint(innerColor);
            gradient.GradientStops.Add(new GradientStop(innerColor, 0.0));

            if (!string.IsNullOrWhiteSpace(mid))
            {
   // 四停靠「中心纯色区 → 中段色 → 外缘色」，
   // 还原参考设计里「大片纸心明亮、只在外圈一圈氧化变暗」的层次
                double stop = Math.Max(0.3, Math.Min(0.85, midStop));
                var midColor = RadialWheelDecorations.HexColor(mid);
                if (tint is not null) midColor = tint(midColor);
                gradient.GradientStops.Add(new GradientStop(innerColor, Math.Min(0.35, stop * 0.5)));
                gradient.GradientStops.Add(new GradientStop(midColor, stop));
                var outerColor = RadialWheelDecorations.HexColor(outer);
                if (tint is not null) outerColor = tint(outerColor);
                gradient.GradientStops.Add(new GradientStop(outerColor, 1.0));
                return gradient;
            }

   // 0.45 处仍保留中心色：hub 附近保持明亮的「内盘」，之外才逐渐压暗
            var outerStopColor = RadialWheelDecorations.HexColor(outer);
            if (tint is not null) outerStopColor = tint(outerStopColor);
            gradient.GradientStops.Add(new GradientStop(innerColor, 0.45));
            gradient.GradientStops.Add(new GradientStop(outerStopColor, 1.0));
            return gradient;
        }
        var solid = RadialWheelDecorations.HexColor(inner);
        if (tint is not null) solid = tint(solid);
        return new SolidColorBrush(solid);
    }

    private static double Clamp(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);
}
