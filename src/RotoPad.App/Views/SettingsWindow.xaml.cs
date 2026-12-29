using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.App.ViewModels;
using RotoPad.Core.Models;
using RotoPad.Storage.Backup;

namespace RotoPad.App.Views;

/// <summary>设置窗口：左侧导航 + 右侧分区内容（常规 / 黑名单 / 上下文动作页 / 文本指令 / 自动运行与事件触发）。
/// 「外观」分区整体移入「分组与动作管理」窗口头部，本窗口不再提供面板透明度/主题/图标管理入口。</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly AppConfig _original;
    private readonly System.Action<AppConfig> _onSave;
    private readonly Dictionary<string, string> _actionNames;
    private readonly System.Collections.Generic.List<ActionBase> _availableActionObjects = new();
    private readonly System.Collections.Generic.List<ActionPage> _allPages = new();
    private readonly System.Action<HotkeyRow>? _onEditHotkey;
   /// <summary>扩展模式入口热键所属的主动作页（设置-常规里编辑，原在分组管理→轮盘菜单）。</summary>
    private readonly ActionPage? _mainPage;
   /// <summary>保存前的校验（热键冲突/占用等）。入参是写入了本次设置的草稿配置；返回非 null 表示校验失败的原因。</summary>
    private readonly System.Func<AppConfig, string?>? _validate;

   /// <summary>主题切换是否已随保存落盘（未保存关闭时回滚到进入窗口时的色调）。</summary>
    private bool _themeSaved;

   // ---- 关于 / 更新状态 ----
    private UpdateInfo? _availableUpdate;
    private CancellationTokenSource? _updateCts;
    private bool _isCheckingUpdate;
    private bool _isUpdating;
    private bool _isRestartingForUpdate;

    public SettingsWindow(AppConfig config, System.Action<AppConfig> onSave,
        System.Collections.Generic.IEnumerable<string?>? availableGroups = null,
        System.Collections.Generic.IEnumerable<string?>? availableActions = null,
        System.Collections.Generic.IEnumerable<ActionBase>? availableActionObjects = null,
        System.Collections.Generic.IEnumerable<ActionPage>? allPages = null,
        System.Action<HotkeyRow>? onEditHotkey = null,
        ActionPage? mainPage = null,
        System.Func<AppConfig, string?>? validate = null)
    {
   // 自动运行/事件触发摘要转换器——必须在 InitializeComponent 前注册为资源
        Resources["AutoRunSummaryConv"] = new AutoRunSummaryConverterStub();
        Resources["TriggerSummaryConv"] = new TriggerSummaryConverterStub();

        InitializeComponent();
        Icon = AppIcon.WpfIcon;
        RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, closeButton: TitleCloseButton, allowMaximize: false);

        _original = config;
        _vm = new SettingsViewModel(config);
        _onSave = onSave;
        _validate = validate;
        UpdateThemeButtons();
   // 未点保存直接关闭（取消 / 右上角 X）时回滚界面色调预览
        Closed += (_, _) =>
        {
            if (!_themeSaved)
            {
                UiTheme.Apply(_original.UiTheme);
            }
        };
        _onEditHotkey = onEditHotkey;
        AboutVersionText.Text = "v" + BuildStamp.Version;
        Closed += (_, _) =>
        {
            _updateCts?.Cancel();
            _updateCts?.Dispose();
            _updateCts = null;
        };
        if (allPages is not null)
        {
            _allPages.AddRange(allPages);
        }

   // 扩展模式入口热键（主动作页）读到「常规」分区控件（延迟生效，点保存才写回页面）
        _mainPage = mainPage ?? _allPages.FirstOrDefault(p => p.Scope == "global") ?? _allPages.FirstOrDefault();
        ExtHotkeyText.Text = _mainPage?.ExtendedHotkey ?? string.Empty;

        DataContext = _vm;
   // 填充热键一览（含内部冲突标注）。
        _vm.RefreshHotkeyOverview(config, _allPages);

   // 填充上下文动作页的分组下拉（默认 + 现有命名分组）
        _vm.AvailableGroups.Add("默认");
        if (availableGroups is not null)
        {
            foreach (var g in availableGroups)
                if (!string.IsNullOrWhiteSpace(g) && g != "默认")
                    _vm.AvailableGroups.Add(g!);
        }

   // 填充文本指令的动作下拉（含"(无)"占位，表示不绑定动作）
        _vm.AvailableActions.Add("(无)");
        if (availableActions is not null)
        {
            foreach (var a in availableActions)
                if (!string.IsNullOrWhiteSpace(a))
                    _vm.AvailableActions.Add(a!);
        }

        CmbCmdAction.ItemsSource = _vm.AvailableActions;

   // 构建动作 Id→Name 字典（供自动运行/事件触发的摘要转换器与编辑器使用）。
   // 使用 ActionBase.Id（GUID）作为稳定键，避免动作删除后 "action-N" 序号偏移导致引用失效（#190）。
        _actionNames = new Dictionary<string, string>();
        if (availableActionObjects is not null)
        {
            foreach (var a in availableActionObjects)
                _actionNames[a.Id] = a.Name;
        }
   // 兼容旧配置中仍存储 "action-N" 格式引用的：按名称回退匹配
        if (availableActions is not null)
        {
            int idx = 0;
            foreach (var a in availableActions)
            {
                if (!string.IsNullOrWhiteSpace(a) && !_actionNames.ContainsValue(a!))
                    _actionNames[$"action-{idx++}"] = a!;
            }
        }
   // 注入到转换器 stub，使其能解析摘要文本
        if (Resources["AutoRunSummaryConv"] is AutoRunSummaryConverterStub asc) asc.SetNames(_actionNames);

   // 轮盘动作编辑器所需的真实动作对象（含 Id，供绑定到轮盘位置）
        if (availableActionObjects is not null)
        {
            _availableActionObjects.AddRange(availableActionObjects);
        }
        if (Resources["TriggerSummaryConv"] is TriggerSummaryConverterStub tsc) tsc.SetNames(_actionNames);

        TriggerCombo.ItemsSource = new[]
        {
            new { Label = "鼠标中键", Value = TriggerType.MiddleButton },
            new { Label = "全局热键", Value = TriggerType.Hotkey },
            new { Label = "两者", Value = TriggerType.Both },
        };
        TriggerCombo.DisplayMemberPath = "Label";
        TriggerCombo.SelectedValuePath = "Value";
        TriggerCombo.SetBinding(
            Selector.SelectedValueProperty,
            new System.Windows.Data.Binding("Trigger") { Mode = BindingMode.TwoWay });

   // 上下文右键菜单触发方式
        ContextMenuTriggerCombo.ItemsSource = new[]
        {
            new { Label = "指定热键", Value = ContextMenuTriggerType.Hotkey },
            new { Label = "右键", Value = ContextMenuTriggerType.RightButton },
        };
        ContextMenuTriggerCombo.DisplayMemberPath = "Label";
        ContextMenuTriggerCombo.SelectedValuePath = "Value";
        ContextMenuTriggerCombo.SetBinding(
            Selector.SelectedValueProperty,
            new System.Windows.Data.Binding("ContextMenuTrigger") { Mode = BindingMode.TwoWay });

   // 默认选中「常规」分区
        NavList.SelectedIndex = 0;
        ShowSection("General");
    }

   /// <summary>
   /// 由外部直达某个分区（「黑名单设置」热键 → 设置 → 黑名单）。
   /// 按 Tag 选中左侧导航项；找不到对应项则保持当前分区不变。
   /// </summary>
    public void SelectSection(string? sectionTag)
    {
        if (string.IsNullOrWhiteSpace(sectionTag))
        {
            return;
        }

        foreach (var item in NavList.Items)
        {
            if (item is ListBoxItem li
                && string.Equals(li.Tag as string, sectionTag, System.StringComparison.OrdinalIgnoreCase))
            {
                NavList.SelectedItem = li;
                ShowSection(sectionTag);   // 若本就选中该项，SelectionChanged 不会触发，这里兜底
                return;
            }
        }
    }

   /// <summary>左侧导航切换：根据选中项的 Tag 显示对应右侧分区并更新标题。</summary>
    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item)
        {
            return;
        }

        ShowSection(item.Tag as string);
    }

    private void ShowSection(string? tag)
    {
        SectionGeneral.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        SectionBlacklist.Visibility = tag == "Blacklist" ? Visibility.Visible : Visibility.Collapsed;
        SectionContext.Visibility = tag == "Context" ? Visibility.Visible : Visibility.Collapsed;
        SectionTextCommand.Visibility = tag == "TextCommand" ? Visibility.Visible : Visibility.Collapsed;
        SectionAutomation.Visibility = tag == "Automation" ? Visibility.Visible : Visibility.Collapsed;
        SectionBackup.Visibility = tag == "Backup" ? Visibility.Visible : Visibility.Collapsed;
        SectionHotkeys.Visibility = tag == "Hotkeys" ? Visibility.Visible : Visibility.Collapsed;
        SectionAbout.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;

        ThemeSwitchPanel.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;

        TitleText.Text = tag switch
        {
            "General" => "常规",
            "Blacklist" => "黑名单",
            "Context" => "上下文动作页",
            "TextCommand" => "文本指令",
            "Automation" => "自动运行与事件触发",
            "Backup" => "数据与备份",
            "Hotkeys" => "热键一览",
            "About" => "关于",
            _ => "设置"
        };
    }

   /// <summary>热键一览页「修改」：请求 App 捕获新组合键并回写。</summary>
    private void EditHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is HotkeyRow row && _onEditHotkey is not null)
        {
            _onEditHotkey(row);
        }
    }

   /// <summary>由 App 在热键被重映射后调用，重刷一览。</summary>
    public void RefreshHotkeyOverview(AppConfig config, System.Collections.Generic.List<ActionPage> allPages)
    {
        _vm.RefreshHotkeyOverview(config, allPages);
    }

   // ==================== 黑名单 ====================

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var proc = TxtProcess.Text.Trim();
        if (string.IsNullOrWhiteSpace(proc) || proc == "进程名")
        {
            return;
        }

        var title = TxtTitle.Text.Trim();
        if (title == "窗口标题(可选)")
        {
            title = string.Empty;
        }

        _vm.Blacklist.Add(new BlacklistEntry { ProcessName = proc, WindowTitle = title });
        TxtProcess.Text = "进程名";
        TxtTitle.Text = "窗口标题(可选)";
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is BlacklistEntry entry)
        {
            _vm.Blacklist.Remove(entry);
        }
    }

    private async void AddCurrent_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await System.Threading.Tasks.Task.Delay(500);
        var (name, _, _) = ForegroundWindowHelper.GetForeground();
        Show();
        Activate();
        if (string.IsNullOrWhiteSpace(name))
        {
            AppMessageBox.Show("未能捕获前台窗口，请重试（点击按钮后立刻切换到目标窗口）。", "RotoPad");
            return;
        }

        _vm.Blacklist.Add(new BlacklistEntry { ProcessName = name, WindowTitle = string.Empty });
    }

   // ==================== 上下文动作页 ====================

    private void AddCtx_Click(object sender, RoutedEventArgs e)
    {
        var proc = TxtCtxProcess.Text.Trim();
        if (string.IsNullOrWhiteSpace(proc) || proc == "进程名")
        {
            return;
        }

        var group = CmbCtxGroup.SelectedItem as string;
        if (group == "默认") group = null;

        _vm.ContextPages.Add(new ContextPageRule { ProcessName = proc, Group = group });
        TxtCtxProcess.Text = "进程名";
        CmbCtxGroup.SelectedIndex = -1;
    }

    private void RemoveCtx_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is ContextPageRule rule)
        {
            _vm.ContextPages.Remove(rule);
        }
    }

    private async void AddCtxCurrent_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await System.Threading.Tasks.Task.Delay(500);
        var (name, _, _) = ForegroundWindowHelper.GetForeground();
        Show();
        Activate();
        if (string.IsNullOrWhiteSpace(name))
        {
            AppMessageBox.Show("未能捕获前台窗口，请重试（点击按钮后立刻切换到目标窗口）。", "RotoPad");
            return;
        }

        var group = CmbCtxGroup.SelectedItem as string;
        if (group == "默认") group = null;
        _vm.ContextPages.Add(new ContextPageRule { ProcessName = name, Group = group });
    }

   // ==================== 文本指令 ====================

    private void AddCmd_Click(object sender, RoutedEventArgs e)
    {
        var word = TxtCmd.Text.Trim();
        if (string.IsNullOrWhiteSpace(word) || word == "指令词")
        {
            return;
        }

        var action = CmbCmdAction.SelectedItem as string;
        if (action == "(无)")
        {
            action = null;
        }

        _vm.TextCommands.Add(new TextCommand
        {
            Command = word,
            ActionRef = action,
            Trigger = TextCommandTrigger.Space
        });
        TxtCmd.Text = "指令词";
        CmbCmdAction.SelectedIndex = -1;
    }

    private void RemoveCmd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is TextCommand cmd)
        {
            _vm.TextCommands.Remove(cmd);
        }
    }

   // ==================== 自动运行与事件触发（内嵌） ====================

    private void AddAuto_Click(object sender, RoutedEventArgs e)
    {
        var ed = new AutoRunEditorWindow(new AutoRunTask(), _actionNames.Select(kv => (kv.Key, kv.Value)), isNew: true)
        {
            Owner = this,
        };
        if (ed.ShowDialog() == true && ed.Result is not null)
        {
            _vm.AutoRuns.Add(ed.Result);
        }
    }

    private void EditAuto_Click(object sender, RoutedEventArgs e)
    {
        if (LbAuto.SelectedItem is not AutoRunTask sel) return;
        var ed = new AutoRunEditorWindow(sel, _actionNames.Select(kv => (kv.Key, kv.Value)), isNew: false)
        {
            Owner = this,
        };
        if (ed.ShowDialog() == true && ed.Result is not null)
        {
            int i = _vm.AutoRuns.IndexOf(sel);
            if (i >= 0) _vm.AutoRuns[i] = ed.Result;
        }
    }

    private void DelAuto_Click(object sender, RoutedEventArgs e)
    {
        if (LbAuto.SelectedItem is AutoRunTask sel)
        {
            _vm.AutoRuns.Remove(sel);
        }
    }

    private void UpAuto_Click(object sender, RoutedEventArgs e) => Move(LbAuto, _vm.AutoRuns, -1);
    private void DownAuto_Click(object sender, RoutedEventArgs e) => Move(LbAuto, _vm.AutoRuns, 1);

    private void AddTrigger_Click(object sender, RoutedEventArgs e)
    {
        var ed = new EventTriggerEditorWindow(new EventTriggerRule(), _actionNames.Select(kv => (kv.Key, kv.Value)), isNew: true)
        {
            Owner = this,
        };
        if (ed.ShowDialog() == true && ed.Result is not null)
        {
            _vm.EventTriggers.Add(ed.Result);
        }
    }

    private void EditTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (LbTrigger.SelectedItem is not EventTriggerRule sel) return;
        var ed = new EventTriggerEditorWindow(sel, _actionNames.Select(kv => (kv.Key, kv.Value)), isNew: false)
        {
            Owner = this,
        };
        if (ed.ShowDialog() == true && ed.Result is not null)
        {
            int i = _vm.EventTriggers.IndexOf(sel);
            if (i >= 0) _vm.EventTriggers[i] = ed.Result;
        }
    }

    private void DelTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (LbTrigger.SelectedItem is EventTriggerRule sel)
        {
            _vm.EventTriggers.Remove(sel);
        }
    }

    private static void Move<T>(System.Windows.Controls.ListBox lb, System.Collections.ObjectModel.ObservableCollection<T> col, int delta)
    {
        if (lb.SelectedItem is not T sel) return;
        int i = col.IndexOf(sel);
        int j = i + delta;
        if (j < 0 || j >= col.Count) return;
        col.Move(i, j);
    }

   // ==================== 通用 ====================

   /// <summary>切换界面色调（实时预览，保存后写入 config.json）。</summary>
    private void ThemeLight_Click(object sender, RoutedEventArgs e) => SelectTheme("light");

    private void ThemeDark_Click(object sender, RoutedEventArgs e) => SelectTheme("dark");

    private void SelectTheme(string theme)
    {
        _vm.UiTheme = string.Equals(theme, "dark", System.StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        UiTheme.Apply(_vm.UiTheme);
        UpdateThemeButtons();
    }

    private void UpdateThemeButtons()
    {
        if (ThemeLightBtn is null || ThemeDarkBtn is null) return;
        bool dark = string.Equals(_vm.UiTheme, "dark", System.StringComparison.OrdinalIgnoreCase);
        var soft = (Style)FindResource("UiSoftButtonStyle");
        var normal = (Style)FindResource("UiButtonStyle");
        ThemeLightBtn.Style = dark ? normal : soft;
        ThemeDarkBtn.Style = dark ? soft : normal;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
   // 先把设置写入一份草稿副本并校验，通过后才提交到真正生效的配置上。
   // 此前是先就地改写共享的 AppConfig、再由宿主校验：校验失败时窗口照常关闭、内存里留下被拒的配置，
   // 之后任意一次保存就会把它落盘——等于绕过了校验。
        var draft = CloneConfig(_original);
        _vm.ApplyTo(draft);
        if (_validate is not null && _validate(draft) is string error)
        {
            AppMessageBox.Show(
                this,
                "设置未保存：\n\n" + error + "\n\n请修改后重新保存。",
                "RotoPad",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _vm.ApplyTo(_original);
        _themeSaved = true;
   // 扩展模式入口热键写回主动作页（由 App.OnSettingsSaved 落盘页面并重注册扩展热键）
        if (_mainPage is not null)
        {
            var ext = ExtHotkeyText.Text.Trim();
            _mainPage.ExtendedHotkey = string.IsNullOrEmpty(ext) ? null : ext;
        }
        _onSave(_original);
        Close();
    }

   /// <summary>深拷贝一份配置用于“先校验后提交”。AppConfig 本就按 JSON 持久化，往返一次即可。</summary>
    private static AppConfig CloneConfig(AppConfig cfg)
    {
        var options = new System.Text.Json.JsonSerializerOptions();
        return System.Text.Json.JsonSerializer.Deserialize<AppConfig>(
            System.Text.Json.JsonSerializer.Serialize(cfg, cfg.GetType(), options), options) ?? new AppConfig();
    }

   /// <summary>常规页「捕获」：按按钮 Tag 区分目标热键字段，统一打开 HotKeyCaptureWindow。</summary>
    private void HotkeyCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string field) return;
        string current = field switch
        {
            "Hotkey" => _vm.Hotkey ?? string.Empty,
            "ContextMenuHotkey" => _vm.ContextMenuHotkey ?? string.Empty,
            "LauncherHotkey" => _vm.LauncherHotkey ?? string.Empty,
            _ => string.Empty,
        };
        var dlg = new HotKeyCaptureWindow(current, allowNoModifier: false);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && dlg.ResultCombo is not null)
        {
   // ResultCombo 为 "" 表示在捕获框内点了「清除」
            SetHotkeyField(field, dlg.ResultCombo);
        }
    }

   /// <summary>常规页「清除」：清空对应热键字段（只读文本框随绑定刷新）。</summary>
    private void HotkeyClearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string field)
        {
            SetHotkeyField(field, string.Empty);
        }
    }

    private void SetHotkeyField(string field, string value)
    {
        switch (field)
        {
            case "Hotkey":
                _vm.Hotkey = value;
                break;
            case "ContextMenuHotkey":
                _vm.ContextMenuHotkey = value;
                break;
            case "LauncherHotkey":
                _vm.LauncherHotkey = value;
                break;
        }
    }

   /// <summary>捕获扩展模式入口热键（必须含修饰键，与位置键的单键区分）。</summary>
    private void ExtHotkeyCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new HotKeyCaptureWindow(ExtHotkeyText.Text, allowNoModifier: false);
        TransientTopmost.Apply(dlg, this);
        if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.ResultCombo))
        {
            ExtHotkeyText.Text = dlg.ResultCombo;
        }
    }

    private void ExtHotkeyClearBtn_Click(object sender, RoutedEventArgs e)
    {
        ExtHotkeyText.Text = string.Empty;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

   // ==================== 关于 / 检查更新 / 一键更新 ====================

    private void SetUpdateStatus(string text, bool isError = false)
    {
        UpdateStatusText.Text = text;
        if (TryFindResource(isError ? "DangerBrush" : "TextSecondaryBrush") is System.Windows.Media.Brush brush)
        {
            UpdateStatusText.Foreground = brush;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_isCheckingUpdate || _isUpdating) return;

        _isCheckingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        UpdateAvailablePanel.Visibility = Visibility.Collapsed;
        UpdateProgressPanel.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "正在检查更新…";
        if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush neutral)
        {
            UpdateStatusText.Foreground = neutral;
        }

        _updateCts?.Cancel();
        _updateCts?.Dispose();
        var cts = new CancellationTokenSource();
        _updateCts = cts;

        try
        {
            var result = await UpdateService.CheckAsync(BuildStamp.Version, cts.Token);
            if (!IsLoaded) return;

            if (result.IsUpdateAvailable)
            {
                _availableUpdate = result.Info;
                ShowAvailableUpdate(result.Info);
                SetUpdateStatus($"发现新版本 v{result.Info.DisplayVersion}");
            }
            else
            {
                _availableUpdate = null;
                SetUpdateStatus($"已是最新版本（v{BuildStamp.Version}）");
            }
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded) SetUpdateStatus("已取消检查更新");
        }
        catch (UpdateException ex)
        {
            if (IsLoaded) SetUpdateStatus("检查失败：" + ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            Logger.Warn($"检查更新异常：{ex}");
            if (IsLoaded) SetUpdateStatus("检查更新失败，请稍后重试。", isError: true);
        }
        finally
        {
            _isCheckingUpdate = false;
            if (IsLoaded) CheckUpdateButton.IsEnabled = !_isUpdating;
        }
    }

    private void ShowAvailableUpdate(UpdateInfo info)
    {
        _availableUpdate = info;
        UpdateAvailableVersionText.Text = $"发现新版本 v{info.DisplayVersion}";
        var meta = new System.Collections.Generic.List<string>();
        if (info.PublishedAt.HasValue)
        {
            meta.Add("发布于 " + info.PublishedAt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
        }
        if (info.AssetSize > 0)
        {
            meta.Add($"安装包 {info.AssetSize / 1024.0 / 1024.0:0.0} MB");
        }
        UpdateReleaseDateText.Text = string.Join(" · ", meta);
        UpdateReleaseDateText.Visibility = meta.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateReleaseNotesText.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? "（该版本暂无更新说明）"
            : info.ReleaseNotes;
        bool hasAsset = !string.IsNullOrWhiteSpace(info.AssetDownloadUrl);
        InstallUpdateButton.Content = hasAsset ? "一键更新" : "前往下载";
        InstallUpdateButton.ToolTip = hasAsset
            ? "下载并安装新版本（会先弹出确认框）"
            : "该版本未提供自动更新包，点击打开 Release 页面手动下载";
        UpdateAvailablePanel.Visibility = Visibility.Visible;
        UpdateProgressPanel.Visibility = Visibility.Collapsed;
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdating) return;
        var info = _availableUpdate;
        if (info is null) return;

        if (string.IsNullOrWhiteSpace(info.AssetDownloadUrl))
        {
            OpenUrl(info.ReleaseUrl);
            return;
        }

        // 一键更新前先弹出确认框（版本对比、更新说明、保留 Data/Logs 说明）
        var confirm = new UpdateConfirmWindow(info, BuildStamp.Version) { Owner = this };
        TransientTopmost.Apply(confirm, this);
        if (confirm.ShowDialog() != true) return;

        await RunOneClickUpdateAsync(info);
    }

    private async Task RunOneClickUpdateAsync(UpdateInfo info)
    {
        _isUpdating = true;
        CheckUpdateButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgressPanel.Visibility = Visibility.Visible;
        UpdateProgressBar.IsIndeterminate = true;
        UpdateProgressBar.Value = 0;
        UpdateProgressText.Text = "正在下载更新包…";
        SetUpdateStatus($"正在下载 v{info.DisplayVersion}…");

        _updateCts?.Cancel();
        _updateCts?.Dispose();
        var cts = new CancellationTokenSource();
        _updateCts = cts;

        try
        {
            var progress = new Progress<double>(fraction =>
            {
                if (!IsLoaded) return;
                if (fraction < 0)
                {
                    UpdateProgressBar.IsIndeterminate = true;
                    UpdateProgressText.Text = "正在下载更新包…";
                    return;
                }
                int pct = (int)Math.Round(fraction * 100);
                UpdateProgressBar.IsIndeterminate = false;
                UpdateProgressBar.Value = pct;
                UpdateProgressText.Text = $"正在下载更新包… {pct}%";
            });

            var download = await UpdateService.DownloadAsync(info, progress, cts.Token);
            if (!IsLoaded) return;

            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = 100;
            UpdateProgressText.Text = download.ChecksumVerified
                ? "下载并校验完成，正在准备更新并重启…"
                : "下载完成（发布未提供哈希校验值），正在准备更新并重启…";
            SetUpdateStatus("正在应用更新…");

   // WPF Shutdown 不响应 Closing 的取消；先显式处理未保存编辑器，用户拒绝时根本不启动辅助进程
            if (System.Windows.Application.Current is App updateApp
                && !updateApp.TryCloseDirtyEditorsForUpdate(out string? blockedTitle))
            {
                SetUpdateStatus($"已取消更新：「{blockedTitle}」有未保存的修改，请先保存并关闭后再重试。", isError: true);
                UpdateProgressText.Text = "已取消更新（程序文件未被修改）";
                return;
            }

            _ = UpdateService.StartUpdater(download.ZipPath);
            _isRestartingForUpdate = true;
            Logger.Info($"一键更新：已下载 {download.ZipPath}，准备退出以替换文件");
            (System.Windows.Application.Current as App)?.ShutdownForUpdate();
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded)
            {
                SetUpdateStatus("已取消更新下载");
                UpdateProgressPanel.Visibility = Visibility.Collapsed;
            }
        }
        catch (UpdateException ex)
        {
            if (IsLoaded)
            {
                SetUpdateStatus("更新失败：" + ex.Message, isError: true);
                UpdateProgressText.Text = "下载失败";
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "一键更新失败");
            if (IsLoaded)
            {
                SetUpdateStatus("更新失败，请稍后重试或前往 GitHub 手动下载。", isError: true);
                UpdateProgressText.Text = "更新失败";
            }
        }
        finally
        {
            _isUpdating = false;
            if (IsLoaded && !_isRestartingForUpdate)
            {
                CheckUpdateButton.IsEnabled = true;
                InstallUpdateButton.IsEnabled = true;
            }
        }
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            UpdateService.OpenRepository();
        }
        catch (UpdateException ex)
        {
            SetUpdateStatus(ex.Message, isError: true);
        }
    }

    private void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"打开链接失败：{ex.Message}");
            SetUpdateStatus("无法打开浏览器，请手动访问：" + url, isError: true);
        }
    }

   /// <summary>立即手动备份一次。无视开关，直接生成一份 Data 快照。</summary>
    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        if (BackupStatus is null)
        {
            return;
        }

        BackupStatus.Text = "备份中…";
        try
        {
            var max = _vm.MaxBackups > 0 ? _vm.MaxBackups : 10;
            await DataBackupService.SnapshotAsync(max, throwOnFailure: true);
            BackupStatus.Text = $"已备份到 Data/backups（{DateTime.Now:HH:mm:ss}）";
        }
        catch (Exception ex)
        {
            BackupStatus.Text = "备份失败：" + ex.Message;
        }
    }
}

