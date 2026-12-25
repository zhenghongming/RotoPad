using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 列表来源。只实现 <see cref="Static"/>（用户在编辑器里维护的固定清单）；
/// <see cref="ChildrenOf"/> 为后续「动态展开某目录的子文件夹」预留，写入 JSON 不影响旧版本读取。
/// </summary>
public enum FolderListSource
{
    Static = 0,
    ChildrenOf = 1
}

/// <summary>文件管理器类型。</summary>
public enum FileManagerKind
{
   /// <summary>跟随系统：目录用资源管理器打开，文件用默认关联程序打开。</summary>
    SystemDefault = 0,
    Explorer = 1,
    TotalCommander = 2,
    QDir = 3,

   /// <summary>自定义：用 <see cref="FileManagerProfile.ExePath"/> + <see cref="FileManagerProfile.ArgumentTemplate"/>。</summary>
    Custom = 4
}

/// <summary>
/// 文件夹/文件列表动作的定义。
/// 作为 <see cref="SimpleActionDef.FolderList"/> 的可空载荷存在，仅 Type = OpenFolderList 时使用，
/// 因此普通简单动作的 JSON 不会多出多余字段。
/// </summary>
public sealed class FolderListDef
{
   /// <summary>列表来源；仅静态清单。</summary>
    public FolderListSource Source { get; set; } = FolderListSource.Static;

   /// <summary>动态来源的根目录（未启用，预留）。</summary>
    public string RootPath { get; set; } = string.Empty;

   /// <summary>列表项，按显示顺序排列。</summary>
    public List<FolderListItem> Items { get; set; } = new();

   /// <summary>本动作专属的文件管理器配置；null 表示使用全局默认（<see cref="AppConfig.DefaultFileManager"/>）。</summary>
    public FileManagerProfile? FileManager { get; set; }

   /// <summary>是否允许列表里出现文件（关掉后解析时只保留目录）。默认开。</summary>
    public bool IncludeFiles { get; set; } = true;

   /// <summary>列表项第二行是否显示完整路径。默认显示。</summary>
    public bool ShowFullPath { get; set; } = true;

   /// <summary>项数较多时是否显示搜索框（弹层自行判断阈值）。默认开。</summary>
    public bool ShowSearch { get; set; } = true;

   /// <summary>
   /// 非交互入口（自动运行 / 定时任务）命中的处理：
   /// -1 表示跳过并记日志；0..N 表示直接打开该下标的项（超界则跳过）。
   /// </summary>
    public int AutoRunIndex { get; set; } = -1;
}

/// <summary>列表中的一个路径项。</summary>
public sealed class FolderListItem
{
   /// <summary>文件夹或文件的绝对路径；支持 %ENV% 与 ~ 展开。</summary>
    public string Path { get; set; } = string.Empty;

   /// <summary>自定义显示名；留空时取路径最后一段。</summary>
    public string DisplayName { get; set; } = string.Empty;

   /// <summary>可选自定义图标（builtin:xxx 或图片路径）；留空时用系统 Shell 图标。</summary>
    public string Icon { get; set; } = string.Empty;

   /// <summary>是否为分隔线（仅影响显示，不可点击）。</summary>
    public bool Separator { get; set; }
}

/// <summary>文件管理器配置。</summary>
public sealed class FileManagerProfile
{
    public FileManagerKind Kind { get; set; } = FileManagerKind.SystemDefault;

   /// <summary>可执行文件路径；为空时按 Kind 自动探测（PATH 与常见安装目录）。</summary>
    public string ExePath { get; set; } = string.Empty;

   /// <summary>
   /// 自定义参数模板，支持占位符：
   /// {path} 完整路径（已加引号）、{folder} 所在目录（已加引号）、{file} 文件名（未加引号）。
   /// 仅 Kind = Custom 时生效；留空等同于 "{path}"。
   /// </summary>
    public string ArgumentTemplate { get; set; } = string.Empty;

   /// <summary>
   /// 「一键打开所有文件夹」时的一次性批量参数模板，支持占位符：
   /// {paths} 全部路径（各自已加引号，空格分隔）、{count} 路径数量。
   /// 预留能力：仅当所用文件管理器确实支持一次传多个路径时再填写，
   /// 如 <c>--tabs {paths}</c> → <c>FileManager.exe --tabs "C:\" "D:\"</c>。
   /// 仅 Kind = Custom 时生效；**留空表示不支持批量**，仍逐个启动（默认行为，最安全）。
   /// </summary>
    public string BulkArgumentTemplate { get; set; } = string.Empty;
}
