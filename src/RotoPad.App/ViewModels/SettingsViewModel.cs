using System.Collections.ObjectModel;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;

namespace RotoPad.App.ViewModels;

/// <summary>设置窗口视图模型（绑定到设置字段，保存时回写到原 AppConfig）。</summary>
public class SettingsViewModel : ObservableObject
{
    private TriggerType _trigger;
    private string? _hotkey;
    private int _panelColumns;
    private int _panelRows;
    private bool _startWithWindows;
    private bool _autoCheckUpdates = true;
    private bool _disableInFullscreen;
    private bool _textCommandEnabled = true;
    private string _activationChar = "/";
    private bool _radialMenuEnabled = true;
    private string? _radialMenuHotkey = "Ctrl+Alt+R";
    private RadialTriggerButton _radialTriggerButton = RadialTriggerButton.Right;
    private double _radialRingSize = 300;
    private int _radialTimeoutMs = 3000;
    private bool _radialOuterRing16;
    private bool _radialHideLabelIfIcon = false;
    private bool _radialConstrainToScreen = true;
    private bool _radialAutoMovePointer = true;
    private bool _enableAutoBackup;
    private int _maxBackups = 10;
    private bool _ctrlActivatePanel = false;
    private bool _contextMenuEnabled = false;
    private ContextMenuTriggerType _contextMenuTrigger = ContextMenuTriggerType.Hotkey;
    private string? _contextMenuHotkey = "Ctrl+Alt+M";
    private bool _launcherEnabled = true;
    private string? _launcherHotkey = "Ctrl+Alt+Space";
    private int _middleButtonHoldMs = 200;
    private string _uiTheme = "dark";

    public TriggerType Trigger
    {
        get => _trigger;
        set => SetProperty(ref _trigger, value);
    }

    public string? Hotkey
    {
        get => _hotkey;
        set => SetProperty(ref _hotkey, value);
    }

    public int PanelColumns
    {
        get => _panelColumns;
        set => SetProperty(ref _panelColumns, value);
    }

