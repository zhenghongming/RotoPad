using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using RotoPad.App.Infrastructure;
using RotoPad.App.Modules;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core.Engine;
using RotoPad.Core;
using RotoPad.App.Views;
using RotoPad.Core.Input;
using RotoPad.Core.Models;
using RotoPad.Core.Paths;
using RotoPad.Core.Text;
using RotoPad.Storage.Backup;
using RotoPad.Storage.Config;
using RotoPad.Storage.Json;
using RotoPad.Storage.Pages;
using RotoPad.Storage.Seed;

namespace RotoPad.App;

public partial class App : System.Windows.Application
{
   // DPI 感知在 app.manifest 里声明为 PerMonitorV2。
   // 旧的 SetProcessDpiAwareness(2) 调用无效：apphost 默认清单已把进程设为 System DPI Aware（=1），
   // shcore 调用返回 E_ACCESSDENIED 被 catch 吞掉 → 运行中切换显示缩放后命中测试错位。

    private ITrayService _tray = null!;
    private IMouseHookService _mouseHook = null!;
    private IGlobalHotkeyService _hotkey = null!;
    private IActionLauncher _launcher = null!;
    private IModuleRegistry _registry = null!;
    private ConfigRepository _configRepo = null!;
    private PageRepository _pageRepo = null!;
    private RecycleBinService _recycleBin = null!;
    private DataMaintenanceService _dataMaint = null!;
    private AutomationCoordinator? _automation;
    private AppConfig _config = null!;
    private ActionPage _globalPage = null!;
    private QuickPanelWindow? _panel;
    private RadialMenuWindow? _radial;
    private FolderListPresenter _folderListPresenter = null!;
    private TextListPresenter _textListPresenter = null!;
    private MessageWindow? _hotkeyHost;
    private ActionLauncherWindow? _actionLauncher;
    private IntPtr _lastForegroundHwnd;

   /// <summary>
   /// 最近一次「鼠标按下时」的外部前台窗口。
   /// 全局低级鼠标钩子在系统把消息投递给窗口**之前**触发，此刻前台仍是用户真正在用的程序；
   /// 悬浮按钮一旦被点就会激活自己，再用 GetForegroundWindow() 就取不到了。
   /// </summary>
    private IntPtr _lastExternalForegroundHwnd;

   /// <summary>
   /// 前台窗口采样器。每 500ms 看一眼「当前前台是不是外部窗口」，是就记下来。
   /// </summary>
    private System.Windows.Threading.DispatcherTimer? _foregroundSampler;
    private ContextPageService? _contextSvc;
    private TextCommandService? _textCmd;

   // ---- 上下文右键菜单（光标处竖向动作列表覆盖层）----
    private ContextMenuWindow? _contextMenu;

   // ---- 悬浮动作按钮（钉在桌面任意位置的常驻动作）----
    private FloatingButtonManager? _floatingButtons;

   // ---- 单击 Ctrl 激活面板（独立全局键盘钩子，与文本指令解耦）----
    private LowLevelKeyboardHook? _ctrlHook;   // 监听「单击 Ctrl」的专用键盘钩子
    private bool _ctrlTapArmed;   // 已按下 Ctrl 且尚未出现其它键
    private LowLevelKeyboardHook? _overlayKeyHook;   // 非激活面板/轮盘的全局键盘路由

   // ---- 中键“按住 200ms 才触发”手势状态 ----
   // 按下时先 tentative 吞掉，启动 200ms 计时器；若超时仍按住则呼出面板，
   // 若在超时前抬起则把被吞掉的中键单击重放给前台窗口（不影响其它应用单击）。
    private System.Windows.Threading.DispatcherTimer? _middleHoldTimer;
    private bool _middlePending;
    private bool _middleHeld;
   // 面板外右键关闭面板后，吞掉配对的抬起（避免孤儿 UP 在前台应用弹出右键菜单）。
    private bool _swallowNextRightUp;
    private long _middleDownTick;
    private System.Drawing.Point _middleDownPos;

   // ---- 轮盘菜单「按住鼠标键并移动」手势状态----
   // 按下配置的鼠标键后，若鼠标移动超过阈值则弹出轮盘（手势模式）；
   // 移动方向(角度+距离)决定高亮扇区；松开时按所在圈/方向触发对应动作。
   // 纯点击(未超过阈值)则不放过事件，原按键行为(如右键菜单)照常。
    private bool _radialArmed;
    private bool _radialShowing;   // 手势模式（按住触发键拖动）轮盘已弹出
    private bool _radialOpen;   // 轮盘当前正在屏幕上展示（手势 / 热键 / 面板入口共用）
    private long _radialArmedTick;
    private System.Drawing.Point _radialDownPos;
    private MouseButton _radialDownButton;
   // 钩子存活检测（看门狗每 2 秒对比光标位置与钩子最后回调时间，发现被系统静默卸钩则重装）
    private bool _hasHookCheckPos;
    private System.Drawing.Point _lastHookCheckPos;
    private long _lastHookReinstallTick;
    private System.Windows.Threading.DispatcherTimer? _radialTimeoutTimer;
    private System.Windows.Threading.DispatcherTimer? _radialPollTimer;
   // 轮盘状态机看门狗：防御性复位卡死状态（开机期异常事件可能导致 armed/showing 标记卡住）
    private System.Windows.Threading.DispatcherTimer? _radialWatchdog;
    private const double RadialMoveThreshold = 14; // 像素，移动超过即弹出轮盘

   // ---- 鼠标手势：按住触发键并绘制方向轨迹，抬起时按轨迹匹配动作 ----
   // 复用轮盘「吞下+短按重放」范式：按下即吞、移动超阈值进手势模式并显示轨迹覆盖层；
   // 纯点击(未超阈值)抬起时把被吞单击重放给前台窗口，原按键行为照常。
   // 轨迹点用屏幕物理像素累加（与钩子/GetCursorPos 同一坐标系），识别交给 MouseGestureRecognizer。
    private bool _gestureArmed;
    private bool _gestureDrawing;
    private System.Drawing.Point _gestureDownPos;
    private MouseButton _gestureDownButton;
    private IntPtr _gestureForegroundHwnd; // 手势开始时的前台窗口（动作执行落点）
    private readonly System.Collections.Generic.List<GPoint> _gesturePoints = new();
    private GestureTrailWindow? _gestureTrail;
    private System.Windows.Threading.DispatcherTimer? _gesturePollTimer;

   // ---- 开机自启：精确等待 Shell 就绪 ----
   // 开机时 Shell/Explorer 尚未完全就绪，此时拦截右键事件会导致：
   //   1) 文件右键变桌面背景菜单（Shell 上下文菜单处理器未就绪）
   //   2) 手势状态机进入不一致状态（后续所有交互异常）
   // 不处理轮盘手势直到检测到 Shell 桌面（任务栏 + 桌面图标列表 + 桌面线程空闲）已就绪。
   // volatile：后台线程写、UI(钩子)线程读，需保证可见性。
    private volatile bool _gestureReady;
   // 宽限期是否已启动（仅首次，设置变更二次调用 ApplyTrigger 时不重复启动）。
    private bool _graceStarted;

   /// <summary>最近一次由 OpenSettings/OpenGroupManage 打开的二级窗口；用于异常洪流防护时精准关闭。</summary>
    private System.Windows.Window? _lastSecondaryWindow;
   /// <summary>当前打开的“顶层”二级管理窗口（设置/分组管理/新建(简单|组合)动作/回收站）。
   /// 同一时刻只允许一个；重复触发时聚焦它而非新建。分组管理等内部嵌套弹出的子编辑器不计入。</summary>
    private System.Windows.Window? _activeSecondaryWindow;
   /// <summary>XamlParseException 连续出现次数；用于识别“渲染循环反复崩溃”的异常洪流。</summary>
    private int _xamlParseErrorCount;
    private long _lastUnhandledUiNoticeTick;

   /// <summary>单实例互斥锁：确保 RotoPad 同时只运行一个进程。</summary>
    private Mutex? _singleInstanceMutex;

   /// <summary>区分热键来源：面板呼出热键用此固定 tag；动作热键用 ActionBase 本身作为 tag。</summary>
    private const string PanelHotkeyTag = "panel";
    private const string RadialMenuHotkeyTag = "radial";
    private const string ContextMenuHotkeyTag = "contextmenu";
    private const string LauncherHotkeyTag = "launcher";
   /// <summary>「黑名单设置」热键：打开 设置 → 黑名单 页。</summary>
    private const string BlacklistHotkeyTag = "blacklist";
   /// <summary>「紧急停止」热键：取消所有正在执行的动作。</summary>
    private const string EmergencyStopHotkeyTag = "emergencystop";

   /// <summary>扩展模式取消 tag（按 Esc 退出扩展模式）。</summary>
    private const string ExtendedCancelTag = "extcancel";

   /// <summary>当前已注册的动作热键 id 列表（便于重注册时精准注销，不影响面板热键）。</summary>
    private readonly List<int> _actionHotkeyIds = new();

   /// <summary>当前已登记的「动作页扩展热键」id 列表（进入扩展模式的入口）。</summary>
    private readonly List<int> _extendedHotkeyIds = new();

   /// <summary>扩展模式激活期间临时注册的位置键 / Esc 的 id 列表（退出时精准注销）。</summary>
    private readonly List<int> _extendedModeIds = new();

   /// <summary>扩展模式所针对的动作页（激活期间有效）。</summary>
    private ActionPage? _extendedPage;

   /// <summary>扩展模式超时定时器（约 2 秒无输入自动退出）。</summary>
    private System.Windows.Threading.DispatcherTimer? _extendedTimer;

   /// <summary>全部已加载的动作页（含上下文页），用于注册扩展热键与进入模式时查找。</summary>
    private List<ActionPage> _allPages = new();

   /// <summary>扩展热键入口 tag：携带所属动作页 Id。</summary>
    private sealed class ExtendedHotkeyEntryTag
    {
        public string PageId { get; }
        public ExtendedHotkeyEntryTag(string pageId) => PageId = pageId;
    }

   /// <summary>扩展模式下位置键 tag：携带所属动作页 Id 与动作 Id。</summary>
    private sealed class ExtendedActionTag
    {
        public string PageId { get; }
        public string ActionId { get; }
        public ExtendedActionTag(string pageId, string actionId)
        {
            PageId = pageId;
            ActionId = actionId;
        }
    }

   /// <summary>面板排序撤销/重做栈：各元素为动作 Id 的顺序快照；只保留最近 100 步。</summary>
    private const int UndoLimit = 100;
    private readonly List<Dictionary<string, int?>> _undoStack = new();
    private readonly List<Dictionary<string, int?>> _redoStack = new();

   /// <summary>面板当前显示的分组；null=默认分组。在会话内保持，跨重启不持久化。</summary>
    private string? _currentGroup;

   /// <summary>
   /// 上一次**真正生效**的面板网格行列。
   /// ★ 不能用 `_config.PanelRows` 当“旧值”：设置窗口持有的是同一个 AppConfig 实例，
   /// `Save_Click` 里先 `ApplyTo(_original)` 就地改完才回调 `OnSettingsSaved`，
   /// 那时 `_config` 已经是新值 → 与旧值比较永远相等，行列变化（预检/重排）就永远不会触发。
   /// </summary>
    private int _appliedPanelRows;
    private int _appliedPanelColumns;

    private object? _lastHotkeyTag;
    private long _lastHotkeyTick;

