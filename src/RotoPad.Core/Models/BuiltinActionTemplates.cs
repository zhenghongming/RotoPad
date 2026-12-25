using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Core.Models;

/// <summary>
/// 预置示例动作模板。
///
/// 这是「面向用户的示例动作库」——一组可直接一键添加到动作页的跨分类示例动作，
/// 用于降低上手成本、丰富新建动作的默认来源（区别于引擎层的 IActionModule 步骤模块库）。
///
/// 每个 <see cref="BuiltinTemplate"/> 通过 <see cref="BuiltinTemplate.Build"/> 工厂每次返回一个
/// <b>全新</b> 的 <see cref="ActionBase"/> 实例（自带新的 Id），调用方直接加入动作页即可，无需深克隆。
///
/// 置于 Core 程序集，使 WPF 标记编译的临时目标程序集（_wpftmp）能解析本类型
/// （临时程序集引用 Core 而非尚未生成的主程序集）。
/// </summary>
public sealed class BuiltinTemplate
{
    /// <summary>分类（用于左侧分组与过滤）。</summary>
    public string Category { get; }

    /// <summary>动作名称（添加后作为面格显示名）。</summary>
    public string Name { get; }

    /// <summary>一句话描述，展示在卡片上。</summary>
    public string Description { get; }

    /// <summary>图标引用，支持 builtin:&lt;名称&gt; 或本地文件路径。</summary>
    public string Icon { get; }

    /// <summary>构造工厂：每次调用产出一个全新的动作实例。</summary>
    public Func<ActionBase> Build { get; }

    public BuiltinTemplate(string category, string name, string description, string icon, Func<ActionBase> build)
    {
        Category = category;
        Name = name;
        Description = description;
        Icon = icon;
        Build = build;
    }
}

/// <summary>
/// 内置示例动作集合。覆盖：启动程序 / 系统工具 / 打开网址 / 文本动作 / 组合动作 / 文件操作 / 进阶联动 七类，
/// 引用合法的内置彩色矢量图标（builtin:&lt;名称&gt;）与 SimpleActionType / 引擎模块名。
/// </summary>
public static class BuiltinActionTemplates
{
    public const string CatLaunch = "启动程序";
    public const string CatSystem = "系统工具";
    public const string CatUrl = "打开网址";
    public const string CatText = "文本动作";
    public const string CatCombo = "组合动作";
    public const string CatFile = "文件操作";
    public const string CatAdvanced = "进阶联动";