    public int PanelRows
    {
        get => _panelRows;
        set => SetProperty(ref _panelRows, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool AutoCheckUpdates
    {
        get => _autoCheckUpdates;
        set => SetProperty(ref _autoCheckUpdates, value);
    }

    public bool DisableInFullscreen
    {
        get => _disableInFullscreen;
        set => SetProperty(ref _disableInFullscreen, value);
    }

    public ObservableCollection<BlacklistEntry> Blacklist { get; }

   /// <summary>上下文动作页规则：前台进程 → 分组。</summary>
    public ObservableCollection<ContextPageRule> ContextPages { get; }

   /// <summary>可选分组名下拉源（由打开设置时从当前动作页注入：默认 + 各命名分组）。</summary>
    public ObservableCollection<string> AvailableGroups { get; } = new();

   /// <summary>文本指令总开关。</summary>
    public bool TextCommandEnabled
    {
        get => _textCommandEnabled;
        set => SetProperty(ref _textCommandEnabled, value);
    }

   /// <summary>文本指令激活符（界面用字符串编辑，空字符串表示无激活符）。</summary>
    public string ActivationChar
    {
        get => _activationChar;
        set => SetProperty(ref _activationChar, value);
    }

   /// <summary>文本指令列表。</summary>
    public ObservableCollection<TextCommand> TextCommands { get; }

   /// <summary>轮盘菜单总开关。</summary>
    public bool RadialMenuEnabled
    {
        get => _radialMenuEnabled;
        set => SetProperty(ref _radialMenuEnabled, value);
    }

   /// <summary>轮盘菜单全局热键。为空表示不绑定热键（仅鼠标键/面板菜单触发）。</summary>
    public string? RadialMenuHotkey
    {
        get => _radialMenuHotkey;
        set => SetProperty(ref _radialMenuHotkey, value);
    }

   /// <summary>触发轮盘的鼠标键。</summary>
    public RadialTriggerButton RadialTriggerButton
    {
        get => _radialTriggerButton;
        set => SetProperty(ref _radialTriggerButton, value);
    }

   /// <summary>轮盘尺寸（逻辑直径）。</summary>
    public double RadialRingSize
    {
        get => _radialRingSize;
        set => SetProperty(ref _radialRingSize, value);
    }

   /// <summary>超时取消毫秒数。</summary>
    public int RadialTimeoutMs
    {
        get => _radialTimeoutMs;
        set => SetProperty(ref _radialTimeoutMs, value);
    }

   /// <summary>外圈是否 16 格。</summary>
    public bool RadialOuterRing16
    {
        get => _radialOuterRing16;
        set => SetProperty(ref _radialOuterRing16, value);
    }

   /// <summary>有图标时隐藏文字。</summary>
    public bool RadialHideLabelIfIcon
    {
        get => _radialHideLabelIfIcon;
        set => SetProperty(ref _radialHideLabelIfIcon, value);
    }

   /// <summary>限定在屏幕范围内。</summary>
    public bool RadialConstrainToScreen
    {
        get => _radialConstrainToScreen;
        set => SetProperty(ref _radialConstrainToScreen, value);
    }

   /// <summary>边缘触发时自动移动指针到轮盘中心。</summary>
    public bool RadialAutoMovePointer
    {
        get => _radialAutoMovePointer;
        set => SetProperty(ref _radialAutoMovePointer, value);
    }

   /// <summary>自动备份总开关。</summary>
    public bool EnableAutoBackup
    {
        get => _enableAutoBackup;
        set => SetProperty(ref _enableAutoBackup, value);
    }

   /// <summary>自动备份最多保留份数。</summary>
    public int MaxBackups
    {
        get => _maxBackups;
        set => SetProperty(ref _maxBackups, value);
    }

   /// <summary>是否启用「单击 Ctrl 激活面板」。</summary>
    public bool CtrlActivatePanel
    {
        get => _ctrlActivatePanel;
        set => SetProperty(ref _ctrlActivatePanel, value);
    }

   /// <summary>是否启用上下文右键菜单。</summary>
    public bool ContextMenuEnabled
    {
        get => _contextMenuEnabled;
        set => SetProperty(ref _contextMenuEnabled, value);
    }

   /// <summary>上下文右键菜单触发方式：指定热键 / 右键。</summary>
    public ContextMenuTriggerType ContextMenuTrigger
    {
        get => _contextMenuTrigger;
        set => SetProperty(ref _contextMenuTrigger, value);
    }

   /// <summary>上下文右键菜单热键（Trigger=Hotkey 时生效）。</summary>
    public string? ContextMenuHotkey
    {
        get => _contextMenuHotkey;
        set => SetProperty(ref _contextMenuHotkey, value);
    }

   /// <summary>是否启用全局动作搜索启动器。</summary>
    public bool LauncherEnabled
    {
        get => _launcherEnabled;
        set => SetProperty(ref _launcherEnabled, value);
    }

   /// <summary>全局动作搜索启动器热键，如 "Ctrl+Alt+Space"。</summary>
    public string? LauncherHotkey
    {
        get => _launcherHotkey;
        set => SetProperty(ref _launcherHotkey, value);
    }

   /// <summary>中键呼出面板延迟（毫秒，按住时长）。默认 200，范围 50–2000。</summary>
    public int MiddleButtonHoldMs
    {
        get => _middleButtonHoldMs;
        set => SetProperty(ref _middleButtonHoldMs, value);
    }

   /// <summary>弹框界面色调："light" 浅色 / "dark" 深色。</summary>
    public string UiTheme
    {
        get => _uiTheme;
        set => SetProperty(ref _uiTheme, value);
    }

   /// <summary>自动运行任务列表（内嵌到设置窗口）。</summary>
    public ObservableCollection<AutoRunTask> AutoRuns { get; }

   /// <summary>事件触发规则列表（内嵌到设置窗口）。</summary>
    public ObservableCollection<EventTriggerRule> EventTriggers { get; }

   /// <summary>热键一览行：展示全部全局热键 + 冲突状态。打开设置/切到热键页时刷新。</summary>
    public ObservableCollection<HotkeyRow> HotkeyRows { get; } = new();

   /// <summary>
   /// 用当前配置与全部动作页刷新热键一览。
   /// 计算 RotoPad 内部热键冲突并标注到对应行，供用户到本页发现/修改重复键。
   /// </summary>
    public void RefreshHotkeyOverview(AppConfig config, System.Collections.Generic.List<ActionPage> allPages)
    {
        var entries = new List<HotkeyEntry>();

        if (config.Trigger is TriggerType.Hotkey or TriggerType.Both && !string.IsNullOrWhiteSpace(config.Hotkey))
        {
            entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Panel, Combo = config.Hotkey, Label = "面板呼出" });
        }

        if (config.RadialMenuEnabled && !string.IsNullOrWhiteSpace(config.RadialMenuHotkey))
        {
            entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.RadialMenu, Combo = config.RadialMenuHotkey, Label = "轮盘菜单" });
        }

        if (config.ContextMenu.Enabled
            && config.ContextMenu.Trigger == ContextMenuTriggerType.Hotkey
            && !string.IsNullOrWhiteSpace(config.ContextMenu.Hotkey))
        {
            entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.ContextMenu, Combo = config.ContextMenu.Hotkey, Label = "上下文菜单" });
        }

        if (config.LauncherEnabled && !string.IsNullOrWhiteSpace(config.LauncherHotkey))
        {
            entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Launcher, Combo = config.LauncherHotkey, Label = "动作搜索启动器" });
        }

   // 「黑名单设置」热键（默认未绑定）——即使为空也要出现在一览里，否则没有入口去设置它。
        entries.Add(new HotkeyEntry
        {
            Kind = HotkeyEntryKind.Blacklist,
            Combo = config.BlacklistHotkey ?? string.Empty,
            Label = "黑名单设置"
        });

   // 「紧急停止」热键同理：取消所有正在执行的动作，需要能在一览里修改/清除。
        entries.Add(new HotkeyEntry
        {
            Kind = HotkeyEntryKind.EmergencyStop,
            Combo = config.EmergencyStopHotkey ?? string.Empty,
            Label = "紧急停止"
        });

        foreach (var page in allPages)
        {
            if (!string.IsNullOrWhiteSpace(page.ExtendedHotkey))
            {
                entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.ExtensionPage, Combo = page.ExtendedHotkey, Label = $"扩展模式入口：{page.Name}", OwnerId = page.Id });
            }

            foreach (var action in page.Actions)
            {
                if (!string.IsNullOrWhiteSpace(action.Hotkey))
                {
                    entries.Add(new HotkeyEntry { Kind = HotkeyEntryKind.Action, Combo = action.Hotkey, Label = $"动作：{action.Name}", OwnerId = action.Id });
                }
            }
        }

   // 冲突：按归一键分组，组内 >1 的条目互相冲突。为每条记录与之冲突的"其它"用途标签。
        var conflicts = HotkeyConflictDetector.DetectConflicts(entries);
        var conflictOf = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var c in conflicts)
        {
            foreach (var e in c.Entries)
            {
                var others = c.Entries
                    .Where(x => !ReferenceEquals(x, e))
                    .Select(x => x.Label)
                    .ToList();
                if (others.Count == 0)
                {
                    continue;
                }

                if (conflictOf.TryGetValue(e.Label, out var prev))
                {
                    conflictOf[e.Label] = prev + "、" + string.Join("、", others);
                }
                else
                {
                    conflictOf[e.Label] = string.Join("、", others);
                }
            }
        }

        HotkeyRows.Clear();
        foreach (var e in entries)
        {
            bool canEdit = e.Kind is HotkeyEntryKind.Panel or HotkeyEntryKind.RadialMenu
                or HotkeyEntryKind.ContextMenu or HotkeyEntryKind.Launcher
                or HotkeyEntryKind.Blacklist
                or HotkeyEntryKind.EmergencyStop
                or HotkeyEntryKind.ExtensionPage or HotkeyEntryKind.Action;
            string? conflictWith = conflictOf.TryGetValue(e.Label, out var cw) ? cw : null;
   // 空组合键要传 null，XAML 才会显示 TargetNullValue 的「未绑定」
            string? combo = string.IsNullOrWhiteSpace(e.Combo) ? null : e.Combo;
            HotkeyRows.Add(new HotkeyRow(e.Kind, combo, e.Label, e.OwnerId, canEdit, conflictWith));
        }
    }

   /// <summary>可选动作名下拉源（由打开设置时从当前动作页注入，用于指令绑定动作）。</summary>
    public ObservableCollection<string> AvailableActions { get; } = new();

   /// <summary>触发方式下拉选项（空格 / 回车 / Tab）。</summary>
    public System.Collections.Generic.List<object> TriggerOptions { get; } = new()
    {
        new { Label = "空格", Value = TextCommandTrigger.Space },
        new { Label = "回车", Value = TextCommandTrigger.Enter },
        new { Label = "Tab", Value = TextCommandTrigger.Tab },
    };

    public SettingsViewModel(AppConfig config)
    {
        Trigger = config.Trigger;
        Hotkey = config.Hotkey;
        PanelColumns = config.PanelColumns;
        PanelRows = config.PanelRows;
        StartWithWindows = config.StartWithWindows;
        AutoCheckUpdates = config.AutoCheckUpdates;
        DisableInFullscreen = config.DisableInFullscreen;
        Blacklist = new ObservableCollection<BlacklistEntry>(config.Blacklist);
        ContextPages = new ObservableCollection<ContextPageRule>(config.ContextPages);
        TextCommandEnabled = config.TextCommandEnabled;
        ActivationChar = config.ActivationChar == '\0' ? string.Empty : config.ActivationChar.ToString();
        TextCommands = new ObservableCollection<TextCommand>(config.TextCommands);
        RadialMenuEnabled = config.RadialMenuEnabled;
        RadialMenuHotkey = config.RadialMenuHotkey;
        RadialTriggerButton = config.Radial.TriggerButton;
        RadialRingSize = config.Radial.RingSize;
        RadialTimeoutMs = config.Radial.TimeoutMs;
        RadialOuterRing16 = config.Radial.OuterRing16;
        RadialHideLabelIfIcon = config.Radial.HideLabelIfIcon;
        RadialConstrainToScreen = config.Radial.ConstrainToScreen;
        RadialAutoMovePointer = config.Radial.AutoMovePointer;
        EnableAutoBackup = config.EnableAutoBackup;
        MaxBackups = config.MaxBackups;
        CtrlActivatePanel = config.CtrlActivatePanel;
        var cm = config.ContextMenu ?? new ContextMenuConfig();
        ContextMenuEnabled = cm.Enabled;
        ContextMenuTrigger = cm.Trigger;
        ContextMenuHotkey = cm.Hotkey;
        LauncherEnabled = config.LauncherEnabled;
        LauncherHotkey = config.LauncherHotkey;
        MiddleButtonHoldMs = config.MiddleButtonHoldMs;
        UiTheme = string.Equals(config.UiTheme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
        AutoRuns = new ObservableCollection<AutoRunTask>(config.AutoRuns);
        EventTriggers = new ObservableCollection<EventTriggerRule>(config.EventTriggers);
    }

    public void ApplyTo(AppConfig target)
    {
        target.Trigger = Trigger;
        target.Hotkey = Hotkey;
        target.PanelColumns = PanelColumns;
        target.PanelRows = PanelRows;
        target.StartWithWindows = StartWithWindows;
        target.AutoCheckUpdates = AutoCheckUpdates;
        target.DisableInFullscreen = DisableInFullscreen;
        target.Blacklist = Blacklist.ToList();
        target.ContextPages = ContextPages.ToList();
        target.TextCommandEnabled = TextCommandEnabled;
        target.ActivationChar = string.IsNullOrEmpty(ActivationChar) ? '\0' : ActivationChar[0];
        target.TextCommands = TextCommands.ToList();
        target.RadialMenuEnabled = RadialMenuEnabled;
        target.RadialMenuHotkey = string.IsNullOrWhiteSpace(RadialMenuHotkey) ? null : RadialMenuHotkey;
        target.Radial.TriggerButton = RadialTriggerButton;
        target.Radial.RingSize = RadialMenuConfig.ClampRingSize(RadialRingSize);
        target.Radial.TimeoutMs = RadialMenuConfig.ClampTimeoutMs(RadialTimeoutMs);
        target.Radial.OuterRing16 = RadialOuterRing16;
        target.Radial.HideLabelIfIcon = RadialHideLabelIfIcon;
        target.Radial.ConstrainToScreen = RadialConstrainToScreen;
        target.Radial.AutoMovePointer = RadialAutoMovePointer;
        target.EnableAutoBackup = EnableAutoBackup;
        target.MaxBackups = System.Math.Max(1, MaxBackups);
        target.CtrlActivatePanel = CtrlActivatePanel;
        target.ContextMenu = new ContextMenuConfig
        {
            Enabled = ContextMenuEnabled,
            Trigger = ContextMenuTrigger,
            Hotkey = ContextMenuHotkey,
        };
        target.LauncherEnabled = LauncherEnabled;
        target.LauncherHotkey = string.IsNullOrWhiteSpace(LauncherHotkey) ? null : LauncherHotkey;
        target.MiddleButtonHoldMs = System.Math.Clamp(MiddleButtonHoldMs, 50, 2000);
        target.UiTheme = string.Equals(UiTheme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
        target.AutoRuns = AutoRuns.ToList();
        target.EventTriggers = EventTriggers.ToList();
    }
}