   /// <summary>同一热键在 500ms 内再次触发，视为按住组合键时的键盘自动重复。</summary>
    private bool IsHotkeyAutoRepeat(object? tag)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        bool repeat = Equals(tag, _lastHotkeyTag)
                      && (now - _lastHotkeyTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < 500;
        _lastHotkeyTag = tag;
        _lastHotkeyTick = now;
        return repeat;
    }

   /// <summary>紧急停止：取消所有正在执行的动作（托盘菜单与「紧急停止」热键共用）。</summary>
    private void EmergencyStopAll()
    {
        int n = (_launcher?.CancelAll() ?? 0) + ViewModels.ComboEditorViewModel.CancelAllRuns();
        Logger.Info(n > 0
            ? $"紧急停止：已请求取消 {n} 个正在执行的动作"
            : "紧急停止：当前没有正在执行的动作");
        ToastService.Show(
            n > 0 ? $"已停止 {n} 个正在运行的动作" : "当前没有正在运行的动作",
            n > 0 ? ToastType.Warning : ToastType.Info,
            2200);
    }

   /// <summary>启动过程中遇到的、必须让用户知道的数据异常（配置/页面损坏后被恢复或重置等）。</summary>
    private readonly List<string> _startupNotices = new();

    /// <summary>在途的保存任务（动作页 / 配置），统一登记与排空。</summary>
    private WorkspacePersistence _workspacePersistence = null!;

    private void CollectLoadNotice(string? notice)
    {
        if (string.IsNullOrWhiteSpace(notice))
        {
            return;
        }

        Logger.Warn("[数据] " + notice);
        _startupNotices.Add(notice);
    }

