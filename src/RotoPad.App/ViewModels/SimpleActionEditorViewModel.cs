using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using RotoPad.App.Infrastructure;
using RotoPad.App.Services;
using RotoPad.Core.Models;
using RotoPad.Core.Notifications;
using RotoPad.Core.Paths;

namespace RotoPad.App.ViewModels;

/// <summary>
/// 简单动作编辑器视图模型。
/// 以“克隆”方式包裹源 SimpleAction：UI 绑定到工作副本，仅当用户点击“保存”时
/// 才把工作副本写回源对象（避免取消时污染原数据）。
/// </summary>
public sealed class SimpleActionEditorViewModel : ObservableObject
{
    private readonly SimpleAction _original;
    private readonly SimpleAction _working;
    private readonly FolderListDef _folderList;
    private readonly TextListDef _textList;

    public SimpleActionEditorViewModel(SimpleAction original)
    {
        _original = original ?? throw new ArgumentNullException(nameof(original));
        _working = Clone(original);

   // 文件夹列表工作副本；即使当前不是该类型也保留，切换类型时不丢已填内容
        _folderList = _working.Simple.FolderList ?? new FolderListDef();
        _working.Simple.FolderList = _folderList;
        FolderListItems = new ObservableCollection<FolderListRow>(_folderList.Items.Select(i => new FolderListRow(i)));

   // 文本列表工作副本。旧配置只有单条 Text 时，用它初始化成第一项，
   // 用户打开编辑器就能直接看到并继续添加更多条（保存时会把列表写回 TextList）。
        _textList = _working.Simple.TextList ?? new TextListDef();
        _working.Simple.TextList = _textList;

   // 「发送按键」类型的 Text 是按键序列（如 ^c），与文本列表无关，不能把它当成旧版单条文本塞进列表首项，
   // 否则保存时 SyncTextListModel 会用这个首项覆盖掉用户刚编辑的按键序列。
        if (_working.Simple.Type == SimpleActionType.SendText
            && _textList.Items.Count == 0
            && !string.IsNullOrWhiteSpace(_working.Simple.Text))
        {
            _textList.Items.Add(new TextListItem { Text = _working.Simple.Text });
        }

        TextListItems = new ObservableCollection<TextListItemRow>(_textList.Items.Select(i => new TextListItemRow(i)));
        _selectedTextItem = TextListItems.FirstOrDefault();
        _baseline = Snapshot();
    }

    /// <summary>直接绑定到工作副本，便于 XAML 以 {Binding Working.Simple.Exe} 等方式双向绑定。</summary>
    public SimpleAction Working => _working;

    /// <summary>用户是否已点击保存（App 据此决定是否需要把页面落盘）。</summary>
    public bool WasSaved { get; private set; }

    /// <summary>由宿主注入的统一持久化入口；返回 false 时本次保存会回滚原动作。</summary>
    public Func<Task<bool>>? PersistAsync { get; set; }

    public string? LastSaveError { get; private set; }

    private readonly string _baseline;

   /// <summary>工作副本相对打开时是否有改动（关窗时据此提示「有未保存的修改」）。</summary>
    public bool HasUnsavedChanges => !string.Equals(_baseline, Snapshot(), StringComparison.Ordinal);

    private static readonly JsonSerializerOptions SnapshotJson = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

   /// <summary>工作副本的序列化指纹。构造时的归一化（空列表补默认值等）之后取基线，所以打开即不算脏。</summary>
    private string Snapshot() => JsonSerializer.Serialize(_working, SnapshotJson);

    public string Name
    {
        get => _working.Name;
        set => _working.Name = value;
    }

