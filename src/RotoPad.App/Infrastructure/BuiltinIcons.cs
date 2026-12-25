using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using RectangleGeometry = System.Windows.Media.RectangleGeometry;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 内置彩色矢量图标集。
/// 使用 WPF 原生 Geometry 路径（24×24 视图框，多图层彩色扁平微立体风格）描述常用动作图标，
/// 不依赖任何第三方 SVG 渲染库或外部图标文件，保证离线、零版权风险、跨 DPI 锐利。
///
/// 引用方式：动作 <c>Icon</c> 字段写为 <c>"builtin:&lt;名称&gt;"</c>（如 <c>builtin:json</c>），
/// <see cref="IconLoader"/> 在解析时自动转成彩色矢量 <see cref="DrawingImage"/>。
/// 未知名称回退到 null（面板回退到首字母头像）。
/// </summary>
public static class BuiltinIcons
{
    /// <summary>图标引用前缀。动作 Icon 字段以该前缀开头即表示内置矢量图标。</summary>
    public const string Prefix = "builtin:";

    /// <summary>默认前景色（兼容旧签名）。</summary>
    public static readonly Brush DefaultForeground = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));

    private static readonly Dictionary<string, DrawingImage> _imageCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase)
    {
        // 基础内置名称（保持向后兼容）
        "launch", "open", "run", "play", "text", "file", "clipboard", "web",
        "folder", "settings", "gear", "search", "command", "terminal", "copy",
        "key", "info", "warning", "error", "image", "star", "power", "refresh",
        "mail", "heart", "download", "upload", "trash", "plus", "edit", "home",
        "lock", "eye", "bell",
        // 扩展彩色矢量图标
        "calc", "json", "folder-locate", "text-search", "everything-search",
        "auto-click", "monitor-off", "recycle-empty", "bluetooth", "screenshot",
        "long-screenshot", "headphones", "globe-code", "text-list", "folder-list",
        "qrcode", "calendar", "clock", "calendar-clock", "uppercase",
        "file-copy", "file-move", "file-rename", "folder-plus", "github-hosts"
    };

    static BuiltinIcons()
    {
        if (DefaultForeground.CanFreeze) DefaultForeground.Freeze();
    }

    /// <summary>所有可用内置图标名称（排序后）。</summary>
    public static IReadOnlyList<string> Names
    {
        get
        {
            var list = new List<string>(_names);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
    }

    /// <summary>尝试按名称校验图标是否存在（兼容旧接口）。</summary>
    public static bool TryGetGeometry(string name, out Geometry? geometry)
    {
        if (!string.IsNullOrWhiteSpace(name) && _names.Contains(name.Trim()))
        {
            geometry = Geometry.Parse("M3 3 H21 V21 H3 Z");
            return true;
        }

        geometry = null;
        return false;
    }

    /// <summary>
    /// 生成彩色矢量图标 <see cref="DrawingImage"/>（24×24 视图框）。
    /// 未知名称返回 null。
    /// </summary>
    public static DrawingImage? GetDrawingImage(string name, Brush? foreground = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string key = name.Trim().ToLowerInvariant();
        if (!_names.Contains(key)) return null;

        if (foreground is null && _imageCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var img = BuildColorIcon(key);
        if (foreground is null && img.CanFreeze)
        {
            img.Freeze();
            _imageCache[key] = img;
        }
        return img;
    }

    // ==================== 绘图辅助 ====================

    private static Brush Hex(string hex, double opacity = 1.0)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B));
        if (b.CanFreeze) b.Freeze();
        return b;
    }

    private static Brush Grad(string c1, string c2, Point start, Point end)
    {
        var b = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(c1),
            (Color)ColorConverter.ConvertFromString(c2),
            start, end);
        if (b.CanFreeze) b.Freeze();
        return b;
    }

    private static Pen Stroke(string hex, double thickness = 1.6, double opacity = 1.0)
    {
        var p = new Pen(Hex(hex, opacity), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        if (p.CanFreeze) p.Freeze();
        return p;
    }

    private static void Tile(DrawingGroup g, string bg1, string bg2, string borderHex)
    {
        var rect = new RectangleGeometry(new Rect(1.5, 1.5, 21, 21), 5.2, 5.2);
        g.Children.Add(new GeometryDrawing(Grad(bg1, bg2, new Point(0, 0), new Point(1, 1)), Stroke(borderHex, 0.9, 0.45), rect));
        var gloss = Geometry.Parse("M6.5 2.2 H17.5 A4.5 4.5 0 0 1 21.8 6.7 V9.5 Q12 11.2 2.2 9.5 V6.7 A4.5 4.5 0 0 1 6.5 2.2 Z");
        g.Children.Add(new GeometryDrawing(Hex("#FFFFFF", 0.22), null, gloss));
    }

    private static void Add(DrawingGroup g, string pathData, Brush? fill = null, Pen? pen = null)
    {
        g.Children.Add(new GeometryDrawing(fill, pen, Geometry.Parse(pathData)));
    }

    private static void AddRound(DrawingGroup g, string pathData, string colorHex, double thickness = 1.8, double opacity = 1.0)
    {
        Add(g, pathData, null, Stroke(colorHex, thickness, opacity));
    }

    // ==================== 彩色图标定义 ====================

    private static DrawingImage BuildColorIcon(string name)
    {
        var g = new DrawingGroup();
        Point tl = new(0, 0), br = new(1, 1), tb = new(0, 1);

        switch (name)
        {
            case "launch":
                Tile(g, "#EFF6FF", "#DBEAFE", "#60A5FA");
                Add(g, "M12.5 3.5 H19.5 V10.5", null, Stroke("#2563EB", 2.0));
                Add(g, "M19 4 L10.5 12.5", null, Stroke("#2563EB", 2.0));
                Add(g, "M17.5 13.5 V18.5 A1.5 1.5 0 0 1 16 20 H5.5 A1.5 1.5 0 0 1 4 18.5 V8 A1.5 1.5 0 0 1 5.5 6.5 H10.5", null, Stroke("#1D4ED8", 1.9));
                Add(g, "M14 4 H19.5 V9.5", null, Stroke("#38BDF8", 1.2, 0.7));
                break;

            case "open":
                Tile(g, "#FFFBEB", "#FEF3C7", "#F59E0B");
                Add(g, "M3.5 7.2 A1.5 1.5 0 0 1 5 5.7 H9.5 L11.5 7.8 H19 A1.5 1.5 0 0 1 20.5 9.3 V11 H3.5 Z", Hex("#D97706"));
                Add(g, "M3.5 10.2 H20.8 L19.8 18.5 A1.5 1.5 0 0 1 18.3 19.8 H5.5 A1.5 1.5 0 0 1 4 18.3 Z", Grad("#FBBF24", "#F59E0B", tl, br));
                AddRound(g, "M3.5 10.2 H20.8 L19.8 18.5 A1.5 1.5 0 0 1 18.3 19.8 H5.5 A1.5 1.5 0 0 1 4 18.3 Z", "#B45309", 0.8, 0.4);
                break;

            case "run":
            case "play":
                Tile(g, "#ECFDF5", "#D1FAE5", "#34D399");
                Add(g, "M8 5.8 L18.5 12 L8 18.2 Z", Grad("#10B981", "#059669", tl, br), Stroke("#047857", 0.9, 0.5));
                break;

            case "text":
                Tile(g, "#F0F9FF", "#E0F2FE", "#38BDF8");
                Add(g, "M5.5 3.5 H13.8 L18.5 8.2 V19.5 A1 1 0 0 1 17.5 20.5 H5.5 A1 1 0 0 1 4.5 19.5 V4.5 A1 1 0 0 1 5.5 3.5 Z", Hex("#FFFFFF"), Stroke("#0284C7", 1.3));
                Add(g, "M13.5 3.5 V8.5 H18.5 Z", Hex("#BAE6FD"), Stroke("#0284C7", 1.1));
                AddRound(g, "M8 12.2 H15.2 M8 15.8 H13.5", "#0369A1", 1.6);
                break;

            case "file":
                Tile(g, "#F8FAFC", "#E2E8F0", "#94A3B8");
                Add(g, "M5.5 3.5 H13.8 L18.5 8.2 V19.5 A1 1 0 0 1 17.5 20.5 H5.5 A1 1 0 0 1 4.5 19.5 V4.5 A1 1 0 0 1 5.5 3.5 Z", Hex("#FFFFFF"), Stroke("#475569", 1.35));
                Add(g, "M13.5 3.5 V8.5 H18.5 Z", Hex("#CBD5E1"), Stroke("#475569", 1.1));
                AddRound(g, "M8 12.5 H15.5 M8 16 H15.5", "#64748B", 1.4);
                break;

            case "clipboard":
                Tile(g, "#EEF2FF", "#E0E7FF", "#818CF8");
                Add(g, "M6.5 5.2 H17.5 A1.2 1.2 0 0 1 18.7 6.4 V19.2 A1.2 1.2 0 0 1 17.5 20.4 H6.5 A1.2 1.2 0 0 1 5.3 19.2 V6.4 A1.2 1.2 0 0 1 6.5 5.2 Z", Hex("#FFFFFF"), Stroke("#4F46E5", 1.4));
                Add(g, "M9 3.5 H15 A0.8 0.8 0 0 1 15.8 4.3 V6.3 H8.2 V4.3 A0.8 0.8 0 0 1 9 3.5 Z", Hex("#6366F1"));
                AddRound(g, "M8.5 11 H15.5 M8.5 14.5 H15.5 M8.5 17.6 H12.5", "#4338CA", 1.5);
                break;

            case "web":
                Tile(g, "#E0F2FE", "#BAE6FD", "#0EA5E9");
                Add(g, "M12 3.6 A8.4 8.4 0 1 1 11.99 3.6 Z", Grad("#38BDF8", "#0284C7", tl, br), Stroke("#0369A1", 1.0));
                AddRound(g, "M4.2 12 H19.8 M12 3.8 C8.5 7.2 8.5 16.8 12 20.2 M12 3.8 C15.5 7.2 15.5 16.8 12 20.2", "#FFFFFF", 1.35, 0.92);
                break;

            case "folder":
                Tile(g, "#FFFBEB", "#FEF3C7", "#FBBF24");
                Add(g, "M3.5 7 A1.4 1.4 0 0 1 4.9 5.6 H9.6 L11.6 7.6 H19.2 A1.4 1.4 0 0 1 20.6 9 V17.8 A1.4 1.4 0 0 1 19.2 19.2 H4.9 A1.4 1.4 0 0 1 3.5 17.8 Z", Grad("#FCD34D", "#F59E0B", tb, tl), Stroke("#B45309", 0.9, 0.5));
                AddRound(g, "M4.2 10.2 H20", "#FFFBEB", 1.1, 0.7);
                break;

            case "settings":
            case "gear":
                Tile(g, "#F1F5F9", "#E2E8F0", "#64748B");
                AddRound(g, "M12 3.6 V6 M12 18 V20.4 M3.6 12 H6 M18 12 H20.4 M6.1 6.1 L7.8 7.8 M16.2 16.2 L17.9 17.9 M17.9 6.1 L16.2 7.8 M7.8 16.2 L6.1 17.9", "#475569", 2.1);
                Add(g, "M12 7.5 A4.5 4.5 0 1 1 11.99 7.5 Z", Grad("#64748B", "#334155", tl, br), Stroke("#1E293B", 0.8));
                Add(g, "M12 9.8 A2.2 2.2 0 1 1 11.99 9.8 Z", Hex("#F8FAFC"));
                break;

            case "search":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                Add(g, "M10.8 4.5 A6.3 6.3 0 1 1 10.79 4.5 Z", Hex("#FFFFFF", 0.92), Stroke("#2563EB", 2.1));
                Add(g, "M8.2 8.2 A3.4 3.4 0 0 1 11.8 6.8", null, Stroke("#60A5FA", 1.3, 0.8));
                AddRound(g, "M15.6 15.6 L19.8 19.8", "#EA580C", 2.6);
                break;

            case "command":
                Tile(g, "#EEF2FF", "#E0E7FF", "#6366F1");
                Add(g, "M12 3.6 A8.4 8.4 0 1 1 11.99 3.6 Z", Hex("#EEF2FF"), Stroke("#6366F1", 1.6));
                AddRound(g, "M12 7.2 V15.2 M9.2 10.2 L12 7.2 L14.8 10.2", "#4F46E5", 2.2);
                AddRound(g, "M8.5 17.5 H15.5", "#0EA5E9", 1.9);
                break;

            case "terminal":
                Tile(g, "#1E293B", "#0F172A", "#475569");
                AddRound(g, "M6 9 L10.4 12.8 L6 16.6", "#38BDF8", 2.2);
                AddRound(g, "M12.2 16.5 H17.8", "#34D399", 2.2);
                Add(g, "M4 5.6 H20", null, Stroke("#334155", 1.2));
                Add(g, "M6.2 5 A0.85 0.85 0 1 1 6.19 5 Z", Hex("#F87171"));
                Add(g, "M8.6 5 A0.85 0.85 0 1 1 8.59 5 Z", Hex("#FBBF24"));
                Add(g, "M11 5 A0.85 0.85 0 1 1 10.99 5 Z", Hex("#34D399"));
                break;

            case "copy":
                Tile(g, "#F0F9FF", "#E0F2FE", "#38BDF8");
                Add(g, "M5.2 5.2 H14.5 V15.5 H5.2 Z", Hex("#E0F2FE"), Stroke("#0284C7", 1.4));
                Add(g, "M9.2 8.8 H18.8 V19.2 H9.2 Z", Hex("#FFFFFF"), Stroke("#2563EB", 1.6));
                AddRound(g, "M11.5 13 H16.5 M11.5 16 H15", "#3B82F6", 1.3);
                break;

            case "key":
                Tile(g, "#F5F3FF", "#EDE9FE", "#8B5CF6");
                AddRound(g, "M4 7.5 H20 V16.5 H4 Z M8.5 16.8 L7 20 M15.5 16.8 L17 20", "#6D28D9", 1.8);
                Add(g, "M6.8 11.2 A0.85 0.85 0 1 1 6.79 11.2 Z", Hex("#EC4899"));
                Add(g, "M10.2 11.2 A0.85 0.85 0 1 1 10.19 11.2 Z", Hex("#8B5CF6"));
                Add(g, "M13.6 11.2 A0.85 0.85 0 1 1 13.59 11.2 Z", Hex("#3B82F6"));
                break;

            case "info":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                Add(g, "M12 3.8 A8.2 8.2 0 1 1 11.99 3.8 Z", Grad("#3B82F6", "#1D4ED8", tl, br));
                AddRound(g, "M12 11 V16.2", "#FFFFFF", 2.2);
                Add(g, "M12 7.5 A1.2 1.2 0 1 1 11.99 7.5 Z", Hex("#FFFFFF"));
                break;

            case "warning":
                Tile(g, "#FFFBEB", "#FEF3C7", "#F59E0B");
                Add(g, "M12 4 L20.8 19.2 H3.2 Z", Grad("#FBBF24", "#F59E0B", tl, br), Stroke("#B45309", 1.2));
                AddRound(g, "M12 9.8 V14.2", "#FFFFFF", 2.1);
                Add(g, "M12 16.2 A1.1 1.1 0 1 1 11.99 16.2 Z", Hex("#FFFFFF"));
                break;

            case "error":
                Tile(g, "#FEF2F2", "#FEE2E2", "#F87171");
                Add(g, "M12 3.8 A8.2 8.2 0 1 1 11.99 3.8 Z", Grad("#EF4444", "#DC2626", tl, br));
                AddRound(g, "M8.8 8.8 L15.2 15.2 M15.2 8.8 L8.8 15.2", "#FFFFFF", 2.2);
                break;

            case "image":
                Tile(g, "#FDF2F8", "#FCE7F3", "#F472B6");
                Add(g, "M3.5 5.5 A1 1 0 0 1 4.5 4.5 H19.5 A1 1 0 0 1 20.5 5.5 V18.5 A1 1 0 0 1 19.5 19.5 H4.5 A1 1 0 0 1 3.5 18.5 Z", Hex("#FFFFFF"), Stroke("#DB2777", 1.3));
                Add(g, "M4.2 17.5 L8.8 12.2 L12.5 15.8 L15.5 13 L19.8 17.5 V18.8 H4.2 Z", Grad("#34D399", "#059669", tl, br));
                Add(g, "M15.5 8.2 A1.6 1.6 0 1 1 15.49 8.2 Z", Hex("#F59E0B"));
                break;

            case "star":
                Tile(g, "#FFFBEB", "#FEF3C7", "#FBBF24");
                Add(g, "M12 3.6 L14.5 8.8 L20.2 9.6 L16.1 13.6 L17.1 19.3 L12 16.5 L6.9 19.3 L7.9 13.6 L3.8 9.6 L9.5 8.8 Z", Grad("#FDE047", "#F59E0B", tl, br), Stroke("#D97706", 1.1));
                break;

            case "power":
                Tile(g, "#FEF2F2", "#FEE2E2", "#EF4444");
                AddRound(g, "M12 4.5 V11.5", "#DC2626", 2.2);
                AddRound(g, "M7.4 7.2 A6.8 6.8 0 1 0 16.6 7.2", "#EF4444", 2.2);
                break;

            case "refresh":
                Tile(g, "#ECFEFF", "#CFFAFE", "#06B6D4");
                AddRound(g, "M19 11.5 A7 7 0 1 1 16.2 5.8", "#0891B2", 2.2);
                Add(g, "M16.8 4.2 V9 H12 Z", Hex("#06B6D4"), Stroke("#0E7490", 1.0));
                break;

            case "mail":
                Tile(g, "#EFF6FF", "#DBEAFE", "#60A5FA");
                Add(g, "M3.5 6.2 A1 1 0 0 1 4.5 5.2 H19.5 A1 1 0 0 1 20.5 6.2 V17.8 A1 1 0 0 1 19.5 18.8 H4.5 A1 1 0 0 1 3.5 17.8 Z", Hex("#FFFFFF"), Stroke("#2563EB", 1.4));
                Add(g, "M4.2 6.5 L12 12.5 L19.8 6.5 V18.2 H4.2 Z", Hex("#DBEAFE", 0.7));
                AddRound(g, "M4.2 6.5 L12 12.8 L19.8 6.5", "#1D4ED8", 1.7);
                break;

            case "heart":
                Tile(g, "#FFF1F2", "#FFE4E6", "#FB7185");
                Add(g, "M12 19.5 C12 19.5 4.2 14.3 4.2 9.2 A4.1 4.1 0 0 1 12 7.2 A4.1 4.1 0 0 1 19.8 9.2 C19.8 14.3 12 19.5 12 19.5 Z", Grad("#FB7185", "#E11D48", tl, br), Stroke("#BE123C", 0.9, 0.45));
                break;

            case "download":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                AddRound(g, "M12 4.8 V14.5", "#059669", 2.2);
                Add(g, "M7.8 11.2 L12 15.6 L16.2 11.2 Z", Hex("#10B981"));
                AddRound(g, "M5.5 18.8 H18.5", "#047857", 2.2);
                break;

            case "upload":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                AddRound(g, "M12 15.2 V5.5", "#2563EB", 2.2);
                Add(g, "M7.8 8.8 L12 4.4 L16.2 8.8 Z", Hex("#3B82F6"));
                AddRound(g, "M5.5 18.8 H18.5", "#1D4ED8", 2.2);
                break;

            case "trash":
                Tile(g, "#FEF2F2", "#FEE2E2", "#F87171");
                Add(g, "M6.8 7.5 H17.2 L16.3 19.2 A1 1 0 0 1 15.3 20.1 H8.7 A1 1 0 0 1 7.7 19.2 Z", Hex("#FFFFFF"), Stroke("#DC2626", 1.4));
                AddRound(g, "M4.8 7.4 H19.2 M9.5 7.2 V5 H14.5 V7.2 M10.2 11 V17 M13.8 11 V17", "#EF4444", 1.6);
                break;

            case "plus":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                AddRound(g, "M12 5.5 V18.5 M5.5 12 H18.5", "#059669", 2.6);
                break;

            case "edit":
                Tile(g, "#FFFBEB", "#FEF3C7", "#F59E0B");
                Add(g, "M4.8 19.2 L5.4 15.2 L15.2 5.4 L18.6 8.8 L8.8 18.6 Z", Grad("#FBBF24", "#F59E0B", tl, br), Stroke("#B45309", 1.1));
                Add(g, "M4.8 19.2 L5.4 15.2 L8.8 18.6 Z", Hex("#475569"));
                AddRound(g, "M13.6 7 L17 10.4", "#FFFBEB", 1.4);
                break;

            case "home":
                Tile(g, "#EFF6FF", "#DBEAFE", "#60A5FA");
                Add(g, "M4.5 11.2 H19.5 V19.5 H14.2 V14.5 H9.8 V19.5 H4.5 Z", Hex("#FFFFFF"), Stroke("#2563EB", 1.35));
                Add(g, "M3 11.4 L12 4 L21 11.4", null, Stroke("#EA580C", 2.2));
                break;

            case "lock":
                Tile(g, "#FEF3C7", "#FDE68A", "#D97706");
                AddRound(g, "M8.2 10.2 V7.8 A3.8 3.8 0 0 1 15.8 7.8 V10.2", "#92400E", 2.1);
                Add(g, "M5.5 10 H18.5 A1.2 1.2 0 0 1 19.7 11.2 V19 A1.2 1.2 0 0 1 18.5 20.2 H5.5 A1.2 1.2 0 0 1 4.3 19 V11.2 A1.2 1.2 0 0 1 5.5 10 Z", Grad("#FBBF24", "#D97706", tl, br), Stroke("#92400E", 1.0));
                Add(g, "M12 13.8 A1.2 1.2 0 1 1 11.99 13.8 Z", Hex("#78350F"));
                AddRound(g, "M12 14.8 V17", "#78350F", 1.5);
                break;

            case "eye":
                Tile(g, "#F0F9FF", "#E0F2FE", "#0EA5E9");
                Add(g, "M2.8 12 Q12 5.2 21.2 12 Q12 18.8 2.8 12 Z", Hex("#FFFFFF"), Stroke("#0284C7", 1.7));
                Add(g, "M12 8.8 A3.2 3.2 0 1 1 11.99 8.8 Z", Hex("#0284C7"));
                Add(g, "M12 10.3 A1.4 1.4 0 1 1 11.99 10.3 Z", Hex("#0F172A"));
                Add(g, "M12.8 9.8 A0.6 0.6 0 1 1 12.79 9.8 Z", Hex("#FFFFFF"));
                break;

            case "bell":
                Tile(g, "#FFF7ED", "#FFEDD5", "#FB923C");
                Add(g, "M7 15.5 V11 A5 5 0 0 1 17 11 V15.5 L19 17.8 H5 Z", Grad("#FBBF24", "#EA580C", tl, br), Stroke("#C2410C", 0.9, 0.5));
                AddRound(g, "M10 19.8 A2 2 0 0 0 14 19.8", "#EA580C", 1.9);
                break;

            // ==================== 新增专属彩色矢量图标 ====================

            case "calc":
                Tile(g, "#EEF2FF", "#E0E7FF", "#6366F1");
                Add(g, "M5.5 3.8 H18.5 A1.2 1.2 0 0 1 19.7 5 V19 A1.2 1.2 0 0 1 18.5 20.2 H5.5 A1.2 1.2 0 0 1 4.3 19 V5 A1.2 1.2 0 0 1 5.5 3.8 Z", Hex("#FFFFFF"), Stroke("#4F46E5", 1.3));
                Add(g, "M6.5 5.8 H17.5 V9.2 H6.5 Z", Hex("#C7D2FE"), Stroke("#4F46E5", 0.9));
                Add(g, "M6.5 11.2 H9 V13.7 H6.5 Z", Hex("#38BDF8"));
                Add(g, "M10.7 11.2 H13.2 V13.7 H10.7 Z", Hex("#818CF8"));
                Add(g, "M15 11.2 H17.5 V13.7 H15 Z", Hex("#F59E0B"));
                Add(g, "M6.5 15.5 H9 V18 H6.5 Z", Hex("#818CF8"));
                Add(g, "M10.7 15.5 H13.2 V18 H10.7 Z", Hex("#818CF8"));
                Add(g, "M15 15.5 H17.5 V18 H15 Z", Hex("#10B981"));
                break;

            case "json":
                Tile(g, "#ECFEFF", "#CFFAFE", "#06B6D4");
                Add(g, "M5 3.8 H14.2 L19 8.6 V19.6 A0.8 0.8 0 0 1 18.2 20.4 H5 A0.8 0.8 0 0 1 4.2 19.6 V4.6 A0.8 0.8 0 0 1 5 3.8 Z", Hex("#FFFFFF"), Stroke("#0891B2", 1.2));
                Add(g, "M14 3.8 V8.8 H19 Z", Hex("#A5F3FC"), Stroke("#0891B2", 1.0));
                AddRound(g, "M9.8 11.2 C8.5 11.2 8.5 12.2 8.5 13.2 C8.5 14 7.6 14.5 7.2 14.6 C7.6 14.7 8.5 15.2 8.5 16 C8.5 17 8.5 18 9.8 18", "#0E7490", 1.65);
                AddRound(g, "M14.2 11.2 C15.5 11.2 15.5 12.2 15.5 13.2 C15.5 14 16.4 14.5 16.8 14.6 C16.4 14.7 15.5 15.2 15.5 16 C15.5 17 15.5 18 14.2 18", "#0E7490", 1.65);
                Add(g, "M12 13.6 A1.1 1.1 0 1 1 11.99 13.6 Z", Hex("#F59E0B"));
                break;

            case "folder-locate":
                Tile(g, "#FFFBEB", "#FEF3C7", "#F59E0B");
                Add(g, "M3.5 7.2 A1.4 1.4 0 0 1 4.9 5.8 H9.5 L11.4 7.8 H18.8 A1.4 1.4 0 0 1 20.2 9.2 V17.5 A1.4 1.4 0 0 1 18.8 18.9 H4.9 A1.4 1.4 0 0 1 3.5 17.5 Z", Grad("#FCD34D", "#F59E0B", tb, tl), Stroke("#B45309", 0.9, 0.5));
                Add(g, "M16.5 12.2 A4.7 4.7 0 1 1 16.49 12.2 Z", Grad("#38BDF8", "#0284C7", tl, br), Stroke("#FFFFFF", 1.3));
                AddRound(g, "M16.5 14.6 A2.3 2.3 0 1 1 16.49 14.6 M16.5 13.0 V14.3 M16.5 19.5 V20.8 M12.5 16.9 H13.8 M19.2 16.9 H20.5", "#FFFFFF", 1.3);
                break;

            case "text-search":
                Tile(g, "#F0F9FF", "#E0F2FE", "#0EA5E9");
                Add(g, "M4.5 5 H14.5 A1 1 0 0 1 15.5 6 V18.5 A1 1 0 0 1 14.5 19.5 H4.5 A1 1 0 0 1 3.5 18.5 V6 A1 1 0 0 1 4.5 5 Z", Hex("#FFFFFF"), Stroke("#0284C7", 1.3));
                Add(g, "M4 8.2 H15 V11.6 H4 Z", Hex("#BAE6FD"));
                AddRound(g, "M6.2 9.9 H12.8 M6.2 14 H10.5", "#0369A1", 1.6);
                Add(g, "M15.2 12.2 A4.2 4.2 0 1 1 15.19 12.2 Z", Hex("#FFF7ED", 0.92), Stroke("#EA580C", 1.9));
                AddRound(g, "M18.3 15.3 L20.8 18.5", "#EA580C", 2.4);
                break;

            case "everything-search":
                Tile(g, "#FFF7ED", "#FFEDD5", "#F97316");
                Add(g, "M10.8 4.2 A6.6 6.6 0 1 1 10.79 4.2 Z", Hex("#FFFFFF"), Stroke("#EA580C", 2.2));
                AddRound(g, "M7.2 9.5 H11.2 M7.2 12 H13.6 M9 14.4 H12.2", "#0284C7", 1.5);
                AddRound(g, "M15.8 15.8 L20 20", "#C2410C", 2.7);
                break;

            case "auto-click":
                Tile(g, "#F5F3FF", "#EDE9FE", "#8B5CF6");
                Add(g, "M10.5 5.5 A5 5 0 1 1 10.49 5.5 Z", Hex("#DDD6FE", 0.7), Stroke("#7C3AED", 1.3, 0.8));
                Add(g, "M10.5 7.7 A2.8 2.8 0 1 1 10.49 7.7 Z", Hex("#10B981", 0.28), Stroke("#10B981", 1.3));
                Add(g, "M11.5 9.2 L19.6 13.8 L15.8 15.1 L17.8 18.8 L15.9 19.8 L13.9 16.1 L11.5 18.2 Z", Grad("#6366F1", "#4338CA", tl, br), Stroke("#FFFFFF", 1.0));
                break;

            case "monitor-off":
                Tile(g, "#F1F5F9", "#E2E8F0", "#64748B");
                Add(g, "M4 5.2 H20 A1.2 1.2 0 0 1 21.2 6.4 V15.6 A1.2 1.2 0 0 1 20 16.8 H4 A1.2 1.2 0 0 1 2.8 15.6 V6.4 A1.2 1.2 0 0 1 4 5.2 Z", Grad("#334155", "#1E293B", tl, br), Stroke("#0F172A", 0.9));
                Add(g, "M4.5 6.2 H19.5 V14.5 H4.5 Z", Hex("#0F172A"));
                Add(g, "M9.5 17 H14.5 L15.2 19.8 H8.8 Z", Hex("#64748B"));
                AddRound(g, "M7 20 H17", "#475569", 1.8);
                Add(g, "M12 7.5 A3 3 0 1 1 11.99 7.5 Z", Hex("#EF4444", 0.25));
                AddRound(g, "M12 8.2 V10.4 M10.2 9.4 A2.3 2.3 0 1 0 13.8 9.4", "#F87171", 1.5);
                break;

            case "recycle-empty":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                Add(g, "M6.8 8 H17.2 L16.2 19.2 A1 1 0 0 1 15.2 20 H8.8 A1 1 0 0 1 7.8 19.2 Z", Hex("#FFFFFF"), Stroke("#059669", 1.5));
                AddRound(g, "M5 7.8 H19 M9.6 7.5 V5.2 H14.4 V7.5 M10.2 11 V17 M13.8 11 V17", "#047857", 1.6);
                Add(g, "M18.8 3.5 L19.4 5.2 L21 5.8 L19.4 6.4 L18.8 8 L18.2 6.4 L16.6 5.8 L18.2 5.2 Z", Hex("#0EA5E9"));
                break;

            case "bluetooth":
                Tile(g, "#2563EB", "#1D4ED8", "#1E40AF");
                AddRound(g, "M8.5 8 L15.5 15.2 L12 19 V5 L15.5 8.8 L8.5 16", "#FFFFFF", 2.0);
                break;

            case "screenshot":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                AddRound(g, "M4.5 8.5 V5.5 A1 1 0 0 1 5.5 4.5 H8.5 M15.5 4.5 H18.5 A1 1 0 0 1 19.5 5.5 V8.5 M19.5 15.5 V18.5 A1 1 0 0 1 18.5 19.5 H15.5 M8.5 19.5 H5.5 A1 1 0 0 1 4.5 18.5 V15.5", "#059669", 2.0);
                Add(g, "M7 8.8 H9.2 L10.2 7.4 H13.8 L14.8 8.8 H17 A1 1 0 0 1 18 9.8 V15.5 A1 1 0 0 1 17 16.5 H7 A1 1 0 0 1 6 15.5 V9.8 A1 1 0 0 1 7 8.8 Z", Hex("#FFFFFF"), Stroke("#047857", 1.25));
                Add(g, "M12 10.6 A2.4 2.4 0 1 1 11.99 10.6 Z", Grad("#38BDF8", "#0284C7", tl, br));
                Add(g, "M16.2 10.2 A0.8 0.8 0 1 1 16.19 10.2 Z", Hex("#F59E0B"));
                break;

            case "long-screenshot":
                Tile(g, "#ECFEFF", "#CFFAFE", "#06B6D4");
                Add(g, "M5.5 3.8 H16.5 A1 1 0 0 1 17.5 4.8 V10.5 H5.5 Z", Hex("#FFFFFF"), Stroke("#0891B2", 1.3));
                Add(g, "M5.5 13.5 H17.5 V19.2 A1 1 0 0 1 16.5 20.2 H5.5 Z", Hex("#FFFFFF"), Stroke("#0891B2", 1.3));
                Add(g, "M7.5 6.5 H15.5 M7.5 16.5 H14", null, Stroke("#38BDF8", 1.4));
                Add(g, "M18.2 10.2 A4 4 0 1 1 18.19 10.2 Z", Grad("#F59E0B", "#EA580C", tl, br), Stroke("#FFFFFF", 1.1));
                AddRound(g, "M18.2 12.3 V15.7 M16.7 14.3 L18.2 15.8 L19.7 14.3", "#FFFFFF", 1.5);
                break;

            case "headphones":
                Tile(g, "#F1F5F9", "#E2E8F0", "#64748B");
                AddRound(g, "M5.5 13.5 V11.5 A6.5 6.5 0 0 1 18.5 11.5 V13.5", "#334155", 2.3);
                Add(g, "M4 12.8 A1.2 1.2 0 0 1 5.2 11.6 H6.2 A1.2 1.2 0 0 1 7.4 12.8 V17.8 A1.2 1.2 0 0 1 6.2 19 H5.2 A1.2 1.2 0 0 1 4 17.8 Z", Grad("#F59E0B", "#D97706", tl, br), Stroke("#92400E", 0.9));
                Add(g, "M16.6 12.8 A1.2 1.2 0 0 1 17.8 11.6 H18.8 A1.2 1.2 0 0 1 20 12.8 V17.8 A1.2 1.2 0 0 1 18.8 19 H17.8 A1.2 1.2 0 0 1 16.6 17.8 Z", Grad("#F59E0B", "#D97706", tl, br), Stroke("#92400E", 0.9));
                Add(g, "M12 12.2 A1.6 1.6 0 1 1 11.99 12.2 Z", Hex("#0EA5E9"));
                AddRound(g, "M9.6 13.8 Q12 15.6 14.4 13.8", "#0284C7", 1.4);
                break;

            case "globe-code":
                Tile(g, "#E0F2FE", "#BAE6FD", "#0284C7");
                Add(g, "M11 4.2 A6.8 6.8 0 1 1 10.99 4.2 Z", Grad("#38BDF8", "#0284C7", tl, br), Stroke("#0369A1", 0.9));
                AddRound(g, "M4.6 11 H17.4 M11 4.4 C8 7.4 8 14.6 11 17.6 M11 4.4 C14 7.4 14 14.6 11 17.6", "#FFFFFF", 1.15, 0.9);
                Add(g, "M12.5 12.5 H20.5 A1 1 0 0 1 21.5 13.5 V19.5 A1 1 0 0 1 20.5 20.5 H12.5 A1 1 0 0 1 11.5 19.5 V13.5 A1 1 0 0 1 12.5 12.5 Z", Hex("#0F172A"), Stroke("#34D399", 1.0));
                AddRound(g, "M13.5 15 L15.3 16.5 L13.5 18 M16.5 18 H19", "#34D399", 1.35);
                break;

            case "text-list":
                Tile(g, "#FFF7ED", "#FFEDD5", "#F97316");
                Add(g, "M4.5 5.2 H19.5 A1 1 0 0 1 20.5 6.2 V17.8 A1 1 0 0 1 19.5 18.8 H4.5 A1 1 0 0 1 3.5 17.8 V6.2 A1 1 0 0 1 4.5 5.2 Z", Hex("#FFFFFF"), Stroke("#EA580C", 1.3));
                Add(g, "M6.4 8.4 A1 1 0 1 1 6.39 8.4 Z", Hex("#F97316"));
                Add(g, "M6.4 12 A1 1 0 1 1 6.39 12 Z", Hex("#0EA5E9"));
                Add(g, "M6.4 15.6 A1 1 0 1 1 6.39 15.6 Z", Hex("#10B981"));
                AddRound(g, "M9.2 8.4 H17.6 M9.2 12 H17.6 M9.2 15.6 H15", "#475569", 1.7);
                break;

            case "folder-list":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                Add(g, "M4.2 6.8 A1 1 0 0 1 5.2 5.8 H9.8 L11.4 7.5 H18.8 A1 1 0 0 1 19.8 8.5 V9.5 H4.2 Z", Hex("#93C5FD"), Stroke("#2563EB", 1.1));
                Add(g, "M3.8 9.2 H20.2 L19.4 18.2 A1.2 1.2 0 0 1 18.2 19.2 H5.8 A1.2 1.2 0 0 1 4.6 18.2 Z", Grad("#60A5FA", "#2563EB", tl, br), Stroke("#1D4ED8", 0.9, 0.5));
                AddRound(g, "M7.5 13 H16.5 M7.5 15.8 H13.8", "#FFFFFF", 1.6);
                break;

            case "qrcode":
                Tile(g, "#EEF2FF", "#E0E7FF", "#6366F1");
                Add(g, "M4.5 4.5 H10 V10 H4.5 Z", Hex("#FFFFFF"), Stroke("#4F46E5", 1.6));
                Add(g, "M6.5 6.5 H8 V8 H6.5 Z", Hex("#4F46E5"));
                Add(g, "M14 4.5 H19.5 V10 H14 Z", Hex("#FFFFFF"), Stroke("#4F46E5", 1.6));
                Add(g, "M16 6.5 H17.5 V8 H16 Z", Hex("#4F46E5"));
                Add(g, "M4.5 14 H10 V19.5 H4.5 Z", Hex("#FFFFFF"), Stroke("#4F46E5", 1.6));
                Add(g, "M6.5 16 H8 V17.5 H6.5 Z", Hex("#4F46E5"));
                Add(g, "M14 14 H16.2 V16.2 H14 Z M17.5 14 H19.5 V16.2 H17.5 Z M14 17.5 H16.2 V19.5 H14 Z M17.5 17.5 H19.5 V19.5 H17.5 Z", Hex("#0EA5E9"));
                break;

            case "calendar":
                Tile(g, "#FFF1F2", "#FFE4E6", "#FB7185");
                Add(g, "M4.2 6.2 A1.2 1.2 0 0 1 5.4 5 H18.6 A1.2 1.2 0 0 1 19.8 6.2 V18.6 A1.2 1.2 0 0 1 18.6 19.8 H5.4 A1.2 1.2 0 0 1 4.2 18.6 Z", Hex("#FFFFFF"), Stroke("#E11D48", 1.3));
                Add(g, "M4.2 6.2 A1.2 1.2 0 0 1 5.4 5 H18.6 A1.2 1.2 0 0 1 19.8 6.2 V9.2 H4.2 Z", Hex("#F43F5E"));
                AddRound(g, "M8.2 3.6 V6.6 M15.8 3.6 V6.6", "#9F1239", 1.8);
                Add(g, "M7 11.5 H9.2 V13.5 H7 Z M10.9 11.5 H13.1 V13.5 H10.9 Z M14.8 11.5 H17 V13.5 H14.8 Z M7 15.2 H9.2 V17.2 H7 Z M10.9 15.2 H13.1 V17.2 H10.9 Z", Hex("#FB7185"));
                break;

            case "clock":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                Add(g, "M12 3.8 A8.2 8.2 0 1 1 11.99 3.8 Z", Hex("#FFFFFF"), Stroke("#2563EB", 1.8));
                AddRound(g, "M12 7.2 V12.2 L15.4 14.2", "#EA580C", 2.0);
                Add(g, "M12 11.2 A1 1 0 1 1 11.99 11.2 Z", Hex("#1D4ED8"));
                break;

            case "calendar-clock":
                Tile(g, "#F0F9FF", "#E0F2FE", "#0EA5E9");
                Add(g, "M4 6 A1.1 1.1 0 0 1 5.1 4.9 H16.9 A1.1 1.1 0 0 1 18 6 V17 A1.1 1.1 0 0 1 16.9 18.1 H5.1 A1.1 1.1 0 0 1 4 17 Z", Hex("#FFFFFF"), Stroke("#0284C7", 1.3));
                Add(g, "M4 6 A1.1 1.1 0 0 1 5.1 4.9 H16.9 A1.1 1.1 0 0 1 18 6 V8.6 H4 Z", Hex("#0EA5E9"));
                AddRound(g, "M7.6 3.6 V6.2 M14.4 3.6 V6.2", "#0369A1", 1.6);
                Add(g, "M16.2 12.2 A4.6 4.6 0 1 1 16.19 12.2 Z", Hex("#FFFFFF"), Stroke("#EA580C", 1.6));
                AddRound(g, "M16.2 14.3 V16.9 L18 17.8", "#EA580C", 1.5);
                break;

            case "uppercase":
                Tile(g, "#F5F3FF", "#EDE9FE", "#8B5CF6");
                AddRound(g, "M5.5 17.5 L9.5 6.8 L13.5 17.5 M7 14 H12", "#6D28D9", 2.1);
                AddRound(g, "M17.8 17.5 V8.2 M15.4 10.6 L17.8 8 L20.2 10.6", "#EC4899", 2.0);
                break;

            case "file-copy":
                Tile(g, "#EFF6FF", "#DBEAFE", "#3B82F6");
                Add(g, "M5 4.5 H12.5 L15.5 7.5 V16.5 H5 Z", Hex("#DBEAFE"), Stroke("#2563EB", 1.3));
                Add(g, "M9 7.8 H16 L19 10.8 V19.5 H9 Z", Hex("#FFFFFF"), Stroke("#1D4ED8", 1.5));
                AddRound(g, "M11.2 13.8 H16.8 M11.2 16.5 H15.2", "#3B82F6", 1.3);
                break;

            case "file-move":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                Add(g, "M4 7.5 A1.2 1.2 0 0 1 5.2 6.3 H9.8 L11.4 8 H18.8 A1.2 1.2 0 0 1 20 9.2 V17.2 A1.2 1.2 0 0 1 18.8 18.4 H5.2 A1.2 1.2 0 0 1 4 17.2 Z", Grad("#34D399", "#059669", tl, br), Stroke("#047857", 0.9, 0.5));
                AddRound(g, "M8.5 13.2 H15.5 M13 10.7 L15.6 13.2 L13 15.7", "#FFFFFF", 1.9);
                break;

            case "file-rename":
                Tile(g, "#FFF7ED", "#FFEDD5", "#F97316");
                Add(g, "M4.5 5.5 A1 1 0 0 1 5.5 4.5 H19.5 A1 1 0 0 1 20.5 5.5 V16.5 A1 1 0 0 1 19.5 17.5 H5.5 A1 1 0 0 1 4.5 16.5 Z", Hex("#FFFFFF"), Stroke("#EA580C", 1.4));
                AddRound(g, "M8 9.5 H14", "#64748B", 1.5);
                AddRound(g, "M15.5 7.2 V14.8", "#EA580C", 2.0);
                AddRound(g, "M8 19.8 H16", "#F97316", 1.8);
                break;

            case "folder-plus":
                Tile(g, "#ECFDF5", "#D1FAE5", "#10B981");
                Add(g, "M3.8 7.2 A1.3 1.3 0 0 1 5.1 5.9 H9.6 L11.5 7.8 H18.8 A1.3 1.3 0 0 1 20.1 9.1 V17.5 A1.3 1.3 0 0 1 18.8 18.8 H5.1 A1.3 1.3 0 0 1 3.8 17.5 Z", Grad("#FCD34D", "#F59E0B", tb, tl), Stroke("#B45309", 0.9, 0.5));
                Add(g, "M15.8 11.8 A4 4 0 1 1 15.79 11.8 Z", Hex("#10B981"), Stroke("#FFFFFF", 1.1));
                AddRound(g, "M15.8 13.8 V17.4 M14 15.6 H17.6", "#FFFFFF", 1.7);
                break;

            case "github-hosts":
                Tile(g, "#334155", "#0F172A", "#64748B");
                Add(g, "M6.6 9.8 L6 5 L10.2 6.8 Z", Hex("#F8FAFC"));
                Add(g, "M17.4 9.8 L18 5 L13.8 6.8 Z", Hex("#F8FAFC"));
                Add(g, "M12 6.4 C15.9 6.4 17.8 8.3 17.8 11 C17.8 13.9 15.3 16 12 16 C8.7 16 6.2 13.9 6.2 11 C6.2 8.3 8.1 6.4 12 6.4 Z", Grad("#FFFFFF", "#E2E8F0", tl, br), Stroke("#94A3B8", 0.8, 0.6));
                Add(g, "M9.7 11.1 A1 1 0 1 1 9.69 11.1 Z", Hex("#0F172A"));
                Add(g, "M14.3 11.1 A1 1 0 1 1 14.29 11.1 Z", Hex("#0F172A"));
                AddRound(g, "M11.2 13.4 Q12 14.1 12.8 13.4", "#64748B", 1.0);
                AddRound(g, "M7.2 18.6 H16.8 M14.8 16.6 L16.8 18.6 L14.8 20.6", "#38BDF8", 1.7);
                break;

            default:
                Add(g, "M4 4 H20 V20 H4 Z", null, Stroke("#3B82F6", 1.8));
                break;
        }

        return new DrawingImage(g);
    }
}
