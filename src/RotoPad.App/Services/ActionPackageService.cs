using System;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.App.Services;

/// <summary>
/// 单动作分享包（.rpaction）导入/导出服务。
/// 导出：把动作序列化为自包含 JSON，并把“非内置”图标嵌入为 base64；内置图标（builtin:）保留前缀不嵌入。
/// 导入：解析 JSON 还原动作，把嵌入图标写回图标库（按**原文件名**落盘，同名则直接复用），
/// 重置 Id/Position 避免冲突后融入目标页。
/// 图标读写依赖 App 层 Infrastructure（IconLoader/IconStore/AppDataLocations），故置于 App 而非 Core。
/// </summary>
public static class ActionPackageService
{
    private static readonly string[] KnownImageExt =
        { "png", "jpg", "jpeg", "ico", "bmp", "gif", "webp" };

    /// <summary>把单个动作导出为 .rpaction 文件（自包含，含嵌入图标）。</summary>
    public static void ExportToFile(ActionBase action, string filePath)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        var pkg = new ActionPackage { Action = action, Generator = "RotoPad" };

        if (IconLoader.TryReadIconBytes(action.Icon, out var bytes, out var media))
        {
            pkg.IconData = Convert.ToBase64String(bytes);
            pkg.IconMediaType = media;
   // 记下原始文件名，导入端据此「按同名复用」，不再每次生成哈希文件名
            pkg.IconFileName = ResolveIconFileName(action.Icon);
        }