    /// <summary>全部预置示例动作（顺序即展示顺序）。</summary>
    public static IReadOnlyList<BuiltinTemplate> All { get; } = new List<BuiltinTemplate>
    {
        // ---------------- 启动程序 ----------------
        new(CatLaunch, "计算器", "打开系统计算器", "builtin:calc",
            () => Launch("calc.exe", "计算器", icon: "builtin:calc")),
        new(CatLaunch, "记事本", "打开记事本", "builtin:text",
            () => Launch("notepad.exe", "记事本", icon: "builtin:text")),
        new(CatLaunch, "命令提示符", "打开 CMD", "builtin:terminal",
            () => Launch("cmd.exe", "命令提示符", icon: "builtin:terminal")),
        new(CatLaunch, "文件资源管理器", "打开资源管理器", "builtin:folder",
            () => Launch("explorer.exe", "文件资源管理器", icon: "builtin:folder")),
        new(CatLaunch, "画图", "打开画图工具", "builtin:image",
            () => Launch("mspaint.exe", "画图", icon: "builtin:image")),
        new(CatLaunch, "我的电脑", "打开“此电脑”", "builtin:home",
            () => Launch("explorer.exe", "我的电脑", icon: "builtin:home", args: "shell:MyComputerFolder")),
        new(CatLaunch, "锁定屏幕", "立即锁定计算机", "builtin:lock",
            () => Launch("rundll32.exe", "锁定屏幕", icon: "builtin:lock", args: "user32.dll,LockWorkStation")),

        // ---------------- 系统工具 ----------------
        new(CatSystem, "关闭显示器（息屏）", "通过 PowerShell 调用系统消息立即息屏", "builtin:monitor-off",
            () => RunScriptAction("关闭显示器（息屏）", "PowerShell",
                "(Add-Type '[DllImport(\"user32.dll\")]public static extern int SendMessage(int hWnd, int hMsg, int wParam, int lParam);' -Name a -Pas)::SendMessage(-1,0x0112,0xF170,2)",
                "builtin:monitor-off")),
        new(CatSystem, "清空回收站", "使用 PowerShell 强制清空系统回收站", "builtin:recycle-empty",
            () => RunScriptAction("清空回收站", "PowerShell",
                "Clear-RecycleBin -Force",
                "builtin:recycle-empty")),
        new(CatSystem, "蓝牙与设备设置", "快速打开 Windows 蓝牙与设备设置面板", "builtin:bluetooth",
            () => RunScriptAction("蓝牙与设备设置", "cmd",
                "control bthprops.cpl",
                "builtin:bluetooth")),

        // ---------------- 打开网址 ----------------
        new(CatUrl, "必应搜索", "打开 Bing", "builtin:search",
            () => OpenUrl("https://www.bing.com", "必应搜索", "builtin:search")),
        new(CatUrl, "百度搜索", "打开百度", "builtin:web",
            () => OpenUrl("https://www.baidu.com", "百度搜索", "builtin:web")),
        new(CatUrl, "GitHub", "打开 GitHub", "builtin:globe-code",
            () => OpenUrl("https://github.com", "GitHub", "builtin:globe-code")),

        // ---------------- 文本动作 ----------------
        new(CatText, "插入当前日期", "输入今天的日期 (yyyy-MM-dd)", "builtin:calendar",
            () => Text("{date}", "插入当前日期", "builtin:calendar")),
        new(CatText, "插入当前时间", "输入当前时间 (HH:mm:ss)", "builtin:clock",
            () => Text("{time}", "插入当前时间", "builtin:clock")),
        new(CatText, "插入日期时间", "输入完整时间戳", "builtin:calendar-clock",
            () => Text("{datetime}", "插入日期时间", "builtin:calendar-clock")),
        new(CatText, "常用文本列表", "弹出多项常用文本列表（含 Bing / GitHub 网址与桌面路径变量），双击即输入", "builtin:text-list",
            () => TextListAction("常用文本列表", "builtin:text-list")),

        // ---------------- 组合动作 ----------------
        new(CatCombo, "清空剪贴板", "把系统剪贴板内容清空", "builtin:clipboard",
            () => Combo("清空剪贴板", "builtin:clipboard",
                Step("SetClipboard", ("text", "")))),
        new(CatCombo, "选中文本转大写", "将选中文字转为大写并替换", "builtin:uppercase",
            () => Combo("选中文本转大写", "builtin:uppercase",
                Step("GetSelectedText"),
                Step("RunCSharpExpr",
                    ("expr", "Vars[\"text\"]?.ToString()?.ToUpper() ?? \"\""),
                    ("output", "result")),
                Step("SetClipboard", ("text", "@result")),
                Step("SendKeys", ("text", "^v")))),
        new(CatCombo, "剪贴板生成二维码", "把剪贴板文本编码成二维码", "builtin:qrcode",
            () => Combo("剪贴板生成二维码", "builtin:qrcode",
                Step("GetClipboardText"),
                Step("QrCode", ("text", "@text")))),
        new(CatCombo, "格式化选中 JSON", "读取当前选中文本，按缩进格式化 JSON 后粘贴替换", "builtin:json",
            () => Combo("格式化选中 JSON", "builtin:json",
                Step("GetSelectedText"),
                Step("TextProcess",
                    ("text", "@text"),
                    ("operation", "formatjson")),
                Step("SetClipboard", ("text", "@result")),
                Step("SendKeys", ("text", "^v")))),
        new(CatCombo, "打开前台程序路径", "获取当前前台进程可执行文件路径并在资源管理器中定位选中", "builtin:folder-locate",
            () => Combo("打开前台程序路径", "builtin:folder-locate",
                Step("GetActiveProcessInfo"),
                Step("RunScript",
                    ("engine", "cmd"),
                    ("script", "$$=explorer /select, {path}"),
                    ("captureOutput", "false")))),
        new(CatCombo, "划词网页搜索", "选中文本后使用 Bing 搜索，未选中时弹出 Toast 提示", "builtin:text-search",
            () => SelectedTextSearch("划词网页搜索", "builtin:text-search",
                useEverything: false)),
        new(CatCombo, "划词 Everything 搜索", "划词调用 Everything 搜索（需按本机安装位置修改 everything.exe 路径）", "builtin:everything-search",
            () => SelectedTextSearch("划词 Everything 搜索", "builtin:everything-search",
                useEverything: true)),
        new(CatCombo, "自动循环单击", "弹出连点器窗口，支持设置次数/间隔并带 3 秒倒计时确认", "builtin:auto-click",
            () => Combo("自动循环单击", "builtin:auto-click",
                Step("AutoClicker",
                    ("count", "50"),
                    ("interval", "2"),
                    ("button", "left"),
                    ("confirmSeconds", "3")))),

        // ---------------- 文件操作 ----------------
        new(CatFile, "复制文件/目录", "把源复制为目标的副本（支持目录）", "builtin:file-copy",
            () => FileOp("复制文件/目录", "copy", "builtin:file-copy", @"C:\源路径", @"C:\目标路径")),
        new(CatFile, "移动文件/目录", "把源移动到目标位置（支持目录）", "builtin:file-move",
            () => FileOp("移动文件/目录", "move", "builtin:file-move", @"C:\源路径", @"C:\目标路径")),
        new(CatFile, "重命名", "把源重命名为目标", "builtin:file-rename",
            () => FileOp("重命名", "rename", "builtin:file-rename", @"C:\旧路径", @"C:\新路径")),
        new(CatFile, "删除", "删除源文件或目录", "builtin:trash",
            () => FileOp("删除", "delete", "builtin:trash", @"C:\要删除的路径")),
        new(CatFile, "创建目录", "在源路径创建新目录", "builtin:folder-plus",
            () => FileOp("创建目录", "createdir", "builtin:folder-plus", @"C:\新建目录路径")),
        new(CatFile, "常用系统目录", "弹出系统常用文件夹列表（桌面/文档/下载/临时目录/系统盘），一键直达", "builtin:folder-list",
            () => FolderListAction("常用系统目录", "builtin:folder-list")),

        // ---------------- 进阶联动 ----------------
        new(CatAdvanced, "PixPin 截图", "调用 PixPin 命令行截图并进入标注编辑（需安装 PixPin 并配置环境变量或完整路径）", "builtin:screenshot",
            () => RunScriptAction("PixPin 截图", "cmd",
                "PixPin.exe -r \"pixpin.screenShotAndEdit()\"",
                "builtin:screenshot")),
        new(CatAdvanced, "PixPin 长截图", "调用 PixPin 命令行启动滚动长截图（需安装 PixPin 并配置环境变量或完整路径）", "builtin:long-screenshot",
            () => RunScriptAction("PixPin 长截图", "cmd",
                "PixPin.exe -r \"pixpin.screenShot(ShotAction.LongShot)\"",
                "builtin:long-screenshot")),
        new(CatAdvanced, "蓝牙耳机一键切换", "PowerShell 脚本示例（Data\\scripts\\Toggle-BluetoothAudioDevice.ps1）：请修改 -DeviceName 为实际蓝牙耳机型号；需 Windows PowerShell 5.1（自动 Bypass 执行策略）且蓝牙已配对，跨权限切换/高权限窗口触发时需以管理员身份运行 RotoPad", "builtin:headphones",
            () => RunScriptAction("蓝牙耳机一键切换", "PowerShell",
                ".\\Data\\scripts\\Toggle-BluetoothAudioDevice.ps1 -DeviceName \"WF-1000XM5\"",
                "builtin:headphones")),
        new(CatAdvanced, "更新 GitHub Hosts", "C# 脚本示例：拉取 GitHub520 Hosts 并写入 C:\\Windows\\System32\\drivers\\etc\\hosts，执行结果以 Toast 显示；需要网络连接且必须以管理员身份运行 RotoPad", "builtin:github-hosts",
            () => Combo("更新 GitHub Hosts", "builtin:github-hosts",
                Step("RunCSharp", ("script", GitHubHostsScript)),
                Step("Toast", ("message", "$$={result}"), ("type", "Info"), ("duration", "3000")))),
        new(CatAdvanced, "随机密码生成并复制", "Python 3 脚本示例（纯标准库）：生成 20 位强密码写入剪贴板并弹窗显示；需本机已安装 Python 3 且 python.exe 已加入 PATH（安装时勾选 Add python.exe to PATH）", "builtin:key",
            () => RunScriptAction("随机密码生成并复制", "python", RandomPasswordScript, "builtin:key")),
        new(CatAdvanced, "显示本机 IP 地址", "Python 3 脚本示例（纯标准库）：弹窗显示主机名与当前 IPv4（优先默认出口地址）；需本机已安装 Python 3 且 python.exe 已加入 PATH（安装时勾选 Add python.exe to PATH）", "builtin:globe-code",
            () => RunScriptAction("显示本机 IP 地址", "python", LocalIpScript, "builtin:globe-code")),

        // 保持数组非空校验辅助
    };

