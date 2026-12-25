using System;
using System.IO;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 文件系统变化事件源：用 FileSystemWatcher 监视目录。
/// 默认监视用户桌面（非递归）；可在构造时指定其它路径。
/// 输出：changeType（Changed/Created/Deleted/Renamed）、name、fullName、oldName、oldFullPath。
/// </summary>
public sealed class FileSystemSource : EventSourceBase
{
    public override string EventType => EventSourceCatalog.FileSystem;

    private readonly string _path;
    private FileSystemWatcher? _watcher;

    public FileSystemSource(string? path = null)
    {
        _path = path ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    public override void Start()
    {
        if (!Directory.Exists(_path))
        {
            Logger.Warn($"FileSystem 监视路径不存在，跳过：{_path}");
            return;
        }

        _watcher = new FileSystemWatcher(_path)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
        };

        _watcher.Changed += (_, e) => Fire("Changed", e);
        _watcher.Created += (_, e) => Fire("Created", e);
        _watcher.Deleted += (_, e) => Fire("Deleted", e);
        _watcher.Renamed += (_, e) =>
        {
            Raise(ctx =>
            {
                ctx.Output["changeType"] = "Renamed";
                ctx.Output["name"] = e.Name ?? string.Empty;
                ctx.Output["fullName"] = e.FullPath;
                ctx.Output["oldName"] = e.OldName ?? string.Empty;
                ctx.Output["oldFullPath"] = e.OldFullPath;
                ctx.Output["path"] = _path;
            });
        };

        _watcher.EnableRaisingEvents = true;
        Logger.Info($"FileSystem 监视已启动：{_path}");
    }

    private void Fire(string changeType, FileSystemEventArgs e)
    {
        Raise(ctx =>
        {
            ctx.Output["changeType"] = changeType;
            ctx.Output["name"] = e.Name ?? string.Empty;
            ctx.Output["fullName"] = e.FullPath;
            ctx.Output["path"] = _path;
        });
    }

    public override void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
        base.Dispose();
    }
}