// 摘要转换器 Stub（延迟注入动作名字典，避免在构造函数前无法获取 AvailableActions）

/// <summary>把 AutoRunTask 渲染为列表摘要文本（延迟注入名字典版本）。</summary>
public sealed class AutoRunSummaryConverterStub : IValueConverter
{
    private Dictionary<string, string> _names = new();

    public void SetNames(Dictionary<string, string> names) => _names = names;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not AutoRunTask t) return string.Empty;
        var name = _names.TryGetValue(t.ActionRef ?? string.Empty, out var n) ? n : (t.ActionRef ?? "(未指定动作)");
        var kind = t.Kind == AutoRunKind.Scheduled ? "定时" : "启动后";
        var extra = t.Kind == AutoRunKind.Scheduled
            ? $" · Cron: {(string.IsNullOrWhiteSpace(t.Cron) ? "?" : t.Cron)}"
            : (t.OnlyOncePerBoot ? " · 每次启动" : string.Empty);
        var delay = t.DelaySeconds > 0 ? $" · 延时{t.DelaySeconds}s" : string.Empty;
        return $"[{kind}] {name}{extra}{delay}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

/// <summary>把 EventTriggerRule 渲染为列表摘要文本（延迟注入名字典版本）。</summary>
public sealed class TriggerSummaryConverterStub : IValueConverter
{
    private Dictionary<string, string> _names = new();

    public void SetNames(Dictionary<string, string> names) => _names = names;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not EventTriggerRule r) return string.Empty;
        var name = _names.TryGetValue(r.ActionRef ?? string.Empty, out var n) ? n : (r.ActionRef ?? "(未指定动作)");
        var desc = string.IsNullOrWhiteSpace(r.Description) ? string.Empty : $"（{r.Description}）";
        var cond = r.Conditions.Count > 0 ? $" · 条件 {r.Conditions.Count}" : string.Empty;
        return $"[{r.EventType}]{desc} → {name}{cond}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}