    private const string GitHubHostsScript = """
        using System;
        using System.IO;
        using System.Linq;
        using System.Net.Http;

        var hostsFile = @"C:\Windows\System32\drivers\etc\hosts";
        var githubHostUrl = @"https://raw.hellogithub.com/hosts";
        if (!File.Exists(hostsFile))
        {
            Result = $"未找到 hosts 文件：{hostsFile}";
            return;
        }

        try
        {
            var allLines = File.ReadAllLines(hostsFile).ToList();
            var startLine = allLines.FirstOrDefault(i => i.StartsWith(@"# GitHub520 Host Start"));
            var endLine = allLines.FirstOrDefault(i => i.StartsWith(@"# GitHub520 Host End"));

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var content = await client.GetStringAsync(githubHostUrl, Cancellation);
            var lines = content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);

            if (startLine != null && endLine != null)
            {
                var start = allLines.IndexOf(startLine);
                var end = allLines.IndexOf(endLine);
                if (end >= start)
                {
                    var keepLines = allLines.Take(start).Concat(allLines.Skip(end + 1)).ToList();
                    keepLines.AddRange(lines);
                    File.WriteAllLines(hostsFile, keepLines);
                    Result = "GitHub Hosts 已更新";
                    return;
                }
            }

            allLines.AddRange(lines);
            File.WriteAllLines(hostsFile, allLines);
            Result = "GitHub Hosts 已更新";
        }
        catch (Exception ex)
        {
            Log($"更新失败（请确认以管理员身份运行且网络可访问）：{ex.Message}");
            Result = $"更新 GitHub Hosts 失败：{ex.Message}";
        }
        """;

