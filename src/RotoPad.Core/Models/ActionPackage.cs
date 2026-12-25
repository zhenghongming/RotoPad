using System.Text.Json.Serialization;

namespace RotoPad.Core.Models;

/// <summary>
/// 单动作分享包（.rpaction）。
/// 将单个动作（含 Simple/Combo/Text 多态）及其图标（嵌入 base64）打包为自包含 JSON，
/// 便于在用户间分享、拖入导入。图标仅在“非内置”时嵌入，内置图标（builtin:）保留前缀不嵌入。
/// </summary>
public class ActionPackage
{
    public const int CurrentVersion = 1;

   /// <summary>包格式版本，便于后续兼容演进。</summary>
    public int Version { get; set; } = CurrentVersion;

   /// <summary>生成器标识（如 "RotoPad"），便于导入时识别来源。</summary>
    public string? Generator { get; set; } = "RotoPad";

   /// <summary>被打包的动作（多态，由 ActionBase 上的 [JsonDerivedType] 注入 $type）。</summary>
    public ActionBase? Action { get; set; }

   /// <summary>
   /// 嵌入的图标字节（base64）。仅当动作图标来自本地文件/Shell 图标时填充；
   /// 内置图标（builtin:）或无需图标时为空。导入时据此把图标写回图标库。
   /// </summary>
    public string? IconData { get; set; }

   /// <summary>嵌入图标的媒体类型（不含点）：png / jpg / svg / ico / bmp / gif / webp。</summary>
    public string? IconMediaType { get; set; }

   /// <summary>
   /// 图标的**原始文件名**。导出时记录 <c>Data/icons</c> 里的文件名，
   /// 导入时优先按同名写回图标库；若图标库已有同名文件则直接复用它（不再生成新文件）。
   /// 老包没有该字段时为 null → 回退到「按内容哈希命名」的旧行为。
   /// </summary>
    public string? IconFileName { get; set; }
}
