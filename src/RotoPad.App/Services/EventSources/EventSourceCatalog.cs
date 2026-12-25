using System.Collections.Generic;

namespace RotoPad.App.Services.EventSources;

/// <summary>事件类型条目（属性化，供 WPF DisplayMemberPath 绑定）。</summary>
public sealed record EventTypeInfo(string Type, string Label, string ConditionHint);

/// <summary>
/// 事件源目录：集中登记所有可本地实现的事件类型（设计文档 §11.5），并提供工厂。
/// 新增事件类型只需在此登记 + 实现对应 IEventSource。
/// </summary>
public static class EventSourceCatalog
{
   // 事件类型常量
    public const string ProcessStarted = "ProcessStarted";
    public const string FileSystem = "FileSystem";
    public const string SessionSwitch = "SessionSwitch";
    public const string PowerMode = "PowerMode";
    public const string DisplaySettings = "DisplaySettings";
    public const string Idle = "Idle";
    public const string Active = "Active";
    public const string NetworkChange = "NetworkChange";
    public const string DiskChange = "DiskChange";
    public const string ClipboardChanged = "ClipboardChanged";
    public const string ForegroundWindow = "ForegroundWindow";

   /// <summary>给 UI 用的事件类型清单（值=EventType，文本=中文说明）。</summary>
    public static IReadOnlyList<EventTypeInfo> KnownTypes { get; } = new[]
    {
        new EventTypeInfo(ProcessStarted, "进程启动", "processName（如 notepad;chrome）"),
        new EventTypeInfo(FileSystem, "文件变化", "changeType（Changed/Created/Deleted/Renamed）、path"),
        new EventTypeInfo(SessionSwitch, "会话切换/锁屏", "reason（ConsoleConnect/Lock/Unlock…）"),
        new EventTypeInfo(PowerMode, "电源模式变化", "mode（Resume/Suspend/Status）"),
        new EventTypeInfo(DisplaySettings, "显示设置改变", "（无参数）"),
        new EventTypeInfo(Idle, "设备闲置", "seconds（闲置秒数，阈值 300）"),
        new EventTypeInfo(Active, "连续使用", "seconds（本次活跃秒数）"),
        new EventTypeInfo(NetworkChange, "网络状态变化", "（无参数）"),
        new EventTypeInfo(DiskChange, "磁盘(U盘)插拔", "drive（盘符）、change（Added/Removed）"),
        new EventTypeInfo(ClipboardChanged, "剪贴板变化", "format（Text/Files/Bitmap/Unknown）"),
        new EventTypeInfo(ForegroundWindow, "前台窗口变化", "processName（进程名）、windowTitle（窗口标题，支持 regex:）"),
    };

   /// <summary>按事件类型创建事件源；未知类型返回 null。</summary>
    public static IEventSource? Create(string eventType) => eventType switch
    {
        ProcessStarted => new ProcessStartedSource(),
        FileSystem => new FileSystemSource(),
        SessionSwitch => new SessionSwitchSource(),
        PowerMode => new PowerModeSource(),
        DisplaySettings => new DisplaySettingsSource(),
        Idle => new IdleActiveSource(targetIdle: true),
        Active => new IdleActiveSource(targetIdle: false),
        NetworkChange => new NetworkChangeSource(),
        DiskChange => new DiskChangeSource(),
        ClipboardChanged => new ClipboardChangedSource(),
        ForegroundWindow => new ForegroundWindowSource(),
        _ => null
    };
}
