using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using System.Xml.Linq;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 轻量 SVG → WPF 矢量图标加载器（零 NuGet 依赖，符合项目离线铁律）。
/// <para>
/// 借助 WPF 自带的 <see cref="Geometry.Parse"/>（其路径迷你语言与 SVG <c>d</c> 语法兼容）复用 SVG 路径，
/// 并手工解析常见的图标子集：viewBox、path / rect / circle / ellipse / line / polyline / polygon、
/// g 分组、transform（translate / scale / rotate / matrix / skew）、fill / stroke / opacity 及
/// fill-rule、linearGradient / radialGradient。
/// </para>
/// <para>
/// 不支持的复杂特性（滤镜、裁剪、图案、文本、动画、clipPath 等）会被安全忽略，不影响整体渲染。
/// 解析结果按“文件路径 + 修改时间”缓存为 <see cref="DrawingImage"/>，避免面板每次刷新重复解析。
/// </para>
/// </summary>
public static class SvgIconLoader
{
    private static readonly Dictionary<string, ImageSource> _cache = new();

   /// <summary>判断路径是否为 SVG（含 .svgz）。</summary>
    public static bool IsSvgFile(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".svgz", StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>从 SVG 文件加载为可渲染的 ImageSource；失败或不存在返回 null。</summary>
    public static ImageSource? LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            var key = filePath + "|" + File.GetLastWriteTimeUtc(filePath).Ticks;
            lock (_cache)
            {
                if (_cache.TryGetValue(key, out var cached)) return cached;
            }

            var doc = XDocument.Load(filePath);
            var img = BuildFromDocument(doc);
            if (img != null)
            {
                img.Freeze();
                lock (_cache) _cache[key] = img;
            }

            return img;
        }
        catch
        {
            return null;
        }
    }

   /// <summary>从 SVG 字符串直接加载（用于测试或内存图标）。</summary>
    public static ImageSource? LoadFromXml(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var img = BuildFromDocument(doc);
            img?.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }

   // ---- 内部解析 ----

    private static DrawingImage? BuildFromDocument(XDocument doc)
    {
        var svg = doc.Root;
        if (svg == null) return null;

        var viewport = GetViewport(svg);
        var defs = CollectGradients(svg);

        var root = new DrawingGroup();
        var style = new SvgStyle { Fill = "#000000", Stroke = null, StrokeWidth = 1, Opacity = 1, FillOpacity = 1, StrokeOpacity = 1 };
        ApplyAttrs(style, svg);

        ProcessChildren(svg, root, viewport, style, defs);

   // 没有任何可绘制图元（畸形或全透明）时视为无效图标，返回 null 更安全
        if (root.Children.Count == 0) return null;
        return new DrawingImage(root);
    }

    private static void ProcessChildren(XElement parent, DrawingGroup group, Rect viewport, SvgStyle inherited, Dictionary<string, Brush> defs)
    {
        foreach (var el in parent.Elements())
        {
            var local = el.Name.LocalName;
            if (local is "defs" or "title" or "desc" or "metadata" or "style" or "symbol") continue;
            if (local == "svg") { ProcessChildren(el, group, viewport, inherited, defs); continue; }

            var style = inherited.Clone();
            ApplyAttrs(style, el);

            if (local == "g")
            {
                var child = new DrawingGroup();
                ApplyTransform(child, el);
                ProcessChildren(el, child, viewport, style, defs);
                if (child.Children.Count > 0) group.Children.Add(child);
                continue;
            }

            var geo = BuildGeometry(el, local);
            if (geo == null) continue;

            var fill = ParseColor(style.Fill, style.Opacity * style.FillOpacity, defs);
            var stroke = ParseColor(style.Stroke, style.Opacity * style.StrokeOpacity, defs);
            var sw = style.StrokeWidth;

            if (geo is PathGeometry pg)
            {
                var fr = Attr(el, "fill-rule") ?? Attr(el, "clip-rule");
                if (fr != null && fr.IndexOf("even", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    pg.FillRule = FillRule.EvenOdd;
                }
            }

            var drawing = new GeometryDrawing
            {
                Geometry = geo,
                Brush = fill,
                Pen = stroke != null ? new System.Windows.Media.Pen(stroke, sw) : null,
            };
            if (drawing.Brush == null && drawing.Pen == null) continue;

            var wrapped = new DrawingGroup();
            wrapped.Children.Add(drawing);
            ApplyTransform(wrapped, el);
            group.Children.Add(wrapped);
        }
    }

    private static Geometry? BuildGeometry(XElement el, string local)
    {
        try
        {
            switch (local)
            {
                case "path":
                    var d = Attr(el, "d");
                    return string.IsNullOrWhiteSpace(d) ? null : Geometry.Parse(d);

                case "rect":
                    var x = ParseDouble(Attr(el, "x")) ?? 0;
                    var y = ParseDouble(Attr(el, "y")) ?? 0;
                    var w = ParseDouble(Attr(el, "width")) ?? 0;
                    var h = ParseDouble(Attr(el, "height")) ?? 0;
                    var rx = ParseDouble(Attr(el, "rx")) ?? 0;
                    var ry = ParseDouble(Attr(el, "ry")) ?? rx;
                    return new RectangleGeometry(new Rect(x, y, w, h), rx, ry);

                case "circle":
                    var cx = ParseDouble(Attr(el, "cx")) ?? 0;
                    var cy = ParseDouble(Attr(el, "cy")) ?? 0;
                    var r = ParseDouble(Attr(el, "r")) ?? 0;
                    return new EllipseGeometry(new Point(cx, cy), r, r);

                case "ellipse":
                    var ecx = ParseDouble(Attr(el, "cx")) ?? 0;
                    var ecy = ParseDouble(Attr(el, "cy")) ?? 0;
                    var erx = ParseDouble(Attr(el, "rx")) ?? 0;
                    var ery = ParseDouble(Attr(el, "ry")) ?? 0;
                    return new EllipseGeometry(new Point(ecx, ecy), erx, ery);

                case "line":
                    var x1 = ParseDouble(Attr(el, "x1")) ?? 0;
                    var y1 = ParseDouble(Attr(el, "y1")) ?? 0;
                    var x2 = ParseDouble(Attr(el, "x2")) ?? 0;
                    var y2 = ParseDouble(Attr(el, "y2")) ?? 0;
                    return new LineGeometry(new Point(x1, y1), new Point(x2, y2));

                case "polyline":
                case "polygon":
                    var pts = ParsePoints(Attr(el, "points"));
                    if (pts.Count < 2) return null;
                    var sb = new System.Text.StringBuilder("M ");
                    sb.Append(FormatNum(pts[0].X)).Append(' ').Append(FormatNum(pts[0].Y));
                    for (var i = 1; i < pts.Count; i++)
                    {
                        sb.Append(" L ").Append(FormatNum(pts[i].X)).Append(' ').Append(FormatNum(pts[i].Y));
                    }

                    if (local == "polygon") sb.Append(" Z");
                    return Geometry.Parse(sb.ToString());

                default:
                    return null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static Rect GetViewport(XElement svg)
    {
        var vb = Attr(svg, "viewBox");
        if (!string.IsNullOrWhiteSpace(vb))
        {
            var parts = vb.Split(new[] { ',', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4
                && ParseDouble(parts[0]) is { } minX && ParseDouble(parts[1]) is { } minY
                && ParseDouble(parts[2]) is { } w && ParseDouble(parts[3]) is { } h)
            {
                return new Rect(minX, minY, w, h);
            }
        }

        var w2 = ParseDouble(Attr(svg, "width")) ?? 0;
        var h2 = ParseDouble(Attr(svg, "height")) ?? 0;
        if (w2 > 0 && h2 > 0) return new Rect(0, 0, w2, h2);
        return new Rect(0, 0, 300, 150);
    }

    private static Dictionary<string, Brush> CollectGradients(XElement svg)
    {
        var dict = new Dictionary<string, Brush>();
        foreach (var g in svg.Descendants().Where(e => e.Name.LocalName is "linearGradient" or "radialGradient"))
        {
            var id = Attr(g, "id");
            if (id == null) continue;
            var brush = BuildGradient(g);
            if (brush != null) dict[id] = brush;
        }

        return dict;
    }

    private static Brush? BuildGradient(XElement g)
    {
        try
        {
            var units = Attr(g, "gradientUnits");
            var absolute = units != null && units.IndexOf("userSpaceOnUse", StringComparison.OrdinalIgnoreCase) >= 0;

            var stops = new List<GradientStop>();
            foreach (var st in g.Elements().Where(e => e.Name.LocalName == "stop"))
            {
                var off = ParseOffset(Attr(st, "offset"));
                var colStr = Attr(st, "stop-color")
                    ?? ExtractStyle(Attr(st, "style"), "stop-color")
                    ?? "#000000";
                if (ParseColor(colStr, 1, null) is not SolidColorBrush sb) continue;

                var so = Attr(st, "stop-opacity") ?? ExtractStyle(Attr(st, "style"), "stop-opacity");
                if (so != null && ParseDouble(so) is { } sop)
                {
                    sb.Color = Color.FromArgb((byte)(sb.Color.A * sop), sb.Color.R, sb.Color.G, sb.Color.B);
                }

                stops.Add(new GradientStop(sb.Color, off));
            }

            if (stops.Count == 0) return null;
            var gc = new GradientStopCollection(stops);

            if (g.Name.LocalName == "linearGradient")
            {
                var x1 = ParseDouble(Attr(g, "x1")) ?? 0;
                var y1 = ParseDouble(Attr(g, "y1")) ?? 0;
                var x2 = ParseDouble(Attr(g, "x2")) ?? (absolute ? 0 : 1);
                var y2 = ParseDouble(Attr(g, "y2")) ?? 0;
                var brush = new LinearGradientBrush(gc, new Point(x1, y1), new Point(x2, y2));
                brush.MappingMode = absolute ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox;
                return brush;
            }
            else
            {
                var cx = ParseDouble(Attr(g, "cx")) ?? 0.5;
                var cy = ParseDouble(Attr(g, "cy")) ?? 0.5;
                var r = ParseDouble(Attr(g, "r")) ?? 0.5;
                var fx = ParseDouble(Attr(g, "fx")) ?? cx;
                var fy = ParseDouble(Attr(g, "fy")) ?? cy;
                var brush = new RadialGradientBrush(gc)
                {
                    Center = new Point(cx, cy),
                    RadiusX = r,
                    RadiusY = r,
                    GradientOrigin = new Point(fx, fy),
                };
                brush.MappingMode = absolute ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox;
                return brush;
            }
        }
        catch
        {
            return null;
        }
    }

    private static void ApplyTransform(DrawingGroup g, XElement el)
    {
        var t = Attr(el, "transform");
        if (string.IsNullOrWhiteSpace(t)) return;
        var tr = ParseTransform(t);
        if (tr != null) g.Transform = tr;
    }

    private static Transform? ParseTransform(string t)
    {
        try
        {
            var group = new TransformGroup();
            var matches = Regex.Matches(t, @"([a-zA-Z]+)\s*\(([^)]*)\)");
            foreach (Match m in matches)
            {
                var name = m.Groups[1].Value.ToLowerInvariant();
                var args = m.Groups[2].Value
                    .Split(new[] { ',', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture))
                    .ToList();

                switch (name)
                {
                    case "translate":
                        if (args.Count >= 2) group.Children.Add(new TranslateTransform(args[0], args[1]));
                        else if (args.Count == 1) group.Children.Add(new TranslateTransform(args[0], 0));
                        break;
                    case "scale":
                        if (args.Count >= 2) group.Children.Add(new ScaleTransform(args[0], args[1]));
                        else if (args.Count == 1) group.Children.Add(new ScaleTransform(args[0], args[0]));
                        break;
                    case "rotate":
                        if (args.Count >= 3) group.Children.Add(new RotateTransform(args[0], args[1], args[2]));
                        else if (args.Count == 1) group.Children.Add(new RotateTransform(args[0]));
                        break;
                    case "matrix" when args.Count == 6:
                        group.Children.Add(new MatrixTransform(new Matrix(args[0], args[1], args[2], args[3], args[4], args[5])));
                        break;
                    case "skewx" when args.Count == 1:
                        group.Children.Add(new SkewTransform(args[0], 0));
                        break;
                    case "skewy" when args.Count == 1:
                        group.Children.Add(new SkewTransform(0, args[0]));
                        break;
                }
            }

            if (group.Children.Count == 0) return null;
            return group.Children.Count == 1 ? group.Children[0] : group;
        }
        catch
        {
            return null;
        }
    }

    private static Brush? ParseColor(string? s, double opacity, Dictionary<string, Brush>? defs)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s is "none" or "transparent" or "context-stroke" or "context-fill") return null;
        if (s == "currentColor") s = "#000000";

        if (s.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(s, @"url\(#([^)]+)\)");
            if (m.Success && defs != null && defs.TryGetValue(m.Groups[1].Value, out var b)) return b;
            return new SolidColorBrush(Colors.Black); // 渐变未解析时回退黑色，保证可见
        }

        try
        {
            var color = (Color)System.Windows.Media.ColorConverter.ConvertFromString(s)!;
            if (opacity < 1) color = Color.FromArgb((byte)(color.A * opacity), color.R, color.G, color.B);
            return new SolidColorBrush(color);
        }
        catch
        {
            return new SolidColorBrush(Colors.Black);
        }
    }

    private static void ApplyAttrs(SvgStyle style, XElement el)
    {
        var f = Attr(el, "fill"); if (f != null) style.Fill = f;
        var st = Attr(el, "stroke"); if (st != null) style.Stroke = st;
        var sw = Attr(el, "stroke-width"); if (sw != null && ParseDouble(sw) is { } v) style.StrokeWidth = v;
        var op = Attr(el, "opacity"); if (op != null && ParseDouble(op) is { } vo) style.Opacity = vo;
        var fo = Attr(el, "fill-opacity"); if (fo != null && ParseDouble(fo) is { } vfo) style.FillOpacity = vfo;
        var so = Attr(el, "stroke-opacity"); if (so != null && ParseDouble(so) is { } vso) style.StrokeOpacity = vso;
    }

   // ---- 辅助 ----

    private static string? Attr(XElement el, string localName)
    {
        var a = el.Attribute(localName) ?? el.Attributes().FirstOrDefault(x => x.Name.LocalName == localName);
        return a?.Value;
    }

    private static double? ParseDouble(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var cleaned = new string(s.TakeWhile(c => char.IsDigit(c) || c == '.' || c == '-' || c == '+').ToArray());
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double ParseOffset(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        if (s.TrimEnd().EndsWith("%"))
        {
            var num = s.TrimEnd('%').Trim();
            return ParseDouble(num) is { } p ? p / 100 : 0;
        }

        return ParseDouble(s) ?? 0;
    }

    private static string? ExtractStyle(string? style, string prop)
    {
        if (string.IsNullOrWhiteSpace(style)) return null;
        var m = Regex.Match(style, $@"{prop}\s*:\s*([^;]+)");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static List<Point> ParsePoints(string? s)
    {
        var list = new List<Point>();
        if (string.IsNullOrWhiteSpace(s)) return list;
        var nums = s.Split(new[] { ',', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < nums.Length; i += 2)
        {
            if (ParseDouble(nums[i]) is { } x && ParseDouble(nums[i + 1]) is { } y)
            {
                list.Add(new Point(x, y));
            }
        }

        return list;
    }

    private static string FormatNum(double v) => v.ToString(CultureInfo.InvariantCulture);

   /// <summary>可继承的 SVG 样式片段（以原始字符串存储，绘制时再解析，便于继承）。</summary>
    private sealed class SvgStyle
    {
        public string? Fill = "#000000";
        public string? Stroke;
        public double StrokeWidth = 1;
        public double Opacity = 1;
        public double FillOpacity = 1;
        public double StrokeOpacity = 1;

        public SvgStyle Clone() => (SvgStyle)MemberwiseClone();
    }
}
