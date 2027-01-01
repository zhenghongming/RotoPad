namespace RotoPad.Core.Models;

/// <summary>全局设置（持久化于 config.json）。</summary>
public class AppConfig
{
    public int Version { get; set; } = 1;

   /// <summary>
   /// 种子样本动作版本戳。每当在 SeedData 中新增“应分发给所有存量用户”的示例动作时，
   /// 在此 +1，并在 App 启动时对已有页面做一次性迁移（按固定 Id 补齐缺失样本，避免重复）。
   /// </summary>
    public int SeedVersion { get; set; }

    public TriggerType Trigger { get; set; } = TriggerType.MiddleButton;

   /// <summary>全局热键组合（如 "Ctrl+Alt+Q"），仅 Trigger 含 Hotkey 时生效。</summary>
    public string? Hotkey { get; set; } = "Ctrl+Alt+Q";

   /// <summary>
   /// 是否启用「单击 Ctrl 激活面板」。按住 Ctrl 期间不再按下其它键、抬起 Ctrl 即
   /// 切换面板显隐。默认关闭；关闭后仅其它触发方式（中键/热键/拖拽）可用。
   /// </summary>
    public bool CtrlActivatePanel { get; set; } = false;

   /// <summary>
   /// 中键呼出动作面板所需的「按住」时长（毫秒）。按下中键后若持续按住超过该时长才呼出面板，
   /// 短按则作为普通中键单击重放给前台窗口（不影响其它应用中键功能，如浏览器关闭标签页）。
   /// 默认 200ms；有效范围 50–2000，越界会在运行时钳制到该范围。
   /// </summary>
    public int MiddleButtonHoldMs { get; set; } = 200;

   /// <summary>面板网格列数（默认 4，与行数默认 5 组成 4×5；可调范围 4–7，与行数一致）。</summary>
    public int PanelColumns { get; set; } = 4;

   /// <summary>面板网格行数（默认 5，与 PanelColumns 组成固定网格；可调范围 4–7）。</summary>
    public int PanelRows { get; set; } = 5;

   /// <summary>动作页面板不透明度（0.95，原 0.98）。</summary>
    public double PanelOpacity { get; set; } = 0.95;

   /// <summary>
   /// 弹框界面色调（改为深色）："dark" 深色（默认） / "light" 浅色。
   /// 仅作用于设置、分组与动作管理、组合编辑器及其它弹框；动作面板与轮盘菜单保持各自主题。
   /// </summary>
    public string UiTheme { get; set; } = "dark";

   /// <summary>
   /// 动作面板风格 Id：与轮盘风格 Id 一一对应（paper / obsidian / grove / glacier /
   /// brushshelf / neon / aurora / ember），含背景渐变。空值或未知值不做兼容，一律回退第一项。
   /// </summary>
    public string PanelStyle { get; set; } = PanelStyles.DefaultId;

   // 面板恒为「跟随鼠标光标」弹出，位置模式选项与其配置项一并移除
   // （旧 config.json 里的 PanelPosition 字段在下一次保存时自然消失）。

    public bool StartWithWindows { get; set; }

   /// <summary>启动时自动检查 GitHub Releases 是否有新版本（只提醒，不自动安装）。默认开启。</summary>
    public bool AutoCheckUpdates { get; set; } = true;

   /// <summary>
   /// 上一次自动检查更新的 UTC 时间（用于「每 24 小时最多检查一次」的节流）。
   /// 为空表示尚未检查过；兼容旧配置（缺省为空）。
   /// </summary>
    public DateTimeOffset? LastAutoUpdateCheckUtc { get; set; }

    public string DefaultPageId { get; set; } = string.Empty;

   /// <summary>黑名单：在这些进程/窗口中禁用面板呼出。</summary>
    public System.Collections.Generic.List<BlacklistEntry> Blacklist { get; set; } = new();

   /// <summary>前台窗口处于全屏（如游戏）时是否自动禁用面板。</summary>
    public bool DisableInFullscreen { get; set; } = true;

   /// <summary>自动运行任务列表（启动后 / 定时 Cron）。</summary>
    public System.Collections.Generic.List<AutoRunTask> AutoRuns { get; set; } = new();

   /// <summary>事件触发规则列表（进程/文件/会话/电源/剪贴板/焦点/磁盘/网络等）。</summary>
    public System.Collections.Generic.List<EventTriggerRule> EventTriggers { get; set; } = new();

   /// <summary>上下文动作页规则：前台进程激活时自动切换面板显示的分组。</summary>
    public System.Collections.Generic.List<ContextPageRule> ContextPages { get; set; } = new();

   /// <summary>文本指令总开关（文本指令）。默认开启；关闭后钩子不监听、不触发。</summary>
    public bool TextCommandEnabled { get; set; } = true;

