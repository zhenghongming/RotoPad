using System;
using System.IO;

namespace RotoPad.Storage.Json;

/// <summary>
/// 便携配置：所有数据保存在 exe 所在目录下（Data/ 配置与动作页，Logs/ 日志），
/// 不在 exe 目录之外写入任何文件。
/// </summary>
public static class AppDataLocations
{
    public static string BaseDir
    {
        get
        {
            var exe = Environment.ProcessPath;
            var dir = string.IsNullOrEmpty(exe) ? AppContext.BaseDirectory : Path.GetDirectoryName(exe);
            return string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir;
        }
    }

    public static string PagesDir => Path.Combine(BaseDir, "Data", "pages");

    public static string IconsDir => Path.Combine(BaseDir, "Data", "icons");

    public static string ScriptsDir => Path.Combine(BaseDir, "Data", "scripts");

    public static string ConfigFile => Path.Combine(BaseDir, "Data", "config.json");

    public static string LogsDir => Path.Combine(BaseDir, "Logs");

    /// <summary>数据根目录（config.json / pages / icons / scripts 所在）。</summary>
    public static string DataDir => Path.Combine(BaseDir, "Data");

    /// <summary>自动备份快照根目录（Data/backups）。</summary>
    public static string BackupsDir => Path.Combine(DataDir, "backups");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(Path.Combine(BaseDir, "Data"));
        Directory.CreateDirectory(PagesDir);
        Directory.CreateDirectory(IconsDir);
        Directory.CreateDirectory(ScriptsDir);
        Directory.CreateDirectory(LogsDir);
    }
}