   /// <summary>把读不出来的文件原样复制留底（原文件保持不动，之后被默认值覆盖也有据可查）。</summary>
    private static string? TryKeepUnreadableFile(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path))
            {
                return null;
            }

            string kept = path + ".corrupt-"
                          + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            System.IO.File.Copy(path, kept, overwrite: false);
            return kept;
        }
        catch
        {
            return null;
        }
    }

   /// <summary>启动结束后一次性告知用户本次加载遇到的数据异常（静默重置配置是最伤用户信任的行为）。</summary>
    private void ShowStartupNotices()
    {
        if (_startupNotices.Count == 0)
        {
            return;
        }

        string text = string.Join("\n\n", _startupNotices);
        try
        {
            AppMessageBox.Show(
                text + "\n\n原文件已改名或复制留底（同目录下的 .corrupt- 文件），请确认数据是否符合预期。",
                "RotoPad · 数据加载提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Logger.Warn($"显示数据加载提示失败：{ex.Message}");
        }

        _startupNotices.Clear();
    }

    public App()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            Logger.Error(e.Exception, "未处理的 UI 异常");
            bool floodClosedWindow = false;

   // 防护：二级窗口若在渲染期间抛出 XamlParseException（通常是资源缺失），
   // WPF 渲染循环会反复重试并持续抛同一异常，形成异常洪流，进而占满 UI 线程、
   // 让中键呼出面板等消息得不到处理。这里在异常反复出现时强制关闭最近打开的
   // 二级窗口，阻断洪流，避免长时间卡死整个应用。
            if (e.Exception is System.Windows.Markup.XamlParseException && _lastSecondaryWindow is not null)
            {
                if (++_xamlParseErrorCount >= 3)
                {
                    try
                    {
                        if (_lastSecondaryWindow.IsLoaded)
                        {
                            Logger.Error("检测到渲染异常洪流，自动关闭最近打开的二级窗口以恢复 UI 响应");
                            _lastSecondaryWindow.Close();
                            _tray?.ShowBalloon("RotoPad", "窗口渲染异常，已自动关闭以防卡死");
                            floodClosedWindow = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "自动关闭异常窗口失败");
                    }
                    finally
                    {
                        _lastSecondaryWindow = null;
                        _xamlParseErrorCount = 0;
                    }
                }
            }
            else
            {
                _xamlParseErrorCount = 0;
            }

            if (!floodClosedWindow)
            {
                long now = Environment.TickCount64;
                if (now - _lastUnhandledUiNoticeTick >= 30_000)
                {
                    _lastUnhandledUiNoticeTick = now;
                    try
                    {
                        _tray?.ShowBalloon("RotoPad", "发生未处理的界面异常，详情已写入日志；若功能异常请重启。");
                    }
                    catch
                    {
                        // 托盘提示失败不影响后续处理
                    }
                }
            }

            e.Handled = true;
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Logger.Error(e.Exception, "未观察的任务异常");
            e.SetObserved();
        };
    }

    /// <summary>将程序集内嵌的示例脚本释放到 Data/scripts（若目标文件已存在则跳过，避免覆盖用户修改）。</summary>
    private static void EnsureBundledScripts()
    {
        try
        {
            var asm = typeof(App).Assembly;
            var target = System.IO.Path.Combine(AppDataLocations.ScriptsDir, "Toggle-BluetoothAudioDevice.ps1");
            if (System.IO.File.Exists(target)) return;

            using var stream = asm.GetManifestResourceStream("RotoPad.Resources.Scripts.Toggle-BluetoothAudioDevice.ps1");
            if (stream is null) return;

            System.IO.Directory.CreateDirectory(AppDataLocations.ScriptsDir);
            using var fs = System.IO.File.Create(target);
            stream.CopyTo(fs);
            Logger.Info($"已释放内置示例脚本：{target}");
        }
        catch (Exception ex)
        {
            Logger.Warn($"释放内置示例脚本失败：{ex.Message}");
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
   // DPI 感知（PerMonitorV2）由 app.manifest 在进程启动前声明；不再在这里运行时设置。
        base.OnStartup(e);

   // C# 脚本隔离宿主：在单实例锁/托盘/窗口初始化之前完成一次性求值并退出。
        if (CSharpScriptWorker.IsWorkerInvocation(e.Args))
        {
            int workerExit = await CSharpScriptWorker.RunAsync(e.Args);
            Shutdown(workerExit);
            return;
        }

   // 单实例保护：若已存在同名互斥锁（即已有进程在运行），提示后退出，避免多个托盘/钩子共存。
        const string mutexName = @"Global\RotoPad_SingleInstance_1B7E5A2C9D4F";
        _singleInstanceMutex = new Mutex(true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                AppMessageBox.Show(
                    "RotoPad 已在运行中，无需重复启动。",
                    "RotoPad",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch
            {
   // 极端情况下 MessageBox 不可用也不影响退出
            }

            Shutdown();
            return;
        }

        Logger.SetLogDirectory(AppDataLocations.LogsDir);
   // 启动日志里写**可核对的构建标识**（提交号 + exe 生成时间）。
   // 起因：发布目录里的 exe 是不是最新版完全靠猜（同一份代码反复发布，大小/日期都可能一样），
   // 一旦拿旧 exe 复测，会误判成“改了没用”。以后看第一行日志就知道跑的是哪次构建。
        Logger.Info($"RotoPad 启动，构建 {BuildStamp.Describe()}，系统 {Environment.OSVersion}");

        try
        {
            await InitializeAsync(e);
        }
        catch (Exception ex)
        {
            await HandleStartupFailureAsync(ex);
        }
    }

   /// <summary>
   /// 启动主体失败时的统一出口：提示用户后正常退出。
   /// 此前 OnStartup 主体没有整体保护，任何一步抛异常都会被全局处理器“已处理”掉，
   /// 结果进程以“无托盘、无钩子”的状态继续存活，还占着单实例锁，再启动只会提示“已在运行”。
   /// </summary>
    private async Task HandleStartupFailureAsync(Exception ex)
    {
        Logger.Error(ex, "RotoPad 启动失败");
        try
        {
            AppMessageBox.Show(
                "RotoPad 启动失败：" + ex.Message + "\n\n请查看 Logs 目录下的日志获取详细信息。",
                "RotoPad",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // MessageBox 不可用时也不影响退出
        }

   // 给在途的日志一个落盘机会，再退出
        await Logger.FlushAsync();
        Shutdown();
    }

   /// <summary>启动主体（单实例检查与日志初始化之后的部分），由 <see cref="OnStartup"/> 整体保护。</summary>
    private async Task InitializeAsync(StartupEventArgs e)
    {
   // 把进程“当前目录”锚定到 exe 所在目录。
   // 系统自启动（注册表 Run / 启动文件夹）由系统指定当前目录（通常是 %SystemRoot%\System32），
   // 与双击 exe（当前目录 = exe 目录）不同 → 脚本里的相对路径（如 .\Data\scripts\x.ps1）、
   // 程序模块的相对 workDir 会指向不存在的位置，表现为“动作执行没反应”。
   // 便携程序的所有数据都在 exe 目录下，统一锚定后任何启动方式行为一致。
        try
        {
            string startupCwd = System.IO.Directory.GetCurrentDirectory();
            string baseDir = AppDataLocations.BaseDir;
            if (!string.Equals(
                    startupCwd.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                    baseDir.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
            {
                System.IO.Directory.SetCurrentDirectory(baseDir);
                Logger.Info($"工作目录已锚定到 exe 目录：{startupCwd} → {baseDir}");
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"设置进程工作目录失败（继续以系统给的目录运行）：{ex.Message}");
        }

   // 数据目录建不出来（只读位置、权限不足）属于根本性问题：交由启动保护提示后退出，
   // 而不是带着默认配置继续跑、随后每次保存都失败。
        AppDataLocations.EnsureDirectories();
   // GBK / GB2312 等代码页编码在进程启动时注册一次。此前只挂在 TextProcessOps 的静态构造里，
   // 进程还没用到文本处理时，读写文件模块按名称取 gbk 会抛异常被吞掉、静默回退成 UTF-8。
        CodePagesEncodings.EnsureRegistered();
        try
        {
            EnsureBundledScripts();
        }
        catch (Exception ex)
        {
            Logger.Warn($"释放内置脚本失败（不影响启动）：{ex.Message}");
        }

   // 日志保留：只保留近 5 天（含当天）的日志文件，避免 Logs 目录无限增长
        var purgedLogs = Logger.CleanupOldLogs();
        if (purgedLogs > 0)
        {
            Logger.Info($"日志清理：已删除 {purgedLogs} 个超过 {Logger.RetentionDays} 天的历史日志文件");
        }

   // 清理上次运行遗留的临时拖出导出文件（Data/temp_export）
        try
        {
            ActionPackageService.CleanupDragExportTemp();
        }
        catch (Exception ex)
        {
            Logger.Warn($"清理临时导出文件失败（不影响启动）：{ex.Message}");
        }

        try
        {
            _configRepo = new ConfigRepository();
            _config = await _configRepo.LoadAsync();
            CollectLoadNotice(_configRepo.LastLoadNotice);
            if (NormalizeBlacklist(_config))
            {
                await _configRepo.SaveAsync(_config);
                Logger.Info("已持久化规范化后的黑名单");
            }
   // 加载 Data/styles.json（外部风格配置）；文件缺失则导出内置默认，损坏则备份并回退内置
            StyleCatalogService.Initialize();

   // 旧风格 Id（改名前的 paper/obsidian/…）就地升级成新 Id 并落盘
            if (NormalizeStyleIds(_config))
            {
                await _configRepo.SaveAsync(_config);
            }
            Logger.Info("配置加载完成");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "配置加载失败，使用默认配置");

   // 读不出来的配置不能直接丢：先原样留底，再用默认配置启动并明确告知用户。
   // 否则下一次保存就会用默认值覆盖掉用户唯一的配置文件。
            string? kept = TryKeepUnreadableFile(AppDataLocations.ConfigFile);
            _config = new AppConfig();
            CollectLoadNotice(kept is null
                ? "配置文件无法读取，已用默认配置启动（原文件未能留底，请尽快备份 Data 目录）。详情见日志。"
                : $"配置文件无法读取，已用默认配置启动；原文件已留底为 {System.IO.Path.GetFileName(kept)}。详情见日志。");
        }

   // 按配置应用弹框界面色调（深浅两套语义色板；动作面板/轮盘菜单不受影响）
        UiTheme.Initialize(_config.UiTheme);

   // 记住启动时生效的网格行列（后续判断“设置里改了行列”的基准）
        _appliedPanelRows = _config.PanelRows;
        _appliedPanelColumns = _config.PanelColumns;

        try
        {
            _pageRepo = new PageRepository();
            _workspacePersistence = new WorkspacePersistence(
                _pageRepo, _configRepo, () => _globalPage, () => _config,
                RefreshActionHotkeys, ReportSaveFailure);
            var pages = await _pageRepo.LoadAllAsync();
            foreach (string notice in _pageRepo.LoadNotices)
            {
                CollectLoadNotice(notice);
            }

            if (pages.Count == 0)
            {
                _globalPage = SeedData.CreateDefaultPage();
                await _pageRepo.SaveAsync(_globalPage, _config.EnableAutoBackup, _config.MaxBackups);
                _config.DefaultPageId = _globalPage.Id;
                await _configRepo.SaveAsync(_config);
                Logger.Info("已生成默认动作页");
            }
            else
            {
                _globalPage = pages.FirstOrDefault(p => p.Id == _config.DefaultPageId) ?? pages[0];
            }

            _allPages = pages;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "动作页加载失败");

   // 单个页面的 JSON 损坏已在仓储层留底并逐个处理过；走到这里说明是目录级的读取故障，
   // 一页都没读到时不能带着 null 页面继续启动（后续面板 / 编辑器会空引用）——交给启动保护，提示后退出。
            throw new InvalidOperationException("动作页加载失败：" + ex.Message, ex);
        }


   // 注册动作模块 + 把引擎诊断接到文件日志。
        _registry = new ModuleRegistry();
        ModuleRegistrar.RegisterAll(_registry);
        EngineTrace.Sink = Logger.Info;

   // 数据维护（回收站 / 导入导出 / 配置备份恢复）服务。
        _recycleBin = new RecycleBinService();
        _recycleBin.Load();
        CollectLoadNotice(_recycleBin.LastLoadNotice);
        _dataMaint = new DataMaintenanceService();

        _tray = new WinFormsTrayService();
        _tray.SettingsClicked += (_, _) => OpenSettings();
        _tray.ExitClicked += (_, _) => Shutdown();
        _tray.ExportClicked += (_, _) => OnExportClicked();
        _tray.ImportClicked += (_, _) => OnImportClicked();
        _tray.RecycleBinClicked += (_, _) => OnRecycleBinClicked();
        _tray.BackupClicked += (_, _) => OnBackupClicked();
        _tray.RestoreClicked += (_, _) => OnRestoreClicked();
        _tray.StopActionsClicked += (_, _) => EmergencyStopAll();
        _tray.FloatingButtonsClicked += (_, _) => OpenFloatingManager();
        _tray.Show();

   // 组合动作的 Notify 模块 → 托盘气泡提示。
   // 注入路径列表浮层宿主，使面板 / 轮盘 / 热键 / 自动运行共用同一套展开逻辑。
   // 同样注入文本列表浮层宿主（多项文本的「文本列表」动作）。
        _folderListPresenter = new FolderListPresenter(() => _config);
        _textListPresenter = new TextListPresenter(() => _config);
        _launcher = new ActionLauncher(_registry, msg => _tray.ShowBalloon("RotoPad", msg),
            _folderListPresenter, _textListPresenter);

   // 自动运行 + 事件触发引擎（设计文档 §3.7 / §11）。
        StartAutomation(runStartupTasks: true);

        _mouseHook = new LowLevelMouseHook();
        _mouseHook.MouseEvent += OnMouseEvent;

        _hotkeyHost = new MessageWindow();
        var hwnd = _hotkeyHost.GetHandle();
        _hotkey = new GlobalHotkeyService(hwnd);
        _hotkey.HotkeyPressed += OnHotkeyPressed;

   // 历史数据里可能残留「Position ≥ 网格容量」的动作
   //（典型来源：把面板从 5×5 改成 5×4，容量 25→20，原来第 20 格的动作就落到网格外）。
   // 面板只渲染 0..容量-1，这类动作会彻底看不见；分组管理又会把它塞进“第一个空位”看着像往前跳。
   // 启动时静默修正一次并落盘，让两个视图口径一致。
   // 把「最近一个外部前台窗口」暴露给编辑器等 UI 层（调试运行时把输入发回该窗口，
   // 而不是编辑器自己 —— 否则「获取选中文本」的 Ctrl+C 会打在编辑器上，拿不到任何选中文本）。
        InputTargetBridge.LastExternalForeground = () =>
        {
            var h = _lastExternalForegroundHwnd;
            return h != IntPtr.Zero && NativeMethods.IsWindow(h) ? h : IntPtr.Zero;
        };

   // 再暴露一个「此刻的前台（且不是我方窗口）」——
   // 编辑器调试运行在没记住外部窗口时用倒计时兜底，倒计时结束时问这一次即可拿到用户切过去的程序。
        InputTargetBridge.CurrentExternalForeground = () =>
        {
            var fg = NativeMethods.GetForegroundWindow();
            return fg != IntPtr.Zero && !IsOwnProcessWindow(fg) ? fg : IntPtr.Zero;
        };

   // 前台窗口采样器 —— 让「最近用过的外部窗口」始终是 0.5 秒内的真实值，
   // 而不是「上一次按鼠标时」的老窗口（取词老发错窗口的根因）。
        StartForegroundSampler();

   // ★ 必须放在 _hotkey 建好之后：RelayoutSlotsForGrid 会 SavePageAsync → RefreshActionHotkeys。
        var startupRepair = RelayoutSlotsForGrid(notify: false);

   // 只修正位置（不换分组）时静默；但如果真把动作搬到了别的分组，必须说出来 ——
   // 否则用户下次启动会突然发现“有些动作不在这页了”。
        if (startupRepair.Moved > 0)
        {
            ToastService.Show(
                $"启动检查：{startupRepair.Moved} 个动作放不进 {_config.PanelRows}×{_config.PanelColumns} 网格，" +
                $"已移到「{string.Join("」「", startupRepair.Targets.Select(t => t ?? "默认"))}」",
                ToastType.Warning, 4200);
        }

   // 上下文动作页（按前台进程自动切换分组）
        _contextSvc = new ContextPageService();
        _contextSvc.SetRules(_config.ContextPages);
        _contextSvc.ContextChanged += OnContextChanged;
        _contextSvc.Start();

   // 悬浮动作按钮——从配置重建常驻桌面按钮。
        RebuildFloatingButtons();

   // 文本指令（全局键盘钩子监听 + 匹配触发动作）
        _textCmd = new TextCommandService();
        _textCmd.CommandMatched += OnTextCommandMatched;
        _textCmd.SetCommands(_config.TextCommands, _config.ActivationChar);
        _textCmd.SetEnabled(_config.TextCommandEnabled);

        ApplyTrigger();
        ApplyCtrlActivatePanel();
        ApplyStartupWithWindows(_config.StartWithWindows);
        Logger.Info("启动完成，触发方式=" + _config.Trigger);
        ShowStartupNotices();

   // 启动后延迟自动检查更新（仅提醒，不自动下载/安装；可在 设置 → 关于 关闭）
        _ = AutoCheckUpdatesOnStartupAsync();

   // 空闲时预热轮盘常驻窗口（离屏待机 + 首帧），避免呼出时创建分层窗口的轻微停顿
        if (_config.RadialMenuEnabled)
        {
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    WarmRadialWindow();
                }
                catch (Exception ex)
                {
                    Logger.Warn($"预热轮盘窗口失败：{ex.Message}");
                }
            }));
        }

   // ===== 临时诊断（用完即删）：--editor-smoke =====
   // 用**真实编辑器窗口 + 真实 RunAsync**跑一遍取词链路（外部目标是真的记事本）。
        if (e.Args.Any(a => string.Equals(a, "--editor-smoke", StringComparison.OrdinalIgnoreCase)))
        {
            _ = Dispatcher.InvokeAsync(async () => await RunEditorSmokeAsync(),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

    }

    /// <summary>诊断用：在可视树里找第一个指定类型的子元素。</summary>
    private static T? FindFirst<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        if (root is T hit)
        {
            return hit;
        }

        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            var found = FindFirst<T>(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

   /// <summary>临时诊断：真实编辑器里跑「获取选中文本 → Toast → 运行脚本」。</summary>
    private async Task RunEditorSmokeAsync()
    {
        System.Diagnostics.Process? np = null;
        ComboEditorWindow? win = null;
        try
        {
   // 1) 真实外部目标：记事本 + 一段文字，然后 Ctrl+A 选中
            string file = System.IO.Path.Combine(AppDataLocations.BaseDir, "editor-smoke.txt");
            System.IO.File.WriteAllText(file, "搜索 关键字 smoke-12345", System.Text.Encoding.UTF8);
            np = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("notepad.exe", "\"" + file + "\"") { UseShellExecute = true });
            await Task.Delay(1500);
            np?.Refresh();
            IntPtr npHwnd = np?.MainWindowHandle ?? IntPtr.Zero;
            Logger.Info($"[Smoke] 记事本 hwnd=0x{npHwnd.ToInt64():X}");
            KeyboardSimulator.SendKeys(npHwnd, "^a");
            await Task.Delay(400);

   // 2) 真实编辑器窗口 + 真实 VM（与界面上「编辑组合动作」完全同一条路）
            var action = new ComboAction { Name = "editor-smoke" };
            action.Steps.Add(new Step { Module = "GetSelectedText" });
            action.Steps.Add(new Step
            {
                Module = "Toast",
                Params = new Dictionary<string, string>
                {
                    ["message"] = "$$=取到：{text}", ["type"] = "Info", ["duration"] = "2000"
                }
            });

            string outFile = System.IO.Path.Combine(AppDataLocations.BaseDir, "editor-smoke-out.txt");
            action.Steps.Add(new Step
            {
                Module = "RunScript",
                Params = new Dictionary<string, string>
                {
                    ["engine"] = "cmd",
                    ["script"] = "echo @text> \"" + outFile + "\"",
                    ["captureOutput"] = "true"
                }
            });

            var vm = new ComboEditorViewModel(_globalPage!, action, _registry);
            vm.PersistAsync = () => SavePageAsync();
            win = new ComboEditorWindow(vm);
            win.Show();
            await Task.Delay(700);
            FocusHelper.TrySetForeground(new System.Windows.Interop.WindowInteropHelper(win).Handle);
            await Task.Delay(500);
            Logger.Info($"[Smoke] 运行前：编辑器前台={NativeMethods.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(win).Handle}，记忆外部=0x{_lastExternalForegroundHwnd.ToInt64():X}");

   // 3) 等同于点「▶ 运行」
            await vm.RunAsync();

            Logger.Info("[Smoke] 运行日志：" + string.Join(" ｜ ", vm.RunLog));

   // 4) 步骤 2：模拟用户的用法 —— 在编辑器**自己的文本框**里选中文字，然后把焦点交给按钮再运行
            var box = FindFirst<System.Windows.Controls.TextBox>(win);
            if (box is not null)
            {
                box.Text = "编辑器内选中 E1";
                box.Focus();
                box.SelectAll();
                await Task.Delay(250);
                FindFirst<System.Windows.Controls.Button>(win)?.Focus();   // 等价于点了「运行」按钮
                await Task.Delay(250);
                Logger.Info($"[Smoke][编辑器内] 选区 SelectedText=「{box.SelectedText}」");
                await vm.RunAsync();
                Logger.Info("[Smoke][编辑器内] 运行日志：" + string.Join(" ｜ ", vm.RunLog));
            }
            else
            {
                Logger.Info("[Smoke][编辑器内] 没找到文本框，跳过");
            }

   // 5) 步骤 3：模拟用户的问题 —— 编辑器里选过一次后，切到别的程序选中别的文字再跑
            if (np is not null && npHwnd != IntPtr.Zero)
            {
                Logger.Info($"[Smoke][切换外部] 编辑器 IsActive={win.IsActive}（预期 False，此时不该用编辑器里的旧选区）");
                FocusHelper.TrySetForeground(npHwnd);
                await Task.Delay(400);
                KeyboardSimulator.SendKeys(npHwnd, "^a");
                await Task.Delay(300);
                Logger.Info($"[Smoke][切换外部] 运行前记录的外部窗口=0x{_lastExternalForegroundHwnd.ToInt64():X}");

                await vm.RunAsync();
                Logger.Info("[Smoke][切换外部] 运行日志：" + string.Join(" ｜ ", vm.RunLog));
            }

   // 6) 步骤 4：**关掉编辑器**再跑（用户报告：关掉后运行动作还是返回“搜索”）
            win.Close();
            win = null;
            await Task.Delay(500);
            Logger.Info($"[Smoke][关闭后] 编辑器内选区回调已清空={RotoPad.App.Infrastructure.InputTargetBridge.OwnWindowSelection is null}，" +
                        $"外部窗口=0x{_lastExternalForegroundHwnd.ToInt64():X}");
            await vm.RunAsync();
            Logger.Info("[Smoke][关闭后] 运行日志：" + string.Join(" ｜ ", vm.RunLog));
            Logger.Info($"[Smoke] 运行后：编辑器已关闭=True，前台=0x{NativeMethods.GetForegroundWindow().ToInt64():X}");
            Logger.Info($"[Smoke] 输出文件存在={System.IO.File.Exists(outFile)}，内容={(System.IO.File.Exists(outFile) ? System.IO.File.ReadAllText(outFile).Trim() : "<无>")}");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "[Smoke] 失败");
        }
        finally
        {
            try { win?.Close(); } catch { /* 忽略 */ }
            try { np?.Kill(); } catch { /* 忽略 */ }
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Logger.Info("RotoPad 退出");

   // 先把在途动作/C# 脚本宿主取消并结束，避免主进程退出后子进程仍锁定 RotoPad.exe/RotoPad.dll 导致更新覆盖失败
        try
        {
            int cancelled = (_launcher?.CancelAll() ?? 0) + ViewModels.ComboEditorViewModel.CancelAllRuns();
            if (cancelled > 0) Logger.Info($"退出前已取消 {cancelled} 个在途动作");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出前取消在途动作失败");
        }

        try
        {
            _radial?.Close();
            _radial = null;
        }
        catch { /* 退出时忽略 */ }

   // 退出前先移除托盘图标（Visible=false → Dispose），避免图标残留到鼠标悬停才消失。
        try
        {
            (_tray as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放托盘图标失败");
        }

        try
        {
            _mouseHook?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放鼠标钩子失败");
        }

        try
        {
            _overlayKeyHook?.Dispose();
            _overlayKeyHook = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放浮层键盘钩子失败");
        }

        try
        {
            StopAutomation();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放自动运行/事件触发引擎失败");
        }

        try
        {
            _contextSvc?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放上下文动作页服务失败");
        }

        try
        {
            _textCmd?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放文本指令服务失败");
        }

        try
        {
            _floatingButtons?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放悬浮按钮管理器失败");
        }

        try
        {
            StopCtrlHook();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出时释放 Ctrl 键盘钩子失败");
        }

   // ReleaseMutex 只能由获取锁的线程调用；WPF 关闭时 OnExit 可能运行在
   // 非拥有线程上（如 Dispatcher 关闭回调线程），此时 ReleaseMutex 会抛
   // ApplicationException。用 try-catch 兜底，Dispose 仍会释放 OS 句柄。
   // 退出前先等在途的保存落盘，再刷日志——此前进程可能在 JSON 写到一半时退出。
        WaitPendingSaves();
        try
        {
            bool flushed = DataBackupService.FlushPendingAsync(Math.Max(1, _config?.MaxBackups ?? 10))
                .Wait(TimeSpan.FromSeconds(5));
            if (!flushed) Logger.Warn("退出前自动备份补拍未完成（超时）");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "退出前自动备份补拍失败");
        }

        Logger.Flush(TimeSpan.FromSeconds(2));

        try { _singleInstanceMutex?.ReleaseMutex(); }
        catch (ApplicationException) { /* 非拥有线程，忽略 */ }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void ApplyTrigger()
    {
   // 重装/停止钩子前先把指针手势状态机复位：否则若恰好在按住期间保存设置/重装钩子，
   // 抬起事件会丢失，_radialArmed 残留，之后鼠标一动就突然弹出轮盘。
        ResetPointerGestureState("重新应用触发设置");

        _mouseHook.Stop();
        _hotkey.UnregisterAll();
        _actionHotkeyIds.Clear();

   // 鼠标钩子：开机宽限期内暂不安装。根因——开机自启时 Explorer/输入系统仍在初始化，
   // 此时安装全局低级鼠标钩子会与 Shell 的输入初始化相互干扰，导致钩子处于异常状态
   //（表现为：文件右键变桌面菜单、轮盘状态机卡死；而手动退出重开因系统已稳则正常）。
   // 故仅在系统已就绪(_gestureReady)时才安装；开机首次由 StartGestureGracePeriod 就绪后安装。
        if (_gestureReady)
        {
            _mouseHook.Start();
        }

        if (_config.Trigger is TriggerType.Hotkey or TriggerType.Both)
        {
            if (!string.IsNullOrWhiteSpace(_config.Hotkey))
            {
                RegisterHotkeyWithDiagnostics(_config.Hotkey, HotkeyEntryKind.Panel, "面板呼出", null);
            }
        }

   // 轮盘菜单热键：独立于面板触发，可同时生效。
        if (_config.RadialMenuEnabled && !string.IsNullOrWhiteSpace(_config.RadialMenuHotkey))
        {
            RegisterHotkeyWithDiagnostics(_config.RadialMenuHotkey, HotkeyEntryKind.RadialMenu, "轮盘菜单", null);
        }

   // 上下文右键菜单热键：独立于面板 / 轮盘，可同时生效。
        if (_config.ContextMenu.Enabled
            && _config.ContextMenu.Trigger == ContextMenuTriggerType.Hotkey
            && !string.IsNullOrWhiteSpace(_config.ContextMenu.Hotkey))
        {
            RegisterHotkeyWithDiagnostics(_config.ContextMenu.Hotkey, HotkeyEntryKind.ContextMenu, "上下文菜单", null);
        }

   // 全局动作搜索启动器热键：独立于面板 / 轮盘 / 上下文菜单，可同时生效。
        if (_config.LauncherEnabled && !string.IsNullOrWhiteSpace(_config.LauncherHotkey))
        {
            RegisterHotkeyWithDiagnostics(_config.LauncherHotkey, HotkeyEntryKind.Launcher, "动作搜索启动器", null);
        }

   // 「黑名单设置」热键：按下直接打开 设置 → 黑名单（默认未绑定，由热键一览设置）。
        if (!string.IsNullOrWhiteSpace(_config.BlacklistHotkey))
        {
            RegisterHotkeyWithDiagnostics(_config.BlacklistHotkey, HotkeyEntryKind.Blacklist, "黑名单设置", null);
        }

   // 「紧急停止」热键：取消所有正在执行的动作（循环中的组合动作、等待中的脚本进程）。
        if (!string.IsNullOrWhiteSpace(_config.EmergencyStopHotkey))
        {
            RegisterHotkeyWithDiagnostics(_config.EmergencyStopHotkey, HotkeyEntryKind.EmergencyStop, "紧急停止", null);
        }

   // 重新登记全部“动作级”全局快捷键（配置/设置变更后必须刷新）。
        RefreshActionHotkeys();

        Logger.Info("已应用触发方式=" + _config.Trigger);

   // 区分"开机自启"与"手动启动"：宽限期只为开机场景设计——开机自启时 Explorer/输入系统
   // 可能仍在初始化，须延迟安装钩子；手动重启时系统早已稳定，应立即安装、零延迟可用。
   // 用系统已开机毫秒数判断：开机自启是登录即启动，uptime 必然很小；手动启动通常发生在
   // 系统运行很久之后，uptime 远大于阈值。两者可可靠区分。
        const long bootScenarioThresholdMs = 120_000; // 系统开机 120 秒内视为开机自启场景
        long uptimeMs = Environment.TickCount64;
        if (uptimeMs < bootScenarioThresholdMs)
        {
   // 开机自启：延迟安装钩子，等待 Shell 完全就绪
            StartGestureGracePeriod();
        }
        else
        {
   // 手动启动：系统已稳定，立即安装钩子并启用手势，无需等待
            _graceStarted = true;   // 标记已处理，避免设置变更二次触发宽限期
            _gestureReady = true;
            _mouseHook.Start();
            EnsureRadialWatchdog();
            Logger.Info($"非开机场景（系统已运行 {uptimeMs / 1000}s），鼠标钩子立即安装，轮盘手势立即可用");
        }
    }

   // ---- 单击 Ctrl 激活面板 ----
   /// <summary>根据配置开关启动/停止「单击 Ctrl 激活面板」专用键盘钩子（热切换，无需重启）。</summary>
    private void ApplyCtrlActivatePanel()
    {
        if (_config.CtrlActivatePanel)
        {
            StartCtrlHook();
        }
        else
        {
            StopCtrlHook();
        }
    }

    /// <summary>
    /// 面板/轮盘刻意不抢占前台焦点（否则 SendKeys/SendText 会打错窗口），
    /// 因此非激活时收不到 WPF 的 PreviewKeyDown。这里仅在浮层显示期间挂一个轻量
    /// 键盘钩子，把 Esc / 轮盘数字选择交给窗口已有的 HandleOverlayKey 入口；
    /// 浮层自身激活时放行给 WPF，避免同一按键处理两次。
    /// </summary>
    private void UpdateOverlayKeyboardHook()
    {
        bool shouldListen = _radialOpen || (_panel?.IsVisible ?? false);
        try
        {
            if (shouldListen)
            {
                if (_overlayKeyHook is null)
                {
                    _overlayKeyHook = new LowLevelKeyboardHook();
                    _overlayKeyHook.RawKeyDownFilter = HandleOverlayVirtualKey;
                }

                _overlayKeyHook.Start();
            }
            else
            {
                _overlayKeyHook?.Stop();
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "更新浮层键盘路由失败");
        }
    }

    private bool HandleOverlayVirtualKey(uint vk)
    {
        if (IsChordModifierDown()) return false;

        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk);
        if (_radialOpen && _radial is not null && !_radial.IsActive)
        {
            if (_radial.HandleOverlayKey(key)) return true;
        }

   // 仅当本应用没有其它窗口处于激活态时才把 Esc 路由给非激活面板；
   // 否则用户在设置/分组管理/分组管理器/动作编辑器里按 Esc 会误取消钉住。
        if (vk == 0x1B && _panel is not null && _panel.IsVisible && !_panel.IsActive && !IsOtherRotoPadWindowActive())
        {
            return _panel.HandleOverlayKey(System.Windows.Input.Key.Escape);
        }

        return false;
    }

    private static bool IsChordModifierDown()
    {
        foreach (uint vk in new[]
                 {
                     NativeMethods.VK_CONTROL, NativeMethods.VK_MENU,
                     NativeMethods.VK_SHIFT, NativeMethods.VK_LWIN, NativeMethods.VK_RWIN
                 })
        {
            if ((NativeMethods.GetAsyncKeyState((int)vk) & 0x8000) != 0) return true;
        }

        return false;
    }

    private void StartCtrlHook()
    {
        if (_ctrlHook is not null)
        {
            return; // 已在运行
        }

        _ctrlHook = new LowLevelKeyboardHook();
        _ctrlHook.RawKey += OnCtrlRawKey;
        _ctrlHook.Start();
        Logger.Info("已安装「单击 Ctrl 激活面板」键盘钩子");
    }

    private void StopCtrlHook()
    {
        if (_ctrlHook is null)
        {
            return;
        }

        _ctrlHook.RawKey -= OnCtrlRawKey;
        _ctrlHook.Dispose();
        _ctrlHook = null;
        _ctrlTapArmed = false;
        Logger.Info("已卸载「单击 Ctrl 激活面板」键盘钩子");
    }

   /// <summary>
   /// 监听原始按键，识别「单击 Ctrl」：按下 Ctrl 期间若没有按下任何其它键，抬起 Ctrl 即切换面板。
   /// 与文本指令钩子解耦——即使文本指令被禁用，本功能仍可用。
   /// 钩子回调运行在 UI 线程，故内部尽量轻量；切换面板通过 Dispatcher 异步执行，避免阻塞输入。
   /// </summary>
    private void OnCtrlRawKey(uint vk, bool isDown)
    {
        try
        {
            if (!_config.CtrlActivatePanel)
            {
                return;
            }

            bool isCtrl = vk == NativeMethods.VK_CONTROL
                          || vk == NativeMethods.VK_LCONTROL
                          || vk == NativeMethods.VK_RCONTROL;

            if (isDown)
            {
   // 再次按下 Ctrl 保持 armed；按下任何其它键（含其它修饰键）都取消本次判定。
                _ctrlTapArmed = isCtrl;
            }
            else
            {
                if (!isCtrl)
                {
                    return;
                }

                if (!_ctrlTapArmed)
                {
   // 例如 Ctrl+其它键组合中抬起 Ctrl：本次不算「单击 Ctrl」，不触发。
                    _ctrlTapArmed = false;
                    return;
                }

                _ctrlTapArmed = false;

   // 面板已可见 → 直接收起（不受黑名单/全屏限制，方便随时关闭）。
                if (_panel is not null && _panel.IsVisible)
                {
                    Dispatcher.InvokeAsync(TogglePanel);
                    return;
                }

   // 面板未可见 → 在光标处校验黑名单/全屏，命中则不打断当前程序。
                NativeMethods.GetCursorPos(out var pt);
                var cursor = new System.Drawing.Point(pt.x, pt.y);
                if (IsBlacklisted(cursor))
                {
                    Logger.Info("Ctrl 轻点命中黑名单/全屏，已忽略面板呼出");
                    return;
                }

                Dispatcher.InvokeAsync(TogglePanel);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ctrl 轻点检测异常（已忽略）");
        }
    }

   /// <summary>
   /// 精确等待 Shell（桌面 + 任务栏）初始化完成后再启用轮盘手势。
   /// 开机自启时 Shell/Explorer 尚未完全就绪，此时拦截右键事件会导致：
   /// 文件右键变桌面背景菜单、手势状态机卡死等异常。
   /// 固定延迟不可靠（慢机器 Explorer 初始化可能超过 5 秒），改为轮询 Shell 窗口信号：
   ///   - Shell_TrayWnd（任务栏）存在 → Shell 大部分已就绪
   ///   - Progman 下的 SysListView32（桌面图标列表）存在 → 文件右键上下文菜单可用
   /// 两者都满足才认为 Shell 就绪。最多等 30 秒，超时则强制启用（兼容非标准 Shell）。
   /// 设置变更触发的 ApplyTrigger 不会重复调用（由调用方保证只首次调用）。
   /// </summary>
    private void StartGestureGracePeriod()
    {
        if (_graceStarted)
        {
            return; // 已启动过（如设置变更二次调用 ApplyTrigger），不重复等待
        }
        _graceStarted = true;
        _gestureReady = false;
        EnsureRadialWatchdog();
        Logger.Info("轮盘手势宽限期启动：暂不安装鼠标钩子，等待系统完全就绪...");

   // 在后台线程轮询：需"连续稳定通过"且"总等待达下限"才认为系统就绪，避免 Shell 窗口虽已
   // 创建、但 Explorer 主线程仍在加载 Shell 扩展（文件上下文菜单尚未可用）时被误判为就绪。
        System.Threading.Tasks.Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int stable = 0;
            const int minStable = 4;   // 连续 4 次(约4秒)持续响应才认为稳定
            const int pollMs = 1000;   // 每 1 秒检测一次
            const int minDelayMs = 12000;   // 总等待下限 12 秒（覆盖 Shell 扩展加载）
            const int maxDelayMs = 40000;   // 上限 40 秒，超时强制启用（兼容非标准 Shell）

            bool ready = false;
            while (sw.ElapsedMilliseconds < maxDelayMs)
            {
                bool shellReady = IsShellDesktopReady();
                Logger.Info($"[宽限期] t={sw.ElapsedMilliseconds}ms shellReady={shellReady} stable={stable}");
                if (shellReady)
                {
                    stable++;
                }
                else
                {
                    stable = 0;
                }

                if (stable >= minStable && sw.ElapsedMilliseconds >= minDelayMs)
                {
                    ready = true;
                    break;
                }
                await System.Threading.Tasks.Task.Delay(pollMs);
            }

            _gestureReady = true;
   // ★ 关键：系统就绪后再安装鼠标钩子（必须回到 UI 线程，低级别钩子回调需消息循环）。
   // 这正是"开机自启异常、手动重启正常"的根因——开机过早安装钩子与 Explorer 输入初始化冲突。
            this.Dispatcher.Invoke(() => _mouseHook.Start());
            Logger.Info($"系统已就绪，鼠标钩子已安装，轮盘手势启用（{(ready ? "Shell 已就绪" : "等待超时强制启用")}）");
        });
    }

   /// <summary>
   /// 防御性看门狗：定期复位卡死的轮盘手势状态。开机期若因异常事件导致 _radialArmed/
   /// _radialShowing 标记卡住（无对应抬起事件），会让后续所有右/中键交互失效。此定时器
   /// 仅在校验到"标记与真实状态矛盾"时才复位，正常交互不受影响。
   /// </summary>
    private void EnsureRadialWatchdog()
    {
        if (_radialWatchdog is not null)
        {
            return;
        }
        _radialWatchdog = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _radialWatchdog.Tick += (_, _) =>
        {
   // 标记"显示中"但轮盘窗口实际不可见 → 状态机卡死，复位
            if (_radialShowing && (_radial is null || !_radial.IsVisible))
            {
                _radialShowing = false;
            }
   // 已 armed 但轮询定时器未运行（未真正在等待手势）→ 复位
            if (_radialArmed && (_radialPollTimer is null || !_radialPollTimer.IsEnabled))
            {
                _radialArmed = false;
            }
   // 鼠标手势状态机看门狗：标记与真实状态矛盾时复位
            if (_gestureDrawing && (_gestureTrail is null || !_gestureTrail.IsVisible))
            {
                _gestureDrawing = false;
            }
            if (_gestureArmed && (_gesturePollTimer is null || !_gesturePollTimer.IsEnabled))
            {
                _gestureArmed = false;
            }

   // 中键手势状态机看门狗。若 _middlePending 长时间未复位（远超 200ms 按住阈值，
   // 疑似“抬起”事件丢失），强制复位，避免中键呼出面板永久失效。正常长按 ≤200ms 不会触发。
            if (_middlePending && (System.Diagnostics.Stopwatch.GetTimestamp() - _middleDownTick) > TimeSpan.FromSeconds(3).Ticks)
            {
                _middlePending = false;
                _middleHeld = false;
                Logger.Warn("中键手势状态复位（疑似抬起事件丢失）");
            }

   // armed 但触发键早已松开（抬起事件丢失/钩子被系统卸载）→ 复位。
   // 否则轮询会一直活着，之后随便移动鼠标超过 14px 就会“凭空弹出轮盘”。
            if (_radialArmed && !_radialShowing)
            {
                double armedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _radialArmedTick)
                                 * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                int vk = TriggerButtonToVk(_config.Radial.TriggerButton);
                bool stillDown = vk != 0 && (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
                if (armedMs > 15000 || (armedMs > 500 && vk != 0 && !stillDown))
                {
                    ResetPointerGestureState($"轮盘 armed {armedMs:F0}ms 后触发键已松开（疑似抬起事件丢失）");
                }
            }

   // 冷启动卡顿会让低级鼠标钩子回调超时被系统静默卸载（Windows 的 LowLevelHooksTimeout）。
   // 对比「光标是否移动」与「钩子最后回调时间」：光标动了但钩子很久没回调 → 判失效并重装。
            if (_gestureReady && _mouseHook is not null && NativeMethods.GetCursorPos(out var hcur))
            {
                var curPt = new System.Drawing.Point(hcur.x, hcur.y);
                bool moved = _hasHookCheckPos && curPt != _lastHookCheckPos;
                _lastHookCheckPos = curPt;
                _hasHookCheckPos = true;
                if (moved)
                {
                    long nowTick = System.Diagnostics.Stopwatch.GetTimestamp();
                    double sinceEventMs = (nowTick - _mouseHook.LastEventTick)
                                          * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    double sinceReinstallMs = _lastHookReinstallTick == 0
                        ? double.MaxValue
                        : (nowTick - _lastHookReinstallTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (sinceEventMs > 2500 && sinceReinstallMs > 10000)
                    {
                        Logger.Warn($"鼠标钩子疑似失效（光标已移动但 {sinceEventMs:F0}ms 未收到任何鼠标事件），重新安装");
                        ResetPointerGestureState("重新安装鼠标钩子");
                        _mouseHook.Stop();
                        _mouseHook.Start();
                        _lastHookReinstallTick = nowTick;
                    }
                }
            }
        };
        _radialWatchdog.Start();
    }

   /// <summary>轮盘触发鼠标键 → 虚拟键码（给 GetAsyncKeyState 查物理按下状态用）。</summary>
    private static int TriggerButtonToVk(RadialTriggerButton btn) => btn switch
    {
        RadialTriggerButton.Left => 0x01,   // VK_LBUTTON
        RadialTriggerButton.Right => 0x02,   // VK_RBUTTON
        RadialTriggerButton.Middle => 0x04, // VK_MBUTTON
        RadialTriggerButton.X1 => 0x05,   // VK_XBUTTON1
        RadialTriggerButton.X2 => 0x06,   // VK_XBUTTON2
        _ => 0
    };

   /// <summary>
   /// 复位轮盘与鼠标手势的状态机（不动配置）。用于：重装/停止钩子、看门狗发现抬起丢失、
   /// 钩子被系统卸载后重新安装 —— 这些场景下残留的 armed/showing 会让鼠标一动就“凭空弹出轮盘”。
   /// </summary>
    private void ResetPointerGestureState(string reason)
    {
        bool hadAny = _radialArmed || _radialShowing || _gestureArmed || _gestureDrawing;
        _radialShowing = false;
        _radialArmed = false;
        StopRadialPoll();
        _radialTimeoutTimer?.Stop();
        _radialOpen = false;
        DismissRadialWindow();
        _gestureArmed = false;
        _gestureDrawing = false;
        StopGesturePoll();
        HideGestureTrail();
        if (hadAny)
        {
            Logger.Warn($"已复位指针手势状态（{reason}）");
        }
    }

   /// <summary>
   /// 精确判断 Shell 桌面是否已完全初始化：
   /// 任务栏（Shell_TrayWnd）存在 + 桌面图标列表（Progman 下的 SysListView32）存在。
   /// 这是文件右键上下文菜单可用的前置条件。
   /// </summary>
    private static bool IsShellDesktopReady()
    {
   // 1. 任务栏（Shell_TrayWnd）：在桌面与上下文菜单处理器注册之后才创建
        IntPtr tray = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !NativeMethods.IsWindowVisible(tray))
        {
            return false;
        }

   // 2. 桌面图标列表（SysListView32）：Progman → SHELLDLL_DefView → SysListView32
   //    这是实际处理桌面文件右键菜单的窗口。
        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
        {
            return false;
        }

        IntPtr listView = IntPtr.Zero;
        NativeMethods.EnumChildWindows(progman, (hwnd, _) =>
        {
            var sb = new System.Text.StringBuilder(256);
            NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
            if (sb.ToString() == "SysListView32")
            {
                listView = hwnd;
                return false; // 找到即停止枚举
            }
            return true;
        }, IntPtr.Zero);

        if (listView == IntPtr.Zero)
        {
            return false;
        }

   // 3. 关键：仅"窗口存在"不足以代表 Shell 已就绪——Explorer 初始化期间桌面线程
   //    会短暂挂起（加载 Shell 扩展），此时文件上下文菜单尚未可用。用
   //    SendMessageTimeout(SMTO_ABORTIFHUNG) 探测桌面线程是否已空闲响应消息：
   //    挂起则立即失败，空闲则成功。能响应才说明 Shell 真正初始化完成。
   // 3. 关键：仅"窗口存在"不足以代表 Shell 已就绪——Explorer 初始化期间主线程会短暂
   //    挂起（加载 Shell 扩展），此时文件上下文菜单尚未可用。用 SendMessageTimeout
   //    (SMTO_ABORTIFHUNG) 探测"任务栏"窗口所属线程（即 Explorer 主线程）是否已空闲响应：
   //    挂起则立即失败，空闲则成功。能响应才说明 Explorer 主线程真正初始化完成。
        return IsWindowResponsive(tray);
    }

   /// <summary>
   /// 探测指定窗口所属线程是否已空闲响应消息（未挂起）。Explorer 初始化/加载 Shell 扩展
   /// 时主线程会短暂阻塞，SMTO_ABORTIFHUNG 使 SendMessageTimeout 立即失败；线程空闲时成功。
   /// 这是判断"Shell 是否真正初始化完成"的精确信号。
   /// </summary>
    private static bool IsWindowResponsive(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }
        UIntPtr result;
        IntPtr ret = NativeMethods.SendMessageTimeout(
            hwnd,
            NativeMethods.WM_NULL,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_NOTIMEOUTIFNOTHUNG,
            500,
            out result);
        return ret != IntPtr.Zero;
    }

   /// <summary>
   /// 注销并重新登记默认页中所有“带 Hotkey 的动作”。
   /// 仅操作 _actionHotkeyIds 记录的动作热键，不动面板热键。
   /// </summary>
    private void RefreshActionHotkeys()
    {
        foreach (var id in _actionHotkeyIds)
        {
            _hotkey.Unregister(id);
        }

        _actionHotkeyIds.Clear();
        if (_globalPage is null)
        {
            return;
        }

        foreach (var action in _globalPage.Actions)
        {
            if (string.IsNullOrWhiteSpace(action.Hotkey))
            {
                continue;
            }

            int id = RegisterHotkeyWithDiagnostics(action.Hotkey, HotkeyEntryKind.Action, $"动作：{action.Name}", action.Id, action);
            if (id >= 0)
            {
                _actionHotkeyIds.Add(id);
            }
        }

        Logger.Info($"已登记动作级快捷键 {_actionHotkeyIds.Count} 个");

   // 扩展热键（页级入口）与动作热键在同一时机刷新，避免遗漏任何刷新点。
        RefreshExtendedHotkeys();
    }

   /// <summary>
   /// 注销并重新登记全部动作页的「扩展热键」入口（两段式扩展模式的第一段）。
   /// 遍历已加载的全部动作页（含上下文页），注册其 ExtendedHotkey。
   /// </summary>
    private void RefreshExtendedHotkeys()
    {
        foreach (var id in _extendedHotkeyIds)
        {
            _hotkey.Unregister(id);
        }

        _extendedHotkeyIds.Clear();
        foreach (var page in _allPages)
        {
            if (string.IsNullOrWhiteSpace(page.ExtendedHotkey))
            {
                continue;
            }

            int id = RegisterHotkeyWithDiagnostics(page.ExtendedHotkey, HotkeyEntryKind.ExtensionPage, $"扩展模式入口：{page.Name}", page.Id);
            if (id >= 0)
            {
                _extendedHotkeyIds.Add(id);
            }
        }

        Logger.Info($"已登记扩展热键 {_extendedHotkeyIds.Count} 个");
    }

   /// <summary>
   /// 注册全局热键，并在失败时区分原因：若同一组合键在 RotoPad 自身配置中重复（内部冲突），
   /// 记录"内部热键重复（与 X 冲突）"并提示去设置-热键页修改；否则（系统/其它程序已占用）记录"可能被其它程序占用"。
   /// 内部冲突由 <see cref="CollectHotkeyEntries"/> + <see cref="HotkeyConflictDetector"/> 预计算。
   /// </summary>
    private int RegisterHotkeyWithDiagnostics(string combo, HotkeyEntryKind kind, string label, string? ownerId, object? tag = null)
    {
   // 动作热键沿用既有约定：Tag 即 ActionBase 对象本身（OnHotkeyPressed 据此直接执行）。
        object effectiveTag = tag ?? MakeHotkeyTag(kind, ownerId);
        int id = _hotkey.Register(combo, effectiveTag);
        if (id >= 0)
        {
            return id;
        }

   // 注册失败：判断是否为 RotoPad 自身配置的内部重复。
        string? conflictWith = FindInternalConflictWith(combo, kind, ownerId);
        if (conflictWith is not null)
        {
            Logger.Warn($"{label} 的热键 {combo} 注册失败：与「{conflictWith}」内部重复（同组合键无法同时注册），请到设置-热键页修改");
        }
        else
        {
            Logger.Warn($"{label} 的热键 {combo} 注册失败（可能被其它程序占用）");
        }

        return -1;
    }

   /// <summary>为给定用途生成热键 Tag（区分面板/扩展页等；动作热键由调用方直接传 ActionBase）。</summary>
    private static object MakeHotkeyTag(HotkeyEntryKind kind, string? ownerId) => kind switch
    {
        HotkeyEntryKind.ExtensionPage => new ExtendedHotkeyEntryTag(ownerId ?? string.Empty),
   // 静态热键必须返回与 OnHotkeyPressed 比对一致的小写常量（曾误用 kind.ToString() 大写，导致全局热键全失效）。
        HotkeyEntryKind.Panel => PanelHotkeyTag,
        HotkeyEntryKind.RadialMenu => RadialMenuHotkeyTag,
        HotkeyEntryKind.ContextMenu => ContextMenuHotkeyTag,
        HotkeyEntryKind.Launcher => LauncherHotkeyTag,
        HotkeyEntryKind.Blacklist => BlacklistHotkeyTag,
        HotkeyEntryKind.EmergencyStop => EmergencyStopHotkeyTag,
   // Action/PositionKey/Transient 不应走此分支：动作热键由调用方直接传 ActionBase 作为 tag。
        _ => kind.ToString()
    };

   /// <summary>构造当前全部静态（非临时）热键条目快照，供冲突检测与设置一览使用。</summary>
    private List<HotkeyEntry> CollectHotkeyEntries()
    {
        var list = new List<HotkeyEntry>();

        if (_config.Trigger is TriggerType.Hotkey or TriggerType.Both && !string.IsNullOrWhiteSpace(_config.Hotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Panel, Combo = _config.Hotkey, Label = "面板呼出" });
        }

        if (_config.RadialMenuEnabled && !string.IsNullOrWhiteSpace(_config.RadialMenuHotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.RadialMenu, Combo = _config.RadialMenuHotkey, Label = "轮盘菜单" });
        }

        if (_config.ContextMenu.Enabled
            && _config.ContextMenu.Trigger == ContextMenuTriggerType.Hotkey
            && !string.IsNullOrWhiteSpace(_config.ContextMenu.Hotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.ContextMenu, Combo = _config.ContextMenu.Hotkey, Label = "上下文菜单" });
        }

        if (_config.LauncherEnabled && !string.IsNullOrWhiteSpace(_config.LauncherHotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Launcher, Combo = _config.LauncherHotkey, Label = "动作搜索启动器" });
        }

        if (!string.IsNullOrWhiteSpace(_config.BlacklistHotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Blacklist, Combo = _config.BlacklistHotkey, Label = "黑名单设置" });
        }

        if (!string.IsNullOrWhiteSpace(_config.EmergencyStopHotkey))
        {
            list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.EmergencyStop, Combo = _config.EmergencyStopHotkey, Label = "紧急停止" });
        }

        foreach (var page in _allPages)
        {
            if (!string.IsNullOrWhiteSpace(page.ExtendedHotkey))
            {
                list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.ExtensionPage, Combo = page.ExtendedHotkey, Label = $"扩展模式入口：{page.Name}", OwnerId = page.Id });
            }

            foreach (var action in page.Actions)
            {
                if (!string.IsNullOrWhiteSpace(action.Hotkey))
                {
                    list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Action, Combo = action.Hotkey, Label = $"动作：{action.Name}", OwnerId = action.Id });
                }

                if (!string.IsNullOrWhiteSpace(action.PositionKey))
                {
                    list.Add(new HotkeyEntry { Kind = HotkeyEntryKind.PositionKey, Combo = action.PositionKey, Label = $"位置键：{action.Name}", OwnerId = action.Id });
                }
            }
        }

        return list;
    }

   /// <summary>
   /// 判断 combo 是否因 RotoPad 自身其它配置而冲突，返回与之冲突的用途标签（不含自身）；
   /// 若属于系统/其它程序占用（无内部重复）则返回 null。
   /// </summary>
    private string? FindInternalConflictWith(string combo, HotkeyEntryKind selfKind, string? selfOwnerId)
    {
        var others = CollectHotkeyEntries();
        var normalized = HotkeyConflictDetector.Normalize(combo);
        if (normalized is null)
        {
            return null;
        }

        foreach (var e in others)
        {
            if (e.IsTransient || string.IsNullOrWhiteSpace(e.Combo))
            {
                continue;
            }

   // 跳过自身这条（同用途同归属）。
            if (e.Kind == selfKind && string.Equals(e.OwnerId, selfOwnerId, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(HotkeyConflictDetector.Normalize(e.Combo), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return e.Label;
            }
        }

        return null;
    }

   /// <summary>
   /// 校验待保存配置中全部静态热键（面板/轮盘/上下文/启动器）是否存在内部重复或系统占用。
   /// 返回冲突描述字符串（非 null 表示有冲突，应中止保存）；null 表示全部通过。
   /// </summary>
    private string? ValidateStaticHotkeys(AppConfig cfg)
    {
   // 收集新配置中的静态热键条目（与 CollectHotkeyEntries 结构一致，但基于 cfg 而非 _config）。
        var entries = new List<(HotkeyEntryKind Kind, string Combo, string Label)>();

        if (cfg.Trigger is TriggerType.Hotkey or TriggerType.Both && !string.IsNullOrWhiteSpace(cfg.Hotkey))
            entries.Add((HotkeyEntryKind.Panel, cfg.Hotkey, "面板呼出"));
        if (cfg.RadialMenuEnabled && !string.IsNullOrWhiteSpace(cfg.RadialMenuHotkey))
            entries.Add((HotkeyEntryKind.RadialMenu, cfg.RadialMenuHotkey, "轮盘菜单"));
        if (cfg.ContextMenu.Enabled
            && cfg.ContextMenu.Trigger == ContextMenuTriggerType.Hotkey
            && !string.IsNullOrWhiteSpace(cfg.ContextMenu.Hotkey))
            entries.Add((HotkeyEntryKind.ContextMenu, cfg.ContextMenu.Hotkey, "上下文菜单"));
        if (cfg.LauncherEnabled && !string.IsNullOrWhiteSpace(cfg.LauncherHotkey))
            entries.Add((HotkeyEntryKind.Launcher, cfg.LauncherHotkey, "动作搜索启动器"));
        if (!string.IsNullOrWhiteSpace(cfg.BlacklistHotkey))
            entries.Add((HotkeyEntryKind.Blacklist, cfg.BlacklistHotkey, "黑名单设置"));
        if (!string.IsNullOrWhiteSpace(cfg.EmergencyStopHotkey))
            entries.Add((HotkeyEntryKind.EmergencyStop, cfg.EmergencyStopHotkey, "紧急停止"));

   // 两两检查内部重复
        for (int i = 0; i < entries.Count; i++)
        {
            var ni = HotkeyConflictDetector.Normalize(entries[i].Combo);
            if (ni is null) continue;

            for (int j = i + 1; j < entries.Count; j++)
            {
                var nj = HotkeyConflictDetector.Normalize(entries[j].Combo);
                if (nj is null) continue;

                if (string.Equals(ni, nj, StringComparison.OrdinalIgnoreCase))
                    return $"快捷键「{entries[i].Combo}」与「{entries[j].Label}」({entries[j].Combo}) 重复";
            }
        }

   // 逐条探测系统/其它程序占用
        foreach (var (kind, combo, label) in entries)
        {
            if (!_hotkey.TryProbe(combo))
                return $"快捷键「{combo}」({label}) 已被其它程序占用";
        }

        return null;
    }

   /// <summary>按下某页扩展热键：进入该页的扩展模式（不弹面板），临时注册其动作位置键 + Esc。</summary>
    private void EnterExtendedMode(string pageId)
    {
   // 先清理上一次（若异常残留），保证幂等。
        ExitExtendedMode();

        ActionPage? page = _allPages.FirstOrDefault(p => p.Id == pageId);
        if (page is null && _globalPage?.Id == pageId)
        {
            page = _globalPage;
        }

        if (page is null)
        {
            Logger.Warn($"扩展模式：找不到动作页 {pageId}");
            return;
        }

        var bound = page.Actions
            .Where(a => !string.IsNullOrWhiteSpace(a.PositionKey))
            .ToList();
        if (bound.Count == 0)
        {
            _tray.ShowBalloon("RotoPad", $"「{page.Name}」未配置位置键，无法进入扩展模式");
            Logger.Info($"扩展模式：页「{page.Name}」无位置键，未进入");
            return;
        }

        _extendedPage = page;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in bound)
        {
            string key = a.PositionKey!;
            if (!seen.Add(key))
            {
                Logger.Warn($"扩展模式：位置键 {key} 重复，已忽略动作「{a.Name}」");
                continue;
            }

            int id = _hotkey.Register(key, new ExtendedActionTag(page.Id, a.Id));
            if (id >= 0)
            {
                _extendedModeIds.Add(id);
            }
            else
            {
                Logger.Warn($"扩展模式：位置键 {key}（动作「{a.Name}」）注册失败（可能已被占用）");
            }
        }

   // Esc 退出扩展模式。
        int escId = _hotkey.Register("Escape", ExtendedCancelTag);
        if (escId >= 0)
        {
            _extendedModeIds.Add(escId);
        }

        if (_extendedTimer is null)
        {
            _extendedTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _extendedTimer.Tick += (_, _) => ExitExtendedMode();
        }

        _extendedTimer.Stop();
        _extendedTimer.Start();

        Logger.Info($"进入扩展模式：页「{page.Name}」，位置键 {bound.Count} 个");
        ToastService.Show($"已进入扩展模式：{page.Name}（按位置键执行，Esc 退出）", ToastType.Info, 2200);
    }

   /// <summary>扩展模式下按中位置键：执行对应动作并退出扩展模式。</summary>
    private void ExecuteExtendedAction(ExtendedActionTag tag)
    {
        ActionPage? page = _extendedPage ?? _allPages.FirstOrDefault(p => p.Id == tag.PageId);
        ExitExtendedMode();
        if (page is null)
        {
            return;
        }

        var action = page.Actions.FirstOrDefault(a => a.Id == tag.ActionId);
        if (action is null)
        {
            return;
        }

   // 记下“按键瞬间”的前台窗口作为目标（如记事本），供 SendKeys/SendText 落点。
        _lastForegroundHwnd = NativeMethods.GetForegroundWindow();
        _ = ExecuteActionAsync(action);
    }

   /// <summary>退出扩展模式：注销临时注册的位置键与 Esc，停止超时定时器。</summary>
    private void ExitExtendedMode()
    {
        bool had = _extendedModeIds.Count > 0;
        if (had)
        {
            foreach (var id in _extendedModeIds)
            {
                _hotkey.Unregister(id);
            }

            _extendedModeIds.Clear();
        }

        _extendedPage = null;
        _extendedTimer?.Stop();

   // 仅当此前确实处于扩展模式（had）才提示，避免 EnterExtendedMode 头部幂等清理时误报。
        if (had) ToastService.Show("已退出扩展模式", ToastType.Info, 1500);
    }

   /// <summary>热键被按下：按 Tag 分流——面板热键切换面板，动作热键直接执行。</summary>
    private void OnHotkeyPressed(object? sender, HotkeyPressedEventArgs e)
    {
   // 按住组合键时系统会按键盘自动重复的频率连续投递 WM_HOTKEY：开关类热键（面板/轮盘/启动器）
   // 会因此反复开关，动作热键会连发。同一热键 500ms 内只响应一次。
        if (IsHotkeyAutoRepeat(e.Tag))
        {
            return;
        }

        if (ReferenceEquals(e.Tag, PanelHotkeyTag) || e.Tag is string s && s == PanelHotkeyTag)
        {
            TogglePanel();
            return;
        }

        if (ReferenceEquals(e.Tag, RadialMenuHotkeyTag) || e.Tag is string rs && rs == RadialMenuHotkeyTag)
        {
            ToggleRadialMenu();
            return;
        }

   // 上下文右键菜单：在光标处弹出竖向动作列表。
        if (ReferenceEquals(e.Tag, ContextMenuHotkeyTag) || e.Tag is string cm && cm == ContextMenuHotkeyTag)
        {
            ShowContextMenuAtCursor();
            return;
        }

   // 全局动作搜索启动器：在光标处弹出搜索框。
        if (ReferenceEquals(e.Tag, LauncherHotkeyTag) || e.Tag is string lc && lc == LauncherHotkeyTag)
        {
            ShowActionLauncher();
            return;
        }

   // 「黑名单设置」热键：打开 设置 → 黑名单 页，省去逐级点选。
        if (ReferenceEquals(e.Tag, BlacklistHotkeyTag) || e.Tag is string bl && bl == BlacklistHotkeyTag)
        {
            OpenSettings("Blacklist");
            return;
        }

   // 紧急停止：取消所有正在执行的动作。
        if (ReferenceEquals(e.Tag, EmergencyStopHotkeyTag) || e.Tag is string es && es == EmergencyStopHotkeyTag)
        {
            EmergencyStopAll();
            return;
        }

   // 扩展热键入口：进入该页扩展模式（第一段）。
        if (e.Tag is ExtendedHotkeyEntryTag entryTag)
        {
            EnterExtendedMode(entryTag.PageId);
            return;
        }

   // 扩展模式下按中的位置键：执行对应动作（第二段）。
        if (e.Tag is ExtendedActionTag actionTag)
        {
            ExecuteExtendedAction(actionTag);
            return;
        }

   // 扩展模式按 Esc：退出。
        if (ReferenceEquals(e.Tag, ExtendedCancelTag) || e.Tag is string sc && sc == ExtendedCancelTag)
        {
            ExitExtendedMode();
            return;
        }

        if (e.Tag is ActionBase action)
        {
   // 记下“按键瞬间”的前台窗口作为目标（如记事本），供 SendKeys/SendText 落点。
            _lastForegroundHwnd = NativeMethods.GetForegroundWindow();
            _ = ExecuteActionAsync(action);
        }
    }

   /// <summary>上下文动作页：前台进程变化 → 自动切换面板分组。</summary>
    private void OnContextChanged(object? sender, string? group)
    {
   // 上下文事件可能由后台轮询线程（悬停检测定时器）触发，需封送到 UI 线程后再操作面板。
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => OnContextChanged(sender, group)));
            return;
        }

   // 仅当目标分组存在（或为默认分组）时才切换，避免切到不存在的分组导致空白面板。
   // 隐藏的动作页同样不切换（它不在面板中显示）。
        bool exists = group is null ||
                      (_globalPage?.Groups.Any(g => string.Equals(g, group, StringComparison.Ordinal)) ?? false);
        bool hidden = group is not null && (_globalPage?.IsGroupHidden(group) ?? false);
        if (!exists)
        {
            Logger.Warn($"上下文：前台进程 {_contextSvc?.CurrentProcessName} 映射到不存在的分组「{group}」，已忽略");
            return;
        }
        if (hidden)
        {
            return;
        }

   // ★ 不自动切换分组的两种情况：
   //   1) 面板已钉住 —— 锁定用户当前选择的分组（动作页），不随前台窗口切换；
   //   2) 进程「未设置上下文切换」（group 为 null）—— 保持当前分组，不跳回默认页。
   // 仅当进程显式配置了上下文分组（group 非 null）时才跟随切换。
   // 手动点击分组标签（OnGroupSelectRequested）不受影响，仍可自由切换。
        if (_panel is { IsPinned: true } || group is null)
        {
   // 悬浮按钮按绑定进程重算可见性（与是否切换分组无关，仍需刷新）。
            _floatingButtons?.RefreshVisibilityForProcess(_contextSvc?.CurrentProcessName);
            return;
        }

        _currentGroup = group;
        string label = BuildContextLabel(_contextSvc?.CurrentProcessName, group);
        if (_panel?.DataContext is QuickPanelViewModel vm)
        {
            vm.SetCurrentGroup(group);
            vm.ContextLabel = label;
        }

   // 前台进程变化 → 悬浮按钮按绑定进程重算可见性。
        _floatingButtons?.RefreshVisibilityForProcess(_contextSvc?.CurrentProcessName);

        Logger.Info($"上下文动作页切换：{(group ?? "默认")}（前台进程={_contextSvc?.CurrentProcessName}）");
    }

   /// <summary>构建面板顶栏的上下文提示文字，如「开发 · code」。无进程信息时返回空。</summary>
    private static string BuildContextLabel(string? processName, string? group)
    {
        if (string.IsNullOrWhiteSpace(processName)) return string.Empty;
        return $"{(group ?? "默认")} · {processName}";
    }

   /// <summary>
   /// 为某个动作设置/清除全局快捷键：先释放其旧快捷键以腾出占用用于探测，
   /// 若新组合可用则写入并持久化，否则回滚并提示。
   /// </summary>
    private void SetActionHotkey(ActionBase action, string? newCombo)
    {
        string? old = action.Hotkey;
        if (string.Equals(old, newCombo, StringComparison.Ordinal))
        {
            return;
        }

   // 释放旧注册，便于下面探测（否则同一进程无法重复注册同一组合）。
        action.Hotkey = null;
        RefreshActionHotkeys();

        if (!string.IsNullOrWhiteSpace(newCombo))
        {
   // 内部冲突优先于占用判定（设成面板等已有组合时应提示“与 X 重复”而非“被占用”）。
            string? internalConflict = FindInternalConflictWith(newCombo, HotkeyEntryKind.Action, action.Id);
            if (internalConflict is not null)
            {
                action.Hotkey = old;
                RefreshActionHotkeys();
                _tray.ShowBalloon("RotoPad", $"快捷键 {newCombo} 与「{internalConflict}」重复");
                Logger.Warn($"设置动作「{action.Name}」快捷键 {newCombo} 失败：与「{internalConflict}」内部重复");
                return;
            }

            if (!_hotkey.TryProbe(newCombo))
            {
   // 占用或失败：回滚到旧值。
                action.Hotkey = old;
                RefreshActionHotkeys();
                _tray.ShowBalloon("RotoPad", $"快捷键 {newCombo} 已被占用或注册失败");
                Logger.Warn($"设置动作「{action.Name}」快捷键 {newCombo} 失败：占用");
                return;
            }

            action.Hotkey = newCombo;
        }
        else
        {
            action.Hotkey = null;
        }

        _ = SavePageAsync();
        RefreshActionHotkeys();
        RefreshPanel();
        RefreshOpenGroupManagerBadges();
        _tray.ShowBalloon("RotoPad",
            string.IsNullOrWhiteSpace(newCombo)
                ? $"已清除「{action.Name}」的快捷键"
                : $"已为「{action.Name}」设置快捷键 {newCombo}");
        Logger.Info($"动作「{action.Name}」快捷键 -> {action.Hotkey ?? "(无)"}");
    }

   /// <summary>
   /// 保存当前动作页，返回是否写入成功。绝大多数调用点是“触发后不等待”的
   /// （<c>_ = SavePageAsync()</c>），所以保存任务会登记到在途列表：退出前等待它落盘，
   /// 失败时统一弹 Toast 告知——此前失败只写一行日志，界面照常提示“已保存”。
   /// </summary>
    private Task<bool> SavePageAsync()
    {
        return _workspacePersistence.SavePageAsync();
    }

   /// <summary>后台保存配置并观察结果（供所有“触发后不等待”的配置保存点使用）。</summary>
    private void SaveConfigFireAndForget()
    {
        _workspacePersistence.SaveConfigFireAndForget();
    }

    private static DateTime _lastSaveFailureToast = DateTime.MinValue;

   /// <summary>保存失败必须让用户看见（静默丢修改是最伤信任的行为）；10 秒内只提示一次，避免连发刷屏。</summary>
    private static void ReportSaveFailure(string what)
    {
        try
        {
            if (DateTime.UtcNow - _lastSaveFailureToast < TimeSpan.FromSeconds(10))
            {
                return;
            }

            _lastSaveFailureToast = DateTime.UtcNow;
            ToastService.Show(
                $"保存{what}失败，刚才的修改可能没有写入磁盘，请重试；详情见 Logs 目录下的日志。",
                ToastType.Error, 6000);
        }
        catch
        {
            // 提示失败不影响主流程
        }
    }

   /// <summary>退出前等待在途保存落盘（最多几秒）。这些保存任务不依赖 UI 线程，可在 UI 线程上直接等。</summary>
    private void WaitPendingSaves()
    {
        try
        {
            _workspacePersistence.WaitForPending(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "等待在途保存时出错");
        }
    }

   /// <summary>
   /// 同 <see cref="WaitPendingSaves"/>，但不阻塞 UI 线程：鼠标低级钩子就装在 UI 线程上，
   /// 在这里同步等几秒会让钩子回调超时。等待期间新登记的保存也会一并等到。
   /// 返回 false 表示到时限仍有保存在写入；调用方（恢复配置）必须中止，不能再覆盖数据。
   /// </summary>
    private async Task<bool> WaitPendingSavesAsync()
    {
        try
        {
            return await _workspacePersistence.WaitForPendingAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "等待在途保存时出错");
            return false;
        }
    }

   /// <summary>用当前动作页重建面板视图模型（重排/撤销重做后刷新显示）。</summary>
    private void RefreshPanel()
    {
   // 当前分组被删除/改名/隐藏时回退默认页，
   // 否则 _currentGroup 会一直指向一个面板不再显示的页（整页空白，新建动作落点也会跑偏）。
        NormalizeCurrentGroup();

        if (_panel is null) return;

        string contextLabel = BuildContextLabel(
            _contextSvc?.CurrentProcessName,
            ContextPageMatcher.Match(_contextSvc?.CurrentProcessName, _config.ContextPages));

   // 尽量就地刷新已有 VM（保留搜索框/当前分组/展开状态），避免钉住面板在
   // 分组管理改动、保存动作、改快捷键后整块重建导致状态丢失或闪烁。
        if (_panel.DataContext is QuickPanelViewModel vm)
        {
            vm.Reload(_globalPage, _config, _currentGroup);
            vm.ContextLabel = contextLabel;
        }
        else
        {
            _panel.DataContext = new QuickPanelViewModel(_globalPage, _config, _currentGroup)
            {
                ContextLabel = contextLabel
            };
        }
    }

   /// <summary>
   /// 校正 App 侧记录的「当前分组」：分组已被删除/改名/隐藏时回退默认分组（null）。
   /// 面板弹出、重建、新建动作取槽位前都必须先走一遍，避免停在不存在的分组上。
   /// </summary>
    private void NormalizeCurrentGroup()
    {
        if (_globalPage is null)
        {
            _currentGroup = null;
            return;
        }

        var normalized = GroupSelection.Normalize(_currentGroup, _globalPage.Groups, _globalPage.IsGroupHidden);
        if (!string.Equals(normalized, _currentGroup, StringComparison.Ordinal))
        {
            Logger.Info($"当前分组「{_currentGroup ?? "默认"}」已不存在或已隐藏 → 回退默认分组");
            _currentGroup = normalized;
        }
    }

    private void CreateActionAtSlot((int Row, int Col) pos, bool isSimple)
    {
        OpenEditorDeferred(() =>
        {
            if (_globalPage is null) return;

            using (BeginPanelDialogScope())
            {
                ActionBase concrete = isSimple
                    ? new SimpleAction { Name = "新动作", Id = Guid.NewGuid().ToString(), Group = _currentGroup }
                    : new ComboAction { Name = "新组合动作", Id = Guid.NewGuid().ToString(), Group = _currentGroup, Icon = "builtin:folder" };

   // 落在点击的格子：设置槽位位置（若被占用则顺延到下一个空闲槽）
                var vm = _panel?.DataContext as QuickPanelViewModel;
                int cols = vm?.Columns ?? _config.PanelColumns;
                int slot = pos.Row * cols + pos.Col;
                var groupActions = _globalPage.Actions
                    .Where(a => (string.IsNullOrWhiteSpace(a.Group) && _currentGroup == null) ||
                                a.Group == _currentGroup)
                    .ToList();
                var used = new HashSet<int>(groupActions.Where(a => a.Position.HasValue).Select(a => a.Position!.Value));
                while (used.Contains(slot)) slot++;

                concrete.Position = slot;
                _globalPage.Actions.Add(concrete);

                bool nested = _activeSecondaryWindow is not null;
                if (isSimple)
                    OpenSimpleActionEditor((SimpleAction)concrete, isNew: true, nested);
                else
                    OpenComboEditor((ComboAction)concrete, isNew: true, nested);
            }

            RefreshPanel();
            RefreshOpenGroupManagerBadges();
        });
    }

   /// <summary>
   /// 全局鼠标事件处理：
   /// - 中键：仅当配置启用中键触发且未命中黑名单时，切换面板并吞掉事件。
   /// - 左/右键：若面板已显示且点在面板外，隐藏面板。
   /// </summary>
   /// <summary>
   /// 记录「最近一次外部前台窗口」：只在前台不属于本进程时更新，
   /// 这样点到悬浮按钮 / 面板 / 浮层时不会把本程序的窗口记成目标。
   /// </summary>
    private void ToggleRadialMenu()
    {
        if (_radialOpen && _radial is not null)
        {
            HideRadial();
            return;
        }

        if (!_config.RadialMenuEnabled)
        {
            Logger.Info("轮盘菜单已禁用，忽略触发");
            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            pt = new NativeMethods.POINT { x = 400, y = 400 };
        }

        BuildAndShowRadial(new System.Drawing.Point(pt.x, pt.y), gestureControlled: false);
    }

   /// <summary>轮盘菜单动作被选中：执行该动作并关闭轮盘（动作执行逻辑与面板共用）。</summary>
    private async void OnRadialActionInvoked(object? sender, ActionBase action)
    {
        HideRadial();
        await ExecuteActionAsync(action);
    }

   /// <summary>
   /// 轮盘选中「展开型动作」：以扇区中心为锚点弹出路径列表。
   /// 注意：本处理器在 TriggerCurrentSelection 内同步触发，必须在首个 await 前取好锚点；
   /// 随后 HandleRadialMouse 会执行 HideRadial，轮盘收起而列表独立存活。
   /// </summary>
    private async void OnRadialExpandRequested(object? sender, RadialExpandEventArgs e)
    {
        PathAnchor anchor;
        if (_radial is not null)
        {
            anchor = _radial.GetSectorAnchor(e.Ring, e.Index);
        }
        else
        {
            var p = System.Windows.Forms.Cursor.Position;
            anchor = new PathAnchor(p.X, p.Y, 0, 0, PreferRight: true);
        }

        _folderListPresenter.SetNextAnchor(anchor);
        await ExecuteActionAsync(e.Action);
    }

   /// <summary>
   /// 通过右键菜单（ContextMenu）点击打开模态窗口时，菜单自身运行在一个嵌套模态循环里；
   /// 若直接在其 Click 处理中 ShowDialog，新窗口偶尔会被"吞掉"而不弹出（表现为点击没反应）。
   /// 这里使用两阶段延迟：
   ///  1) 第一轮 ContextIdle：等待 ContextMenu 模态循环彻底退出；
   ///  2) 第二轮 ApplicationIdle：等待布局/输入队列稳定后再 ShowDialog。
   /// </summary>
   /// <summary>打开编辑器流程的跟踪标记，便于排查“弹框有时不弹出”。</summary>
    private int _editorOpenSeq = 0;
}