        JsonFileStore.Save(filePath, pkg);
    }

   /// <summary>从动作的图标引用里取原始文件名（内置图标返回 null）。</summary>
    private static string? ResolveIconFileName(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)
            || icon.StartsWith(BuiltinIcons.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var name = Path.GetFileName(icon.Replace('\\', '/'));
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

   /// <summary>
   /// 拖出导出：把动作序列化为一个临时、自包含的 .rpaction 文件，供 WPF 拖放
   /// 以 FileDrop 形式投递给桌面/资源管理器（落点即该文件副本）。文件落在 exe 目录内的
   /// <c>Data/temp_export/</c>，遵循便携配置“不外写 exe 目录之外”的约定；残留由
   /// <see cref="CleanupDragExportTemp"/> 在下次启动时清理。
   /// 返回生成的临时文件路径；失败返回 null（调用方应回退到原手动排序拖拽，不影响体验）。
   /// </summary>
    public static string? PrepareDragExportFile(ActionBase action)
    {
        if (action is null)
        {
            return null;
        }

        try
        {
            var dir = Path.Combine(AppDataLocations.DataDir, "temp_export");
            Directory.CreateDirectory(dir);

            var safe = SanitizeFileName(action.Name);
            var path = Path.Combine(dir, $"{safe}_{Guid.NewGuid():N}.rpaction");

            ExportToFile(action, path);
            return path;
        }
        catch (Exception ex)
        {
            Logger.Warn($"准备拖出导出文件失败：{ex.Message}");
            return null;
        }
    }

   /// <summary>
   /// 清理上一次运行遗留的临时拖出导出文件。在启动期、目录就绪后调用。
   /// 导出文件为瞬时产物，删除整体 temp_export 目录安全（不影响任何持久数据）。
   /// </summary>
    public static void CleanupDragExportTemp()
    {
        try
        {
            var dir = Path.Combine(AppDataLocations.DataDir, "temp_export");
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
   // 清理失败不阻断启动（下次再试）
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder();
        foreach (var c in name ?? string.Empty)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }

        var s = sb.ToString().Trim();
        return string.IsNullOrEmpty(s) ? "动作" : s;
    }

   /// <summary>
   /// 从 .rpaction 文件导入单个动作。失败或文件无效返回 null。
   /// 导入后动作 Id 重置为新值、Position 置空（由调用方放入空闲槽位）；嵌入图标写回图标库。
   /// 图标按**原文件名**落盘；图标库里已有同名文件时直接复用（<see cref="ActionImportResult.IconReused"/>）。
   /// </summary>
    public static ActionImportResult? ImportFromFile(string filePath) => ImportFromFile(filePath, out _);

    /// <summary>带失败原因的单动作导入入口；卡片/批量导入只依赖返回 null 是否失败。</summary>
    public static ActionImportResult? ImportFromFile(string filePath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = "文件不存在";
            return null;
        }

        ActionPackage? pkg;
        try
        {
            pkg = JsonFileStore.Load<ActionPackage>(filePath);
        }
        catch (Exception ex)
        {
            error = "不是有效的 RotoPad 动作包：" + ex.Message;
            return null;
        }

        if (pkg?.Action is null)
        {
            error = "动作包为空或缺少 Action";
            return null;
        }

        if (pkg.Version < 1 || pkg.Version > ActionPackage.CurrentVersion)
        {
            error = $"不支持的动作包版本 {pkg.Version}（当前支持 {ActionPackage.CurrentVersion}）";
            return null;
        }

        if (pkg.Action is not (SimpleAction or ComboAction or TextAction))
        {
            error = "动作包包含未知的动作类型";
            return null;
        }

        var action = pkg.Action;
        bool iconReused = false;
        string? iconFileName = null;

   // 1) 嵌入图标优先：写回图标库并改引用为相对路径。
        if (!string.IsNullOrEmpty(pkg.IconData))
        {
            try
            {
                var bytes = Convert.FromBase64String(pkg.IconData);
                var ext = NormalizeExt(pkg.IconMediaType);
                var (stored, reused) = StoreOrReuseIconBytes(bytes, ext, pkg.IconFileName);
                if (stored is not null)
                {
                    action.Icon = stored;
                    iconReused = reused;
                    iconFileName = Path.GetFileName(stored);
                }
            }
            catch
            {
   // 图标还原失败：保留原引用（可能损坏，但不影响动作逻辑导入）。
            }
        }
        else if (!string.IsNullOrWhiteSpace(action.Icon)
                 && !action.Icon.StartsWith(BuiltinIcons.Prefix, StringComparison.OrdinalIgnoreCase))
        {
   // 2) 无嵌入但为本地路径：同机重导入场景，尝试重新入库（文件存在才处理）。
            var abs = IconLoader.ResolveIconPath(action.Icon);
            if (File.Exists(abs))
            {
                var rel = IconStore.ImportFromFile(abs);
                if (rel is not null)
                {
                    action.Icon = rel;
                }
            }
        }

   // 3) 重置身份，避免与现有动作冲突；导入后由调用方放入空闲槽位。
        action.Id = Guid.NewGuid().ToString();
        action.Position = null;

        return new ActionImportResult
        {
            Action = action,
            IconReused = iconReused,
            IconFileName = iconFileName
        };
    }

    private static string NormalizeExt(string? mediaType)
    {
        var e = (mediaType ?? "png").TrimStart('.').ToLowerInvariant();
        if (e == "svg" || e == "xml")
        {
            return "svg";
        }

        return KnownImageExt.Length > 0 && System.Array.Exists(KnownImageExt, x => x == e) ? e : "png";
    }

   /// <summary>
   /// 把图标字节写入图标库：优先用包里的**原文件名**，这样导出/导入往返不会
   /// 每次都产出一个新的哈希文件名；图标库已有同名文件时**直接复用**（不覆盖、不重写）。
   /// 老包没有原文件名时，回退到「按内容哈希命名」的旧行为。
   /// </summary>
    private static (string? RelativePath, bool Reused) StoreOrReuseIconBytes(byte[] bytes, string ext, string? preferredFileName)
    {
        try
        {
            var folder = AppDataLocations.IconsDir;
            Directory.CreateDirectory(folder);

            var dest = Path.Combine(folder, BuildIconFileName(bytes, ext, preferredFileName));
            bool exists = File.Exists(dest);
            if (!exists)
            {
                File.WriteAllBytes(dest, bytes);
            }

            return (Path.GetRelativePath(AppDataLocations.BaseDir, dest), exists);
        }
        catch
        {
            return (null, false);
        }
    }

   /// <summary>决定图标文件名：原文件名（净化后）优先，否则内容哈希。</summary>
    private static string BuildIconFileName(byte[] bytes, string ext, string? preferredFileName)
    {
        var name = Path.GetFileName((preferredFileName ?? string.Empty).Replace('\\', '/'));
        if (!string.IsNullOrWhiteSpace(name))
        {
   // 去掉非法字符；没有扩展名时补上媒体类型对应的后缀
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder();
            foreach (var c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            var safe = sb.ToString().Trim();
            if (safe.Length > 0)
            {
                if (string.IsNullOrEmpty(Path.GetExtension(safe)))
                {
                    safe += "." + ext;
                }

                return safe;
            }
        }

        using var md5 = MD5.Create();
        var hash = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        return hash + "." + ext;
    }
}

/// <summary>单个 .rpaction 的导入结果（带出图标复用信息以便 Toast 提示）。</summary>
public sealed class ActionImportResult
{
   /// <summary>还原出的动作（调用方负责加入动作页）。</summary>
    public ActionBase? Action { get; init; }

   /// <summary>图标库里已有同名文件，直接复用了它（没有新写文件）。</summary>
    public bool IconReused { get; init; }

   /// <summary>最终使用的图标文件名（不含目录），用于提示文案。</summary>
    public string? IconFileName { get; init; }
}
