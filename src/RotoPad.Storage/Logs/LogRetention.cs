using System;
using System.Globalization;
using System.IO;

namespace RotoPad.Storage.Logs;

/// <summary>
/// 日志保留策略：启动时清理 Logs 目录中超出保留天数的历史日志。
/// 日志文件按 <c>rotopad-yyyy-MM-dd.log</c> 按日滚动（见 App 层 Logger），
/// 因此这里只处理符合该命名的文件——用户放进 Logs 的其它文件一律不动。
/// 纯逻辑、零依赖，便于离线测试。
/// </summary>
public static class LogRetention
{
   /// <summary>默认保留天数（含当天）。</summary>
    public const int DefaultRetentionDays = 5;

   /// <summary>日志文件前缀。</summary>
    public const string FilePrefix = "rotopad-";

   /// <summary>日志文件后缀。</summary>
    public const string FileSuffix = ".log";

   /// <summary>
   /// 删除 <paramref name="logDir"/> 下早于保留窗口的日志文件。
   /// 窗口为 <c>[今天-(retentionDays-1), 今天]</c>，即保留近 N 天（含今天）。
   /// 日期优先取文件名中的日期，无法解析时回退文件的最后写入时间。
   /// 单个文件删除失败（被占用等）会被跳过，不影响其余文件，也绝不抛出。
   /// </summary>
   /// <param name="logDir">日志目录；为空或不存在时直接返回 0。</param>
   /// <param name="retentionDays">保留天数，小于 1 时按 1 处理（至少保留当天）。</param>
   /// <param name="now">当前时间，便于测试注入；默认取 <see cref="DateTime.Now"/>。</param>
   /// <returns>实际删除的文件数。</returns>
    public static int Cleanup(string? logDir, int retentionDays = DefaultRetentionDays, DateTime? now = null)
    {
        if (string.IsNullOrWhiteSpace(logDir)) return 0;
        if (retentionDays < 1) retentionDays = 1;

        var today = (now ?? DateTime.Now).Date;
        var cutoff = today.AddDays(-(retentionDays - 1));

        string[] files;
        try
        {
            if (!Directory.Exists(logDir)) return 0;
            files = Directory.GetFiles(logDir);
        }
        catch
        {
            return 0;
        }

        var deleted = 0;
        foreach (var path in files)
        {
            try
            {
                var name = Path.GetFileName(path);
                if (!IsLogFileName(name)) continue;

                var date = ResolveDate(name, path);
                if (date < cutoff)
                {
                    File.Delete(path);
                    deleted++;
                }
            }
            catch
            {
   // 文件被占用 / 权限不足：跳过，绝不因清理日志而影响启动。
            }
        }

        return deleted;
    }

   /// <summary>是否为按日滚动的日志文件（前缀 + .log 后缀，大小写不敏感）。</summary>
    public static bool IsLogFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        return fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)
               && fileName.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>从 <c>rotopad-yyyy-MM-dd.log</c> 解析出日期；格式不符返回 false。</summary>
    public static bool TryParseLogDate(string? fileName, out DateTime date)
    {
        date = default;
        if (!IsLogFileName(fileName)) return false;

        var body = fileName!.Substring(FilePrefix.Length, fileName.Length - FilePrefix.Length - FileSuffix.Length);
        return DateTime.TryParseExact(
            body, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

   /// <summary>取用于保留判定的日期：文件名为准；解析不出（被改名等）则回退最后写入时间。</summary>
    private static DateTime ResolveDate(string fileName, string fullPath)
    {
        if (TryParseLogDate(fileName, out var parsed)) return parsed.Date;

        try
        {
            return File.GetLastWriteTime(fullPath).Date;
        }
        catch
        {
   // 连时间都取不到时视为"今天"，避免误删。
            return DateTime.Now.Date;
        }
    }
}