    public SimpleActionType Type
    {
        get => _working.Simple.Type;
        set
        {
            if (_working.Simple.Type == value)
            {
                return;
            }

            _working.Simple.Type = value;
            if (value == SimpleActionType.OpenFolderList && _working.Simple.FolderList is null)
            {
                _working.Simple.FolderList = _folderList;
            }

            if (value == SimpleActionType.SendText && _working.Simple.TextList is null)
            {
                _working.Simple.TextList = _textList;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLaunchApp));
            OnPropertyChanged(nameof(IsOpenUrl));
            OnPropertyChanged(nameof(IsSendKeys));
            OnPropertyChanged(nameof(IsSendText));
            OnPropertyChanged(nameof(IsRunScript));
            OnPropertyChanged(nameof(IsFolderList));
            OnPropertyChanged(nameof(EffectiveIconPath));
        }
    }

    public bool IsLaunchApp => Type == SimpleActionType.LaunchApp;
    public bool IsOpenUrl => Type == SimpleActionType.OpenUrl;
    public bool IsSendKeys => Type == SimpleActionType.SendKeys;
    public bool IsSendText => Type == SimpleActionType.SendText;
    public bool IsRunScript => Type == SimpleActionType.RunScript;
    public bool IsFolderList => Type == SimpleActionType.OpenFolderList;

   // ==================== 文本列表 ====================

   /// <summary>文本项（与 <see cref="TextListDef.Items"/> 一一对应）。</summary>
    public ObservableCollection<TextListItemRow> TextListItems { get; }

    private TextListItemRow? _selectedTextItem;

   /// <summary>当前编辑的文本项；下方「文本内容」编辑框绑定到它的 <see cref="TextListItemRow.Text"/>。</summary>
    public TextListItemRow? SelectedTextItem
    {
        get => _selectedTextItem;
        set
        {
            if (SetProperty(ref _selectedTextItem, value))
            {
                OnPropertyChanged(nameof(HasSelectedTextItem));
            }
        }
    }

    public bool HasSelectedTextItem => _selectedTextItem is not null;

   /// <summary>
   /// 输入方式下拉的选项。用匿名对象 + DisplayMemberPath/SelectedValuePath，
   /// 与分组管理里的风格下拉同一写法（KeyValuePair 没有 Label 属性，直接绑会显示成类型名）。
   /// </summary>
    public object[] TextInputModeOptions { get; } =
    [
        new { Label = "自动（长文本走粘贴）", Value = TextInputMode.Auto },
        new { Label = "逐字键入（兼容性最好）", Value = TextInputMode.Type },
        new { Label = "剪贴板粘贴（最快）", Value = TextInputMode.Paste }
    ];

   /// <summary>文本注入方式（Auto / Type / Paste）。</summary>
    public TextInputMode TextInputMode
    {
        get => _textList.InputMode;
        set
        {
            if (_textList.InputMode == value) return;
            _textList.InputMode = value;
            OnPropertyChanged();
        }
    }

   /// <summary>新增一条空文本项并选中它（列表为空时给个可编辑的起点）。</summary>
    public TextListItemRow AddTextItem()
    {
        var row = new TextListItemRow(new TextListItem());
        TextListItems.Add(row);
        SyncTextListModel();
        SelectedTextItem = row;
        return row;
    }

   /// <summary>删除当前选中的文本项。</summary>
    public void RemoveTextItem()
    {
        if (_selectedTextItem is null)
        {
            return;
        }

        int index = TextListItems.IndexOf(_selectedTextItem);
        TextListItems.Remove(_selectedTextItem);
        SyncTextListModel();

        if (TextListItems.Count == 0)
        {
            SelectedTextItem = null;
            return;
        }

        SelectedTextItem = TextListItems[Math.Clamp(index, 0, TextListItems.Count - 1)];
    }

   /// <summary>上移 / 下移当前选中的文本项（delta = -1 / +1）。</summary>
    public void MoveTextItem(int delta)
    {
        if (_selectedTextItem is null)
        {
            return;
        }

        int from = TextListItems.IndexOf(_selectedTextItem);
        int to = from + delta;
        if (from < 0 || to < 0 || to >= TextListItems.Count)
        {
            return;
        }

        TextListItems.Move(from, to);
        SyncTextListModel();
        SelectedTextItem = _selectedTextItem;
    }

   /// <summary>批量粘贴：按行拆分，每行一条（跳过空行），返回实际新增数量。</summary>
    public int AddTextItemsFromLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        int added = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            TextListItems.Add(new TextListItemRow(new TextListItem { Text = line }));
            added++;
        }

        if (added > 0)
        {
            SyncTextListModel();
            SelectedTextItem ??= TextListItems.FirstOrDefault();
        }

        return added;
    }

   /// <summary>把 UI 集合同步回 <see cref="TextListDef.Items"/>（保存前与增删后都要调用）。</summary>
    public void SyncTextListModel()
    {
        _textList.Items = TextListItems.Select(r => r.Model).ToList();

   // 「发送按键」类型的 Text 是按键序列，不参与文本列表同步，不能被列表首项覆盖。
        if (_working.Simple.Type != SimpleActionType.SendText)
        {
            return;
        }

   // 旧字段 Text 与列表第一项保持同步：便于旧版本读取、搜索预览与「只有一条」时的直接输入
        _working.Simple.Text = _textList.Items.FirstOrDefault()?.Text ?? string.Empty;
        OnPropertyChanged(nameof(Text));
    }

   // ==================== 文件夹列表 ====================

   /// <summary>列表项（与 <see cref="FolderListDef.Items"/> 一一对应）。</summary>
    public ObservableCollection<FolderListRow> FolderListItems { get; }

    private FolderListRow? _selectedFolderItem;
    public FolderListRow? SelectedFolderItem
    {
        get => _selectedFolderItem;
        set => SetProperty(ref _selectedFolderItem, value);
    }

    public bool FolderIncludeFiles
    {
        get => _folderList.IncludeFiles;
        set
        {
            if (_folderList.IncludeFiles == value) return;
            _folderList.IncludeFiles = value;
            OnPropertyChanged();
        }
    }

    public bool FolderShowFullPath
    {
        get => _folderList.ShowFullPath;
        set
        {
            if (_folderList.ShowFullPath == value) return;
            _folderList.ShowFullPath = value;
            OnPropertyChanged();
        }
    }

    public bool FolderShowSearch
    {
        get => _folderList.ShowSearch;
        set
        {
            if (_folderList.ShowSearch == value) return;
            _folderList.ShowSearch = value;
            OnPropertyChanged();
        }
    }

   /// <summary>非交互入口（自动运行/事件触发）命中时的下标；-1 表示跳过。</summary>
    public int AutoRunIndex
    {
        get => _folderList.AutoRunIndex;
        set
        {
            if (_folderList.AutoRunIndex == value) return;
            _folderList.AutoRunIndex = value;
            OnPropertyChanged();
        }
    }

    public List<KeyValuePair<string, FileManagerKind>> FileManagerKinds { get; } = new()
    {
        new KeyValuePair<string, FileManagerKind>("跟随系统（资源管理器 / 默认关联）", FileManagerKind.SystemDefault),
        new KeyValuePair<string, FileManagerKind>("Windows 资源管理器", FileManagerKind.Explorer),
        new KeyValuePair<string, FileManagerKind>("Total Commander", FileManagerKind.TotalCommander),
        new KeyValuePair<string, FileManagerKind>("Q-Dir", FileManagerKind.QDir),
        new KeyValuePair<string, FileManagerKind>("自定义…", FileManagerKind.Custom)
    };

    public FileManagerKind SelectedFileManagerKind
    {
        get => _folderList.FileManager?.Kind ?? FileManagerKind.SystemDefault;
        set
        {
            var fm = EnsureFileManager();
            if (fm.Kind == value) return;

   // 自定义模板只对 Custom 有意义；切换类型时同步一个可读的默认模板，避免空模板
            bool wasCustom = fm.Kind == FileManagerKind.Custom;
            fm.Kind = value;
            if (value == FileManagerKind.Custom && string.IsNullOrWhiteSpace(fm.ArgumentTemplate))
            {
                fm.ArgumentTemplate = FileManagerArgumentBuilder.GetDefaultTemplate(value);
            }
            else if (wasCustom && string.IsNullOrWhiteSpace(fm.ArgumentTemplate))
            {
                fm.ArgumentTemplate = FileManagerArgumentBuilder.GetDefaultTemplate(value);
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomFileManager));
            OnPropertyChanged(nameof(FileManagerExe));
            OnPropertyChanged(nameof(FileManagerTemplate));
            OnPropertyChanged(nameof(FileManagerBulkTemplate));
        }
    }

    public bool IsCustomFileManager => SelectedFileManagerKind == FileManagerKind.Custom;

   /// <summary>可执行文件；留空时按类型自动探测（PATH / 常见安装目录）。</summary>
    public string FileManagerExe
    {
        get => _folderList.FileManager?.ExePath ?? string.Empty;
        set
        {
            string v = value ?? string.Empty;
            if (FileManagerExe == v) return;
            EnsureFileManager().ExePath = v;
            OnPropertyChanged();
        }
    }

   /// <summary>自定义参数模板（仅 Custom 生效）。</summary>
    public string FileManagerTemplate
    {
        get => _folderList.FileManager?.ArgumentTemplate ?? string.Empty;
        set
        {
            string v = value ?? string.Empty;
            if (FileManagerTemplate == v) return;
            EnsureFileManager().ArgumentTemplate = v;
            OnPropertyChanged();
        }
    }

   /// <summary>
   /// 「一键打开所有文件夹」的批量模板（仅 Custom 生效）：
   /// 支持 {paths}（全部路径，已加引号）与 {count}；留空 = 逐个打开。
   /// </summary>
    public string FileManagerBulkTemplate
    {
        get => _folderList.FileManager?.BulkArgumentTemplate ?? string.Empty;
        set
        {
            string v = value ?? string.Empty;
            if (FileManagerBulkTemplate == v) return;
            EnsureFileManager().BulkArgumentTemplate = v;
            OnPropertyChanged();
        }
    }

    private FileManagerProfile EnsureFileManager()
    {
        _folderList.FileManager ??= new FileManagerProfile();
        return _folderList.FileManager;
    }

   /// <summary>批量添加路径（自动展开环境变量、去重、跳过空行），返回实际新增数量。</summary>
    public int AddPaths(IEnumerable<string> paths)
    {
        var existing = new HashSet<string>(
            FolderListItems.Select(r => r.Model.Path),
            StringComparer.OrdinalIgnoreCase);

        int added = 0;
        foreach (var raw in paths)
        {
            string path = FolderListResolver.ExpandPath(raw);
            if (string.IsNullOrWhiteSpace(path) || !existing.Add(path))
            {
                continue;
            }

            var item = new FolderListItem { Path = path };
            _folderList.Items.Add(item);
            FolderListItems.Add(new FolderListRow(item));
            added++;
        }

        if (added > 0)
        {
            SelectedFolderItem = FolderListItems.LastOrDefault();
            OnPropertyChanged(nameof(FolderListItems));
        }

        return added;
    }

   /// <summary>删除当前选中项。</summary>
    public void RemoveSelectedPath()
    {
        var row = SelectedFolderItem;
        if (row is null) return;

        int index = FolderListItems.IndexOf(row);
        _folderList.Items.Remove(row.Model);
        FolderListItems.Remove(row);

        if (FolderListItems.Count > 0)
        {
            SelectedFolderItem = FolderListItems[Math.Min(index, FolderListItems.Count - 1)];
        }
        else
        {
            SelectedFolderItem = null;
        }
    }

   /// <summary>上移/下移当前选中项（delta = -1 / +1）。</summary>
    public void MoveSelectedPath(int delta)
    {
        var row = SelectedFolderItem;
        if (row is null) return;

        int index = FolderListItems.IndexOf(row);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= FolderListItems.Count) return;

        FolderListItems.Move(index, target);
        _folderList.Items.Remove(row.Model);
        _folderList.Items.Insert(target, row.Model);
        SelectedFolderItem = row;
    }

   /// <summary>
   /// 实际用于显示的图标路径：
   /// “启动程序”且未显式选择图标时，默认回退到程序自身（Exe）的图标；
   /// 其余情况直接用 Icon 字段。留空（且非启动程序）则无预览。
   /// </summary>
    public string? EffectiveIconPath =>
        (string.IsNullOrWhiteSpace(Icon) && Type == SimpleActionType.LaunchApp && !string.IsNullOrWhiteSpace(Exe))
            ? Exe
            : Icon;

    public string Exe
    {
        get => _working.Simple.Exe;
        set
        {
            _working.Simple.Exe = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectiveIconPath));

   // 自动填充动作名：当名称仍为默认值且用户设置了程序路径时，用文件名（不含扩展名）作为名称
            if (!string.IsNullOrWhiteSpace(value) &&
                (_working.Name == "新动作" || string.IsNullOrWhiteSpace(_working.Name)))
            {
                string fileName = ResolveToExePath(value);
                _working.Name = Path.GetFileNameWithoutExtension(fileName);
                OnPropertyChanged(nameof(Name));
            }
        }
    }

   /// <summary>
   /// 解析路径为实际可执行文件路径：
   /// - .lnk 快捷方式 → 解析目标
   /// - .exe/.com/.bat 等直接返回
   /// </summary>
    private static string ResolveToExePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;

        try
        {
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                return ShortcutResolver.Resolve(path);
        }
        catch { /* 解析失败则用原路径 */ }

        return path;
    }

    public string Args
    {
        get => _working.Simple.Args;
        set => _working.Simple.Args = value;
    }

    public string WorkDir
    {
        get => _working.Simple.WorkDir;
        set => _working.Simple.WorkDir = value;
    }

    public string Url
    {
        get => _working.Simple.Url;
        set => _working.Simple.Url = value;
    }

   /// <summary>单条文本（旧字段）。与文本列表第一项同步，XAML 已改为编辑选中项。</summary>
    public string Text
    {
        get => _working.Simple.Text;
        set => _working.Simple.Text = value;
    }

    public string Script
    {
        get => _working.Simple.Script;
        set => _working.Simple.Script = value;
    }

    public string Engine
    {
        get => _working.Simple.Engine;
        set => _working.Simple.Engine = value;
    }

    public bool CaptureOutput
    {
        get => _working.Simple.CaptureOutput;
        set => _working.Simple.CaptureOutput = value;
    }

    public string Icon
    {
        get => _working.Icon;
        set
        {
            _working.Icon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectiveIconPath));
        }
    }

   /// <summary>
   /// 类型下拉的显示项。「输入文本」改名为「文本列表」并排到列表类动作前；
   /// 「文件夹列表」改名为「文件（夹）列表」，并按本下拉顺序重排枚举数值
   /// （<see cref="SimpleActionType.OpenFolderList"/> = 4、<see cref="SimpleActionType.RunScript"/> = 5）。
   /// ★ 本次是个人配置手动迁移：旧 JSON 的 4=运行脚本、5=文件夹列表已同步互换。
   /// </summary>
    public List<KeyValuePair<string, SimpleActionType>> TypeOptions { get; } = new()
    {
        new KeyValuePair<string, SimpleActionType>("启动程序", SimpleActionType.LaunchApp),
        new KeyValuePair<string, SimpleActionType>("打开网址", SimpleActionType.OpenUrl),
        new KeyValuePair<string, SimpleActionType>("发送按键", SimpleActionType.SendKeys),
        new KeyValuePair<string, SimpleActionType>("文本列表", SimpleActionType.SendText),
        new KeyValuePair<string, SimpleActionType>("文件（夹）列表", SimpleActionType.OpenFolderList),
        new KeyValuePair<string, SimpleActionType>("运行脚本", SimpleActionType.RunScript)
    };

    public List<string> EngineOptions { get; } = new() { "PowerShell", "cmd", "python" };

    /// <summary>把工作副本写回源对象（仅在用户点击保存时调用）。</summary>
    public void Save()
    {
        _original.Name = _working.Name;
        _original.Icon = _working.Icon;

        var o = _original.Simple;
        var w = _working.Simple;
        o.Type = w.Type;
        o.Exe = w.Exe;
        o.Args = w.Args;
        o.WorkDir = w.WorkDir;
        o.Url = w.Url;
        o.Text = w.Text;
        o.Script = w.Script;
        o.Engine = w.Engine;
        o.CaptureOutput = w.CaptureOutput;

   // 只有文件夹列表类型才落盘载荷，避免普通简单动作的 JSON 多出无用字段
        o.FolderList = w.Type == SimpleActionType.OpenFolderList
            ? CloneFolderList(w.FolderList)
            : null;

   // 文本列表同理；同时把 Text 同步为第一项，保证「只有一条」时旧路径也能读到内容。
   // 「发送按键」类型的 Text 是按键序列：上面的 o.Text = w.Text 已是用户编辑后的值，这里不再触碰。
        if (w.Type == SimpleActionType.SendText)
        {
            SyncTextListModel();
            o.TextList = CloneTextList(w.TextList);
            o.Text = w.TextList?.Items.FirstOrDefault()?.Text ?? w.Text;
        }
        else
        {
            o.TextList = null;
        }

        WasSaved = true;
    }

    /// <summary>
    /// 保存到页面且仅在落盘成功后保留对源动作的修改。
    /// 失败时恢复旧动作，窗口可以保持打开让用户重试或取消；工作副本仍保留用户编辑。
    /// </summary>
    public async Task<bool> SaveAsync()
    {
        if (WasSaved) return true;

        var backup = Clone(_original);
        LastSaveError = null;
        var outcome = await EditorSession.SaveAsync(
            Save,
            PersistAsync,
            () =>
            {
                _original.Name = backup.Name;
                _original.Icon = backup.Icon;
                _original.Hotkey = backup.Hotkey;
                _original.Simple = backup.Simple;
                WasSaved = false;
            });
        LastSaveError = outcome.Error?.Message;
        return outcome.Saved;
    }

    private static TextListDef CloneTextList(TextListDef? src)
    {
        if (src is null)
        {
            return new TextListDef();
        }

        return new TextListDef
        {
   // 克隆时必须带上注入方式，否则编辑器里选的「剪贴板粘贴」保存后会丢
            InputMode = src.InputMode,
            Items = src.Items.Select(i => new TextListItem
            {
                Text = i.Text,
                DisplayName = i.DisplayName
            }).ToList()
        };
    }

    private static FolderListDef CloneFolderList(FolderListDef? src)
    {
        if (src is null)
        {
            return new FolderListDef();
        }

        return new FolderListDef
        {
            Source = src.Source,
            RootPath = src.RootPath,
            IncludeFiles = src.IncludeFiles,
            ShowFullPath = src.ShowFullPath,
            ShowSearch = src.ShowSearch,
            AutoRunIndex = src.AutoRunIndex,
            Items = src.Items.Select(i => new FolderListItem
            {
                Path = i.Path,
                DisplayName = i.DisplayName,
                Icon = i.Icon,
                Separator = i.Separator
            }).ToList(),
            FileManager = src.FileManager is null ? null : new FileManagerProfile
            {
                Kind = src.FileManager.Kind,
                ExePath = src.FileManager.ExePath,
                ArgumentTemplate = src.FileManager.ArgumentTemplate,
                BulkArgumentTemplate = src.FileManager.BulkArgumentTemplate
            }
        };
    }

    private static SimpleAction Clone(SimpleAction src)
    {
        return new SimpleAction
        {
            Id = src.Id,
            Name = src.Name,
            Icon = src.Icon,
            Hotkey = src.Hotkey,
            Simple = new SimpleActionDef
            {
                Type = src.Simple.Type,
                Exe = src.Simple.Exe,
                Args = src.Simple.Args,
                WorkDir = src.Simple.WorkDir,
                Url = src.Simple.Url,
                Text = src.Simple.Text,
                Script = src.Simple.Script,
                Engine = src.Simple.Engine,
                CaptureOutput = src.Simple.CaptureOutput,
                FolderList = src.Simple.FolderList is null ? null : CloneFolderList(src.Simple.FolderList),
                TextList = src.Simple.TextList is null ? null : CloneTextList(src.Simple.TextList)
            }
        };
    }
}

