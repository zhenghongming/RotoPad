using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RotoPad.Core;

/// <summary>
/// 外观风格配置文件：一份 <c>Data/styles.json</c> 同时描述「轮盘」与「动作页」两套渲染，
/// 按风格 Id 配对。程序内置的 <c>RadialWheelTheme.Presets</c> / <c>PanelStyles.Presets</c>
/// 只作为「一份默认配置」——文件读不到或解析失败时才用它，并会重新导出文件。
///
/// 文件里的每个字段都可省略：省略表示沿用内置同 Id 风格的值（新增风格则用类型默认值），
/// 所以用户可以只写想改的几项。字段名 camelCase，允许注释与尾逗号。
/// </summary>
public sealed class StyleCatalogDocument
{
   /// <summary>结构版本，便于将来迁移。当前为 1。</summary>
    public int SchemaVersion { get; set; } = StyleCatalog.CurrentSchemaVersion;

   /// <summary>风格列表；顺序即两个下拉框的显示顺序。</summary>
    public List<StyleEntry> Styles { get; set; } = new();
}

/// <summary>一款风格：Id + 名称 + 轮盘段 + 动作页段（两段至少有一段）。</summary>
public sealed class StyleEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

   /// <summary>可选：不写则沿用内置值；新增风格不写则按背景亮度推断。</summary>
    public bool? IsDark { get; set; }

   /// <summary>轮盘渲染参数；为 null 表示这款不覆盖轮盘（沿用内置同 Id 的整套材质）。</summary>
    public WheelStyleDto? Wheel { get; set; }

   /// <summary>动作页调色板；为 null 表示这款不覆盖动作页。</summary>
    public PanelStyleDto? Panel { get; set; }
}

/// <summary>轮盘材质参数（全部可空：null = 沿用内置/默认值）。</summary>
public sealed class WheelStyleDto
{
   // 配色
    public string? WheelBackground { get; set; }
    public string? WheelBackgroundMid { get; set; }
    public double? WheelBackgroundMidStop { get; set; }
    public string? WheelBackgroundEnd { get; set; }
    public string? WheelBorder { get; set; }
    public string? WheelHighlight { get; set; }
    public string? WheelHighlightEnd { get; set; }
    public string? WheelHighlightText { get; set; }
    public string? WheelText { get; set; }
    public string? Accent { get; set; }

   // 几何与材质
    public string? FontFamily { get; set; }
    public double? CornerRadius { get; set; }
    public double? StrokeWidth { get; set; }
    public double? ShadowBlur { get; set; }
    public double? ShadowDepth { get; set; }
    public double? ShadowOpacity { get; set; }
    public double? WheelOpacity { get; set; }
    public string? Decoration { get; set; }
    public double? DecorationStrength { get; set; }
    public double? SectorGap { get; set; }
    public bool? DiscBase { get; set; }

   // 辉光
    public string? GlowColor { get; set; }
    public double? GlowStrength { get; set; }
}

/// <summary>动作页调色板（15 色，全部可空：null = 沿用内置/默认值）。</summary>
public sealed class PanelStyleDto
{
    public string? PanelBackground { get; set; }
    public string? PanelBackgroundEnd { get; set; }
    public string? PanelBorder { get; set; }
    public string? SlotBackground { get; set; }
    public string? SlotBorder { get; set; }
    public string? SlotHoverBackground { get; set; }
    public string? SlotHoverBorder { get; set; }
    public string? Accent { get; set; }
    public string? TextPrimary { get; set; }
    public string? TextSecondary { get; set; }
    public string? TextMuted { get; set; }
    public string? TextFaint { get; set; }
    public string? ToolHoverBackground { get; set; }
    public string? CurrentTabBackground { get; set; }
    public string? TextOnAccent { get; set; }
}

/// <summary>加载结果：区分「文件不存在」「解析失败」「成功」三种情况，调用方据此决定是否导出/回退。</summary>
public sealed class StyleCatalogLoadResult
{
    public bool FileExists { get; init; }
    public bool Success { get; init; }
    public string? Error { get; init; }
    public StyleCatalogDocument? Document { get; init; }
    public int StyleCount { get; init; }
}

/// <summary>风格配置文件的读写与校验（纯 Core，无 WPF 依赖，可离线测试）。</summary>
public static class StyleCatalog
{
    public const int CurrentSchemaVersion = 1;

   /// <summary>对用户友好的 JSON 选项：camelCase、缩进、允许注释与尾逗号、中文不转义。</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

   /// <summary>读取并校验；文件不存在返回 <see cref="StyleCatalogLoadResult.FileExists"/>=false。</summary>
    public static StyleCatalogLoadResult Load(string path)
    {
        if (!File.Exists(path))
        {
            return new StyleCatalogLoadResult { FileExists = false, Error = "文件不存在" };
        }

        try
        {
            string json = File.ReadAllText(path);
            var doc = JsonSerializer.Deserialize<StyleCatalogDocument>(json, JsonOptions);
            if (doc is null)
            {
                return new StyleCatalogLoadResult { FileExists = true, Error = "内容为空" };
            }

            var entries = Normalize(doc);
            if (entries.Count == 0)
            {
                return new StyleCatalogLoadResult
                {
                    FileExists = true,
                    Error = "styles 为空，或所有条目都缺少 id / wheel / panel"
                };
            }

            doc.Styles = entries;
            return new StyleCatalogLoadResult
            {
                FileExists = true,
                Success = true,
                Document = doc,
                StyleCount = entries.Count
            };
        }
        catch (JsonException ex)
        {
            return new StyleCatalogLoadResult { FileExists = true, Error = "JSON 语法错误：" + ex.Message };
        }
        catch (Exception ex)
        {
            return new StyleCatalogLoadResult { FileExists = true, Error = "读取失败：" + ex.Message };
        }
    }

   /// <summary>
   /// 规整条目：丢掉没有 id 的、Id 重复的（保留第一个）、两段都为空的；
   /// 名称缺失时用 Id 顶上。
   /// </summary>
    public static List<StyleEntry> Normalize(StyleCatalogDocument? doc)
    {
        var result = new List<StyleEntry>();
        if (doc?.Styles is null) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in doc.Styles)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) continue;

            string id = entry.Id.Trim();
            if (!seen.Add(id)) continue;
            if (entry.Wheel is null && entry.Panel is null) continue;

            entry.Id = id;
            if (string.IsNullOrWhiteSpace(entry.Name)) entry.Name = id;
            result.Add(entry);
        }
        return result;
    }

   /// <summary>写入文件（先写 .tmp 再替换，避免写一半被读到）。</summary>
    public static void Save(string path, StyleCatalogDocument doc)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(doc, JsonOptions);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

   /// <summary>把损坏的文件改名备份（返回备份路径；失败返回 null），避免下次启动继续命中坏文件。</summary>
    public static string? BackupBroken(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string dir = Path.GetDirectoryName(path) ?? ".";
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            string target = Path.Combine(dir, $"{name}.bad-{DateTime.Now:yyyyMMdd-HHmmss}{ext}");
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch
        {
            return null;
        }
    }
}