   /// <summary>
   /// 文本指令激活符：输入以该字符开头的词才会被当作指令（如输入 "/date " 触发 date 指令）。
   /// 默认 '/'，可改为其它字符；设为 '\0' 表示无激活符（任意词都尝试匹配，误触发风险高）。
   /// </summary>
    public char ActivationChar { get; set; } = '/';

   /// <summary>文本指令列表。每项绑定一个面板动作，输入对应词后触发。</summary>
    public System.Collections.Generic.List<TextCommand> TextCommands { get; set; } = new();

   /// <summary>轮盘菜单总开关。默认开启；关闭后鼠标键/热键/菜单都不弹出轮盘。</summary>
    public bool RadialMenuEnabled { get; set; } = true;

   /// <summary>
   /// 轮盘菜单全局热键（如 "Ctrl+Alt+R"）。注册到 GlobalHotkeyService（RadialMenuHotkeyTag）。
   /// 为空表示不绑定热键，仅可通过鼠标键(按住并移动)或面板设置菜单中的「打开轮盘菜单」触发。
   /// </summary>
    public string? RadialMenuHotkey { get; set; } = "Ctrl+Alt+R";

   /// <summary>
   /// 轮盘菜单完整配置。包含触发鼠标键、尺寸、超时，
   /// 以及内圈/外圈/扩展圈每位置绑定的动作 Id。
   /// </summary>
    public RadialMenuConfig Radial { get; set; } = new();

   /// <summary>
   /// 鼠标手势配置。按住触发键并绘制方向轨迹，
   /// 抬起时按 8 向序列匹配动作。默认关闭，需用户显式开启。
   /// </summary>
    public MouseGestureConfig MouseGestures { get; set; } = new();

   /// <summary>
   /// 上下文右键菜单配置：在光标处弹出竖向动作列表，内容按前台进程上下文
   /// （复用 ContextPageRule）筛选当前分组的动作。独立于网格面板 / 轮盘菜单。
   /// </summary>
    public ContextMenuConfig ContextMenu { get; set; } = new();

   /// <summary>
   /// 悬浮动作按钮配置。
   /// 把动作钉在桌面任意位置，常驻显示、可拖动 / 关闭 / 编辑 / 绑定进程自动隐藏。
   /// </summary>
    public FloatingButtonConfig FloatingButtons { get; set; } = new();

   /// <summary>
   /// 全局动作搜索启动器总开关。开启后，按 LauncherHotkey 在光标处弹出搜索框，
   /// 输入关键字即可模糊匹配并执行任意动作（名称 / 分组 / 快捷键 / 类型）。默认开启。
   /// </summary>
    public bool LauncherEnabled { get; set; } = true;

   /// <summary>
   /// 全局动作搜索启动器热键（如 "Ctrl+Alt+Space"）。注册到 GlobalHotkeyService
   /// （LauncherHotkeyTag）。为空表示不绑定热键，仅可通过面板设置菜单中的入口触发（如有）。
   /// </summary>
    public string? LauncherHotkey { get; set; } = "Ctrl+Alt+Space";

   /// <summary>
   /// 「黑名单设置」全局热键（如 "Ctrl+Alt+H"）。注册到 GlobalHotkeyService（BlacklistHotkeyTag），
   /// 按下即打开 设置 → 黑名单 页。默认不绑定（null），由用户在「设置 → 热键一览」里点「修改」自行设置，
   /// 避免与系统/其它程序默认快捷键撞车。
   /// </summary>
    public string? BlacklistHotkey { get; set; }

   /// <summary>
   /// 「紧急停止」全局热键：按下立即取消所有正在执行的动作（循环中的组合动作、等待中的脚本进程）。
   /// 默认绑定——只有出事时才用得上，等需要时再去设置就晚了；可在「设置 → 热键一览」里修改或清除。
   /// </summary>
    public string? EmergencyStopHotkey { get; set; } = "Ctrl+Alt+Shift+Q";

   /// <summary>
   /// 最近使用的动作 Id 列表（MRU）。用于搜索启动器把常用动作置顶/加权。
   /// 最近使用的排在前面；最多保留 <see cref="ActionSearch.MaxRecentIds"/> 条（超出丢弃最旧）。
   /// </summary>
    public System.Collections.Generic.List<string> RecentActionIds { get; set; } = new();

   /// <summary>
   /// 自动备份总开关。开启后，每次保存设置或动作页时，
   /// 会把整个 Data 目录（config.json + pages + icons，不含 backups 自身）快照到 Data/backups/&lt;时间戳&gt;。
   /// 默认关闭，需用户在「数据与备份」中开启。
   /// </summary>
    public bool EnableAutoBackup { get; set; }

   /// <summary>自动备份最多保留的份数。超出后删除最旧的快照。默认 10。</summary>
    public int MaxBackups { get; set; } = 10;

   /// <summary>
   /// 全局默认文件管理器：文件夹列表动作未单独配置时使用。
   /// 默认跟随系统（目录用资源管理器，文件用默认关联程序）。
   /// </summary>
    public FileManagerProfile DefaultFileManager { get; set; } = new();
}