   /// <summary>Python 3 纯标准库：生成 20 位强密码写入剪贴板并弹窗显示（需 python.exe 在 PATH）。</summary>
    private const string RandomPasswordScript = """
        import ctypes, secrets, string, subprocess
        p = ''.join(secrets.choice(string.ascii_letters + string.digits + '!@#$%^&*-_=+') for _ in range(20))
        subprocess.run(['clip'], input=p, text=True, encoding='ascii', check=False)
        ctypes.windll.user32.MessageBoxW(0, '密码：' + p + '\n\n已复制到剪贴板', 'RotoPad - 随机密码', 0x40 | 0x10000)
        """;

   /// <summary>Python 3 纯标准库：弹窗显示主机名与当前 IPv4（含默认出口地址，需 python.exe 在 PATH）。</summary>
    private const string LocalIpScript = """
        import ctypes, socket
        host = socket.gethostname()
        ips = []
        try:
            for item in socket.getaddrinfo(host, None, socket.AF_INET):
                ip = item[4][0]
                if ip not in ips:
                    ips.append(ip)
        except OSError:
            pass
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            s.connect(('10.255.255.255', 1))
            ip = s.getsockname()[0]
            if ip not in ips:
                ips.insert(0, ip)
        except OSError:
            pass
        finally:
            s.close()
        body = '\n'.join('IPv4：' + ip for ip in ips) if ips else '未找到 IPv4 地址'
        ctypes.windll.user32.MessageBoxW(0, '主机名：' + host + '\n\n' + body, 'RotoPad - 本机 IP', 0x40 | 0x10000)
        """;

    // ================= 构造工厂辅助 =================

