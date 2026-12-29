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

public partial class App
{
    private void OnSettingsSaved(AppConfig cfg)
    {
   // ★ 这里的“旧值”必须取**上次生效的网格**，不能取 _config.PanelRows
   //   （设置窗口持有同一个 AppConfig 实例，ApplyTo 已就地改过，_config 此时已是新值）。
        int oldRows = _appliedPanelRows > 0 ? _appliedPanelRows : cfg.PanelRows;
        int oldCols = _appliedPanelColumns > 0 ? _appliedPanelColumns : cfg.PanelColumns;

   // 补充：设置保存前预校验全部静态热键的内部冲突与系统占用。
   // （OnEditHotkeyRequested / SetActionHotkey 已有单条预校验，但用户在设置页直接改值后点「保存」走的是本路径。）
        string? settingsConflict = ValidateStaticHotkeys(cfg);
        if (settingsConflict is not null)
        {
            _tray.ShowBalloon("RotoPad", $"保存失败：{settingsConflict}，请到「热键一览」页修改后再保存");
            Logger.Warn($"设置保存被拦截：{settingsConflict}");
            return;
        }

        _config = cfg;
   // 设置页可能已切换界面色调（实时预览），保存时再确保生效一次
        UiTheme.Apply(_config.UiTheme);
        try
        {
            SaveConfigFireAndForget();
            Logger.Info("配置已保存");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "配置保存失败");
        }

        ApplyTrigger();
   // 设置-常规里的「扩展模式入口热键」写在动作页上，随设置保存一并落盘并刷新扩展热键注册。
        _ = SavePageAsync();
        ApplyCtrlActivatePanel();
        ApplyStartupWithWindows(_config.StartWithWindows);
        _contextSvc?.SetRules(_config.ContextPages);
        _textCmd?.SetCommands(_config.TextCommands, _config.ActivationChar);
        _textCmd?.SetEnabled(_config.TextCommandEnabled);
        StartAutomation(runStartupTasks: false);

   // 面板行列改了 → 立刻按新容量重排动作位置（越界的挪进空位，实在放不下的溢到新分组），
   // 否则会出现“某些动作在面板里彻底看不到、在分组管理里却往前跳”的两套口径。
        if (oldRows != _config.PanelRows || oldCols != _config.PanelColumns)
        {
            Logger.Info($"[网格] 检测到行列变化：{oldRows}×{oldCols} → {_config.PanelRows}×{_config.PanelColumns}");

   // 先预检「会不会有动作放不下」，有就问一句再动手。
   // 用户常在小屏上把 5×5 改成 5×4，容量 25→20；静默搬走动作很容易被当成“动作丢了”。
            int overflow = CountGridOverflow(_config.PanelRows, _config.PanelColumns);
            bool proceed = true;
            if (overflow > 0)
            {
                var answer = AppMessageBox.Show(
                    $"网格改为 {_config.PanelRows}×{_config.PanelColumns} 后，每个分组最多放 " +
                    $"{Math.Max(1, _config.PanelRows) * Math.Max(1, _config.PanelColumns)} 个动作。\n\n" +
                    $"当前有 {overflow} 个动作放不下，需要移到其它分组（优先复用有空位的分组，全都满了才新建）。\n\n" +
                    "继续修改吗？（选「否」将保留原来的行列设置，其它设置照常保存）",
                    "RotoPad · 面板网格",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);

                proceed = answer == MessageBoxResult.Yes;
                Logger.Info($"[网格] 预检：{overflow} 个动作放不下，用户选择 = {(proceed ? "继续" : "取消")}");
            }
            else
            {
                Logger.Info("[网格] 预检：新容量放得下当前所有动作，直接重排");
            }

            if (proceed)
            {
                RelayoutSlotsForGrid(notify: true);
                _appliedPanelRows = _config.PanelRows;
                _appliedPanelColumns = _config.PanelColumns;
            }
            else
            {
   // 只回滚行列，其它设置（热键/黑名单等）保持用户刚才的选择
                _config.PanelRows = oldRows;
                _config.PanelColumns = oldCols;
                _appliedPanelRows = oldRows;
                _appliedPanelColumns = oldCols;
                SaveConfigFireAndForget();
                Logger.Info($"[网格] 用户取消：保留 {oldRows}×{oldCols}（{overflow} 个动作放不下）");
                ToastService.Show($"已保留 {oldRows}×{oldCols} 网格；如需缩小请先把多余动作分到别的分组",
                    ToastType.Info, 3600);
            }
        }