/// <summary>文件夹列表编辑器中的一行（双向绑定到模型）。</summary>
public sealed class FolderListRow : ObservableObject
{
    public FolderListItem Model { get; }

    public FolderListRow(FolderListItem model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Icon = LoadIcon(model);
    }

   /// <summary>
   /// 列表行图标：自动识别目录 / 文件（目录走真实路径取文件夹图标，
   /// 文件按扩展名取关联图标）；路径失效时退回内置矢量图标。
   /// </summary>
    public System.Windows.Media.ImageSource? Icon { get; }

    private static System.Windows.Media.ImageSource? LoadIcon(FolderListItem model)
    {
        if (model.Separator || string.IsNullOrWhiteSpace(model.Path))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(model.Icon))
        {
            var custom = IconLoader.Load(model.Icon);
            if (custom is not null)
            {
                return custom;
            }
        }

        string path = FolderListResolver.ExpandPath(model.Path);
        bool exists = false;
        try
        {
            exists = Directory.Exists(path) || File.Exists(path);
        }
        catch
        {
   // 非法路径：按类型猜图标即可
        }

        if (exists)
        {
            var shell = IconLoader.Load(path);
            if (shell is not null)
            {
                return shell;
            }
        }

        return IconLoader.Load(FolderListResolver.LooksLikeDirectory(path) ? "builtin:folder" : "builtin:file");
    }

    public string Path
    {
        get => Model.Path;
        set
        {
            string v = value ?? string.Empty;
            if (Model.Path == v) return;
            Model.Path = v;
            OnPropertyChanged();
        }
    }

    public string DisplayName
    {
        get => Model.DisplayName;
        set
        {
            string v = value ?? string.Empty;
            if (Model.DisplayName == v) return;
            Model.DisplayName = v;
            OnPropertyChanged();
        }
    }
}

/// <summary>文本列表编辑器中的一行（双向绑定到模型）。</summary>
public sealed class TextListItemRow : ObservableObject
{
    public TextListItem Model { get; }

    public TextListItemRow(TextListItem model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

   /// <summary>要输入的文本（支持 {date} / {clip} 等变量）。</summary>
    public string Text
    {
        get => Model.Text;
        set
        {
            string v = value ?? string.Empty;
            if (Model.Text == v) return;
            Model.Text = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Preview));
        }
    }

   /// <summary>列表里显示的名称；留空时用文本首行的截断预览。</summary>
    public string DisplayName
    {
        get => Model.DisplayName;
        set
        {
            string v = value ?? string.Empty;
            if (Model.DisplayName == v) return;
            Model.DisplayName = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Preview));
        }
    }

   /// <summary>列表行显示用的单行预览（过长截断，完整内容看编辑框）。</summary>
    public string Preview => Core.Text.TextListResolver.Preview(Model);
}