    private static SimpleAction Launch(string exe, string name, string? args = null, string? workDir = null, string? icon = null)
    {
        return new SimpleAction
        {
            Name = name,
            Icon = icon ?? "builtin:launch",
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.LaunchApp,
                Exe = exe,
                Args = args ?? string.Empty,
                WorkDir = workDir ?? string.Empty
            }
        };
    }

    private static SimpleAction RunScriptAction(string name, string engine, string script, string icon)
    {
        return new SimpleAction
        {
            Name = name,
            Icon = icon,
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.RunScript,
                Engine = engine,
                Script = script,
                CaptureOutput = false
            }
        };
    }

    private static SimpleAction OpenUrl(string url, string name, string? icon = null)
    {
        return new SimpleAction
        {
            Name = name,
            Icon = icon ?? "builtin:web",
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.OpenUrl,
                Url = url
            }
        };
    }

    private static TextAction Text(string content, string name, string? icon = null)
    {
        return new TextAction
        {
            Name = name,
            Icon = icon ?? "builtin:text",
            Text = new TextActionDef
            {
                Content = content,
                AppendEnter = false,
                SendViaClipboard = false
            }
        };
    }

    private static SimpleAction TextListAction(string name, string icon)
    {
        return new SimpleAction
        {
            Name = name,
            Icon = icon,
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.SendText,
                TextList = new TextListDef
                {
                    InputMode = TextInputMode.Auto,
                    Items = new List<TextListItem>
                    {
                        new() { DisplayName = "Bing 网址", Text = "https://www.bing.com" },
                        new() { DisplayName = "GitHub 网址", Text = "https://github.com" },
                        new() { DisplayName = "桌面路径（环境变量）", Text = @"%USERPROFILE%\Desktop" },
                        new() { DisplayName = "当前日期", Text = "{date}" }
                    }
                }
            }
        };
    }

    private static SimpleAction FolderListAction(string name, string icon)
    {
        return new SimpleAction
        {
            Name = name,
            Icon = icon,
            Simple = new SimpleActionDef
            {
                Type = SimpleActionType.OpenFolderList,
                FolderList = new FolderListDef
                {
                    Source = FolderListSource.Static,
                    IncludeFiles = true,
                    ShowFullPath = true,
                    ShowSearch = true,
                    Items = new List<FolderListItem>
                    {
                        new() { DisplayName = "桌面", Path = @"%USERPROFILE%\Desktop" },
                        new() { DisplayName = "文档", Path = @"%USERPROFILE%\Documents" },
                        new() { DisplayName = "下载", Path = @"%USERPROFILE%\Downloads" },
                        new() { DisplayName = "图片", Path = @"%USERPROFILE%\Pictures" },
                        new() { DisplayName = "临时目录", Path = "%TEMP%" },
                        new() { DisplayName = "系统盘 (C:\\)", Path = @"C:\" }
                    }
                }
            }
        };
    }

    private static ComboAction SelectedTextSearch(string name, string icon, bool useEverything)
    {
        var ifStep = Step("If", ("condition", "!IsEmpty(@text)"));
        if (!useEverything)
        {
            ifStep.Children.Add(Step("TextProcess",
                ("text", "@text"),
                ("operation", "urlencode")));
            ifStep.Children.Add(Step("OpenUrl",
                ("url", "$$=https://www.bing.com/search?q={result}")));
        }
        else
        {
            ifStep.Children.Add(Step("RunScript",
                ("engine", "cmd"),
                ("script", "\"D:\\Program Files\\Everything\\everything.exe\" -s \"@text\""),
                ("captureOutput", "false")));
        }

        var elseStep = Step("Else");
        elseStep.Children.Add(Step("Toast",
            ("message", "未选中文本"),
            ("type", "Info"),
            ("duration", "2000")));

        return Combo(name, icon, Step("GetSelectedText"), ifStep, elseStep);
    }

    private static ComboAction Combo(string name, string? icon, params Step[] steps)
    {
        var action = new ComboAction
        {
            Name = name,
            Icon = icon ?? "builtin:command"
        };
        action.Steps.AddRange(steps);
        return action;
    }

    private static ComboAction FileOp(string name, string operation, string icon, string source, string? dest = null)
    {
        var step = Step("FileOperation",
            ("operation", operation),
            ("source", source));
        if (dest is not null)
        {
            step.Params["dest"] = dest;
            step.Params["overwrite"] = "true";
        }

        return Combo(name, icon, step);
    }

    private static Step Step(string module, params (string Key, string Value)[] pars)
    {
        var s = new Step
        {
            Module = module,
            Enabled = true
        };
        foreach (var (key, value) in pars)
        {
            s.Params[key] = value;
        }
        return s;
    }
}