   // 设置里可能改了面板风格/透明度/行列：即时套用到仍打开（钉住）的面板并同步内容
        ApplyPanelAppearance();
        RefreshPanel();
        RefreshOpenGroupManagerBadges();
    }

   /// <summary>
   /// 按当前面板网格重排所有分组的动作位置：
   /// 越界/重复/缺失的位置**就近回填**；仍放不进网格的动作优先**塞进已有的还有空位的分组**，
   /// 全都满了才新建「默认N」（避免改一次行列就冒出一串分组）。
   /// 有实际改动才落盘 + 刷新面板。返回移动个数、目标分组名集合、仍然放不下的个数。
   /// </summary>
    private (int Moved, List<string?> Targets, int Unplaced) RelayoutSlotsForGrid(bool notify)
    {
        if (_globalPage is null)
        {
            return (0, new List<string?>(), 0);
        }

        int capacity = Math.Max(1, _config.PanelRows) * Math.Max(1, _config.PanelColumns);
        var before = _globalPage.Actions.ToDictionary(a => a.Id, a => a.Position);

   // 1) 每个分组先做位置归一化，收集“放不下”的动作
        var unresolved = new List<ActionBase>();
        foreach (var key in GroupKeys())
        {
            var inGroup = ActionsInGroup(key);
            if (inGroup.Count == 0)
            {
                continue;
            }

            unresolved.AddRange(SlotPositionNormalizer.Normalize(inGroup, capacity));
        }

   // 2) 溢出：优先塞进已有空位分组（不动其余布局），实在没地方才新建分组
        var targets = new List<string?>();
        var movedNames = new List<string>();
        foreach (var action in unresolved)
        {
            string? target = FindGroupWithFreeSlotOrCreate(action.Group, capacity);
            action.Group = target;
            action.Position = null;
            targets.Add(target);
            movedNames.Add(action.Name);
        }

   // 3) 目标分组重新落位
        foreach (var g in targets.Distinct(StringComparer.Ordinal))
        {
            var inG = ActionsInGroup(g);
            var still = SlotPositionNormalizer.Normalize(inG, capacity);
            if (still.Count > 0)
            {
                Logger.Warn($"[网格] 分组「{g ?? "默认"}」在 {_config.PanelRows}×{_config.PanelColumns} 下仍放不下 " +
                            $"{still.Count} 个动作：{string.Join("、", still.Select(a => a.Name))}（面板上不可见）");
            }
        }

        bool changed = unresolved.Count > 0
                       || _globalPage.Actions.Any(a => !before.TryGetValue(a.Id, out var p) || p != a.Position);
        if (!changed)
        {
            return (0, new List<string?>(), 0);
        }

        int unplaced = _globalPage.Actions.Count(a => a.Position is null);
        Logger.Info($"[网格] {_config.PanelRows}×{_config.PanelColumns}（容量 {capacity}）：已重排动作位置" +
                    (movedNames.Count > 0
                        ? $"，{movedNames.Count} 个动作移到「{string.Join("」「", targets.Distinct().Select(t => t ?? "默认"))}」：{string.Join("、", movedNames)}"
                        : string.Empty));

        _ = SavePageAsync();
        NormalizeCurrentGroup();
        RefreshPanel();

        if (notify)
        {
            if (movedNames.Count == 0)
            {
                ToastService.Show($"网格改为 {_config.PanelRows}×{_config.PanelColumns}，动作位置已重新排布",
                    ToastType.Info, 3000);
            }
            else
            {
                ToastService.Show(
                    $"网格改为 {_config.PanelRows}×{_config.PanelColumns}；{movedNames.Count} 个动作放不下，" +
                    $"已移到「{string.Join("」「", targets.Distinct().Select(t => t ?? "默认"))}」（可在分组管理里调整）",
                    ToastType.Warning, 3600);
            }
        }

        return (movedNames.Count, targets.Distinct().ToList(), unplaced);
    }

   /// <summary>某分组内的动作（<paramref name="key"/> 为 null 表示默认分组）。</summary>
    private List<ActionBase> ActionsInGroup(string? key)
        => _globalPage!.Actions
            .Where(a => string.Equals(NormalizeGroup(a.Group), key, StringComparison.Ordinal))
            .ToList();

   /// <summary>
   /// 给放不进网格的动作找一个“收容分组”：优先复用**不是它原来所在分组**、且还有空位的分组；
   /// 全满才新建「默认N」。宁可让动作挤进已有分组，也不要每改一次行列就多出一串新分组。
   /// </summary>
    private string? FindGroupWithFreeSlotOrCreate(string? sourceGroup, int capacity)
    {
        var pick = SlotOverflowPlanner.PickTarget(
            GroupKeys().ToList(),
            key => ActionsInGroup(key).Count,
            sourceGroup,
            capacity);

        return pick.NeedsNewGroup ? CreateOverflowGroup() : pick.Group;
    }

   /// <summary>
   /// 预检：把网格改成 <paramref name="rows"/>×<paramref name="cols"/> 后，有多少动作会放不下（按分组逐一算）。
   /// 用于保存设置时先问用户，避免“一保存就把动作搬走/藏起来”。
   /// </summary>
    private int CountGridOverflow(int rows, int cols)
    {
        if (_globalPage is null)
        {
            return 0;
        }

        int capacity = Math.Max(1, rows) * Math.Max(1, cols);
        int overflow = 0;
        foreach (var key in GroupKeys())
        {
            int count = ActionsInGroup(key).Count;
            if (count > capacity)
            {
                overflow += count - capacity;
            }
        }

        return overflow;
    }

   /// <summary>当前动作页涉及的分组键（null = 默认分组）。</summary>
    private IEnumerable<string?> GroupKeys()
    {
        yield return null;
        foreach (var g in _globalPage!.Groups.Where(g => !string.IsNullOrWhiteSpace(g)))
        {
            yield return g;
        }
    }

   /// <summary>新建一个用于容纳“放不进网格”的动作的分组（默认N，避开重名）。</summary>
    private string CreateOverflowGroup()
    {
        int n = _globalPage!.Groups.Count + 1;
        while (_globalPage.Groups.Any(g => string.Equals(g, $"默认{n}", StringComparison.Ordinal)))
        {
            n++;
        }

        var name = $"默认{n}";
        _globalPage.Groups.Add(name);
        Logger.Info($"[网格] 已新建分组「{name}」容纳放不进网格的动作");
        return name;
    }
   /// <summary>
   /// 判断当前是否命中黑名单（或处于全屏且开启全屏禁用）。
   /// 同时检查“前台（焦点）窗口”与“光标下窗口”：鼠标移到目标程序上但尚未
   /// 左键点击聚焦时，前台窗口仍是上一个程序，仅看前台会漏判，故补充光标下窗口。
   /// </summary>
    private bool IsBlacklisted(System.Drawing.Point cursor)
    {
   // 仅以“光标下的窗口”判定黑名单：中键单击实际落在光标所在窗口，与“焦点(前台)窗口”无关。
   // 否则当用户把鼠标移到非黑名单程序（如 EverEdit）但尚未左键点击聚焦时，前台窗口仍是
   // 上一个黑名单程序（如 chrome），GetForeground 会误判为黑名单而吞掉中键、导致
   // “需先点一下才能呼出面版”（见黑名单移出复验）。光标悬停黑名单程序时，
   // GetWindowAtPoint 已能正确命中，故移除原 GetForeground 检查。
        return CheckWindow(ForegroundWindowHelper.GetWindowAtPoint(cursor));
    }

    private bool CheckWindow((string Name, string Title, bool Fullscreen) w)
    {
        var (name, title, full) = w;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (_config.DisableInFullscreen && full)
        {
            Logger.Info($"前台全屏({name})，已禁用");
            return true;
        }

        foreach (var entry in _config.Blacklist)
        {
            if (string.IsNullOrWhiteSpace(entry.ProcessName))
            {
                continue;
            }

            if (MatchProcess(name, entry.ProcessName) &&
                (string.IsNullOrWhiteSpace(entry.WindowTitle) ||
                 title.Contains(entry.WindowTitle, StringComparison.OrdinalIgnoreCase)))
            {
   // 只记进程名：窗口标题常含文档名、网页标题、邮件主题等隐私内容，不写进日志
                Logger.Info($"命中黑名单进程：{name}");
                return true;
            }
        }

        return false;
    }

    private static bool MatchProcess(string actual, string pattern)
    {
        actual = actual.Replace(".exe", string.Empty, StringComparison.OrdinalIgnoreCase);
        pattern = pattern.Replace(".exe", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (pattern.EndsWith("*", StringComparison.OrdinalIgnoreCase))
        {
            var prefix = pattern.TrimEnd('*');
            return actual.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return actual.Equals(pattern, StringComparison.OrdinalIgnoreCase);
    }

   /// <summary>
   /// 迁移/规范化黑名单：浏览器（Chrome/Edge/Firefox 等）为多进程、多标签，
   /// 若条目带“窗口标题”则只会命中某一个标签。这里把浏览器条目的标题清空，
   /// 改为按进程名屏蔽整个浏览器。仅影响已有配置，新添加的条目本就只记进程名。
   /// </summary>
    private static bool NormalizeBlacklist(AppConfig config)
    {
        bool changed = false;
        foreach (var entry in config.Blacklist)
        {
            if (string.IsNullOrWhiteSpace(entry.ProcessName) || string.IsNullOrWhiteSpace(entry.WindowTitle))
            {
                continue;
            }

            var p = entry.ProcessName.Replace(".exe", string.Empty, StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
            if (BrowserProcesses.Contains(p))
            {
                Logger.Info($"黑名单条目「{entry.ProcessName}」为浏览器，已忽略窗口标题以覆盖多标签/多进程");
                entry.WindowTitle = string.Empty;
                changed = true;
            }
        }

        return changed;
    }

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "iexplore", "edge"
    };

   /// <summary>
   /// 外观风格改名换 Id（paper→paperglow / obsidian→obsidiannight / grove→grovemist /
   /// glacier→glacierlight / brushshelf→deepglow），启动时把配置里的旧 Id 就地升级成新 Id。
   /// 只做 Id 映射、配色不变；写回是为了让配置文件保持干净（Resolve 本身也能映射旧值）。
   /// </summary>
    private static bool NormalizeStyleIds(AppConfig config)
    {
        string oldPanel = config.PanelStyle;
        string oldWheel = config.Radial.WheelStyle;

        string newPanel = PanelStyles.Resolve(oldPanel).Id;
        string newWheel = RadialWheelTheme.Resolve(oldWheel).Id;

        config.PanelStyle = newPanel;
        config.Radial.WheelStyle = newWheel;

        bool changed = !string.Equals(oldPanel, newPanel, StringComparison.Ordinal)
                    || !string.Equals(oldWheel, newWheel, StringComparison.Ordinal);
        if (changed)
        {
            Logger.Info($"风格 Id 升级：面板 {oldPanel} → {newPanel}；轮盘 {oldWheel} → {newWheel}");
        }
        return changed;
    }

    private void ApplyStartupWithWindows(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key is null)
            {
                return;
            }

            if (enable)
            {
                var exe = Environment.ProcessPath;
                if (exe is not null)
                {
                    key.SetValue("RotoPad", $"\"{exe}\"");   // 注册表 Run 值含空格路径必须加引号
                }
            }
            else
            {
                key.DeleteValue("RotoPad", false);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "设置开机自启失败");
        }
    }
}
