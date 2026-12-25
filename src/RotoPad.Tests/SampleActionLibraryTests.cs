using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using RotoPad.Core;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 示例动作库离线测试：验证内置预置模板能正确构造各类动作、
/// 每次 Build 产出全新实例、组合动作/系统工具/进阶联动/列表模板结构正确，且动作可 JSON 多态往返。
/// </summary>
public static class SampleActionLibraryTests
{
    public static void Run()
    {
        Console.WriteLine("示例动作库:");
        var all = BuiltinActionTemplates.All;

        EngineSmokeTests.AssertEq("模板总数=37", all.Count, 37);
        EngineSmokeTests.Assert("含七类分类",
            new[]
            {
                BuiltinActionTemplates.CatLaunch,
                BuiltinActionTemplates.CatSystem,
                BuiltinActionTemplates.CatUrl,
                BuiltinActionTemplates.CatText,
                BuiltinActionTemplates.CatCombo,
                BuiltinActionTemplates.CatFile,
                BuiltinActionTemplates.CatAdvanced
            }.All(c => all.Any(t => t.Category == c)));

        // 所有模板图标均采用合法的 builtin:<name> 引用且命名规范
        foreach (var t in all)
        {
            EngineSmokeTests.Assert($"模板[{t.Name}]引用内置图标", t.Icon.StartsWith("builtin:", StringComparison.Ordinal));
            var built = t.Build();
            EngineSmokeTests.Assert($"模板[{t.Name}]构建非空", built is not null);
            EngineSmokeTests.AssertEq($"模板[{t.Name}]图标一致", built!.Icon, t.Icon);
        }

        // 每次 Build 都是全新实例（新 Id）
        var a1 = all[0].Build();
        var a2 = all[0].Build();
        EngineSmokeTests.Assert("Build 每次新实例(Id不同)", a1.Id != a2.Id);

        // 启动程序
        var calc = all.First(t => t.Name == "计算器").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("计算器类型=LaunchApp", calc!.Simple.Type, SimpleActionType.LaunchApp);
        EngineSmokeTests.AssertEq("计算器Exe=calc.exe", calc.Simple.Exe, "calc.exe");
        EngineSmokeTests.AssertEq("计算器图标=builtin:calc", calc.Icon, "builtin:calc");

        var lockScreen = all.First(t => t.Name == "锁定屏幕").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("锁屏Exe=rundll32.exe", lockScreen!.Simple.Exe, "rundll32.exe");
        EngineSmokeTests.AssertEq("锁屏参数", lockScreen.Simple.Args, "user32.dll,LockWorkStation");

        // 系统工具（3 项：关闭显示器 / 清空回收站 / 蓝牙与设备设置）
        var sysCats = all.Where(t => t.Category == BuiltinActionTemplates.CatSystem).ToList();
        EngineSmokeTests.AssertEq("系统工具模板=3", sysCats.Count, 3);
        var monitorOff = all.First(t => t.Name == "关闭显示器（息屏）").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("息屏类型=RunScript", monitorOff!.Simple.Type, SimpleActionType.RunScript);
        EngineSmokeTests.AssertEq("息屏引擎=PowerShell", monitorOff.Simple.Engine, "PowerShell");
        EngineSmokeTests.Assert("息屏含SC_MONITORPOWER", monitorOff.Simple.Script.Contains("0xF170"));
        var emptyBin = all.First(t => t.Name == "清空回收站").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("回收站脚本", emptyBin!.Simple.Script, "Clear-RecycleBin -Force");
        var btSet = all.First(t => t.Name == "蓝牙与设备设置").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("蓝牙脚本", btSet!.Simple.Script, "control bthprops.cpl");

        // 打开网址
        var bing = all.First(t => t.Name == "必应搜索").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("必应=OpenUrl", bing!.Simple.Type, SimpleActionType.OpenUrl);
        EngineSmokeTests.AssertEq("必应Url", bing.Simple.Url, "https://www.bing.com");

        // 文本动作（含常用文本列表）
        var date = all.First(t => t.Name == "插入当前日期").Build() as TextAction;
        EngineSmokeTests.AssertEq("日期内容={date}", date!.Text.Content, "{date}");
        var textList = all.First(t => t.Name == "常用文本列表").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("文本列表类型=SendText", textList!.Simple.Type, SimpleActionType.SendText);
        EngineSmokeTests.Assert("文本列表含多条不敏感示例", textList.Simple.TextList is { Items.Count: >= 3 });
        EngineSmokeTests.Assert("文本列表含Bing", textList.Simple.TextList!.Items.Any(i => i.Text.Contains("bing.com", StringComparison.OrdinalIgnoreCase)));

        // 组合动作：原有 3 项 + 新增 5 项 = 8 项
        var comboCats = all.Where(t => t.Category == BuiltinActionTemplates.CatCombo).ToList();
        EngineSmokeTests.AssertEq("组合动作模板=8", comboCats.Count, 8);

        var clear = all.First(t => t.Name == "清空剪贴板").Build() as ComboAction;
        EngineSmokeTests.AssertEq("清空剪贴板步数=1", clear!.Steps.Count, 1);
        EngineSmokeTests.AssertEq("清空剪贴板模块=SetClipboard", clear.Steps[0].Module, "SetClipboard");

        var upper = all.First(t => t.Name == "选中文本转大写").Build() as ComboAction;
        EngineSmokeTests.AssertEq("转大写步数=4", upper!.Steps.Count, 4);
        EngineSmokeTests.AssertEq("转大写变量引用=@result", upper.Steps[2].Params["text"], "@result");

        var qr = all.First(t => t.Name == "剪贴板生成二维码").Build() as ComboAction;
        EngineSmokeTests.AssertEq("二维码[1]=QrCode", qr!.Steps[1].Module, "QrCode");
        EngineSmokeTests.AssertEq("二维码变量引用=@text", qr.Steps[1].Params["text"], "@text");

        var fmtJson = all.First(t => t.Name == "格式化选中 JSON").Build() as ComboAction;
        EngineSmokeTests.AssertEq("格式化JSON步数=4", fmtJson!.Steps.Count, 4);
        EngineSmokeTests.AssertEq("格式化JSON[1]=TextProcess", fmtJson.Steps[1].Module, "TextProcess");
        EngineSmokeTests.AssertEq("格式化JSON操作=formatjson", fmtJson.Steps[1].Params["operation"], "formatjson");

        var openProcPath = all.First(t => t.Name == "打开前台程序路径").Build() as ComboAction;
        EngineSmokeTests.AssertEq("打开前台程序路径步数=2", openProcPath!.Steps.Count, 2);
        EngineSmokeTests.AssertEq("打开前台程序路径[0]=GetActiveProcessInfo", openProcPath.Steps[0].Module, "GetActiveProcessInfo");
        EngineSmokeTests.Assert("打开前台程序路径含explorer /select", openProcPath.Steps[1].Params["script"].Contains("explorer /select"));

        var webSearch = all.First(t => t.Name == "划词网页搜索").Build() as ComboAction;
        EngineSmokeTests.AssertEq("划词网页搜索顶层步数=3", webSearch!.Steps.Count, 3);
        EngineSmokeTests.AssertEq("划词网页搜索条件分支=If", webSearch.Steps[1].Module, "If");
        var webOpenUrl = webSearch.Steps[1].Children.FirstOrDefault(s => s.Module == "OpenUrl");
        EngineSmokeTests.Assert("划词网页搜索含Bing OpenUrl", webOpenUrl is not null);
        EngineSmokeTests.AssertEq("划词网页搜索OpenUrl使用{result}插值",
            webOpenUrl?.Params["url"], "$$=https://www.bing.com/search?q={result}");
        EngineSmokeTests.AssertEq("划词网页搜索OpenUrl实际解析正确",
            ValueResolver.Resolve(webOpenUrl?.Params["url"], new Dictionary<string, object?> { ["result"] = "hello+world" }),
            "https://www.bing.com/search?q=hello+world");

        // 防回归校验：任意模板步骤参数中，$$= 插值语法不得混用 @var（Interpolate 仅替换 {var}）
        var badInterpolation = new List<string>();
        foreach (var t in all)
        {
            if (t.Build() is not ComboAction combo) continue;
            foreach (var step in combo.Steps)
            {
                foreach (var kv in step.Params)
                {
                    if (kv.Value.StartsWith("$$=", StringComparison.Ordinal)
                        && Regex.IsMatch(kv.Value, @"@[A-Za-z_][A-Za-z0-9_]*"))
                    {
                        badInterpolation.Add($"{t.Name}/{step.Module}.{kv.Key}={kv.Value}");
                    }
                }
                foreach (var child in step.Children)
                {
                    foreach (var kv in child.Params)
                    {
                        if (kv.Value.StartsWith("$$=", StringComparison.Ordinal)
                            && Regex.IsMatch(kv.Value, @"@[A-Za-z_][A-Za-z0-9_]*"))
                        {
                            badInterpolation.Add($"{t.Name}/{child.Module}.{kv.Key}={kv.Value}");
                        }
                    }
                }
            }
        }
        EngineSmokeTests.AssertEq("模板中不存在 $$=@var 混用", badInterpolation.Count, 0);

        var evSearchT = all.First(t => t.Name == "划词 Everything 搜索");
        var evSearch = evSearchT.Build() as ComboAction;
        EngineSmokeTests.AssertEq("划词Everything顶层步数=3", evSearch!.Steps.Count, 3);
        EngineSmokeTests.Assert("划词Everything提示修改路径", evSearchT.Description.Contains("everything.exe"));
        EngineSmokeTests.Assert("划词Everything调用RunScript",
            evSearch.Steps[1].Children.Any(s => s.Module == "RunScript" && s.Params["script"].Contains("everything.exe")));

        var clicker = all.First(t => t.Name == "自动循环单击").Build() as ComboAction;
        EngineSmokeTests.AssertEq("自动循环单击模块=AutoClicker", clicker!.Steps[0].Module, "AutoClicker");

        // 文件操作模板（5 个文件操作 + 1 个常用系统目录 = 6 个）
        var fileCats = all.Where(t => t.Category == BuiltinActionTemplates.CatFile).ToList();
        EngineSmokeTests.AssertEq("文件操作模板=6", fileCats.Count, 6);
        var copyT = all.First(t => t.Name == "复制文件/目录").Build() as ComboAction;
        EngineSmokeTests.AssertEq("复制operation=copy", copyT!.Steps[0].Params["operation"], "copy");
        var delT = all.First(t => t.Name == "删除").Build() as ComboAction;
        EngineSmokeTests.AssertEq("删除无dest", delT!.Steps[0].Params.ContainsKey("dest"), false);

        var folderList = all.First(t => t.Name == "常用系统目录").Build() as SimpleAction;
        EngineSmokeTests.AssertEq("常用系统目录类型=OpenFolderList", folderList!.Simple.Type, SimpleActionType.OpenFolderList);
        EngineSmokeTests.Assert("常用系统目录含多项系统路径", folderList.Simple.FolderList is { Items.Count: >= 4 });
        EngineSmokeTests.Assert("常用系统目录含桌面环境变量",
            folderList.Simple.FolderList!.Items.Any(i => i.Path.Contains("%USERPROFILE%\\Desktop", StringComparison.OrdinalIgnoreCase)));

        // 进阶联动模板（6 项：PixPin 截图 / PixPin 长截图 / 蓝牙耳机一键切换 / 更新 GitHub Hosts / 随机密码生成并复制 / 显示本机 IP 地址）
        var advCats = all.Where(t => t.Category == BuiltinActionTemplates.CatAdvanced).ToList();
        EngineSmokeTests.AssertEq("进阶联动模板=6", advCats.Count, 6);

        var btHeadsetT = all.First(t => t.Name == "蓝牙耳机一键切换");
        var btHeadset = btHeadsetT.Build() as SimpleAction;
        EngineSmokeTests.Assert("蓝牙耳机使用WF-1000XM5示例", btHeadset!.Simple.Script.Contains("WF-1000XM5"));
        EngineSmokeTests.Assert("蓝牙耳机引用ps1脚本", btHeadset.Simple.Script.Contains("Toggle-BluetoothAudioDevice.ps1"));
        EngineSmokeTests.Assert("蓝牙耳机提示管理员权限", btHeadsetT.Description.Contains("管理员"));

        var ghHostsT = all.First(t => t.Name == "更新 GitHub Hosts");
        var ghHosts = ghHostsT.Build() as ComboAction;
        EngineSmokeTests.AssertEq("更新GitHubHosts模块=RunCSharp", ghHosts!.Steps[0].Module, "RunCSharp");
        EngineSmokeTests.AssertEq("更新GitHubHosts步骤数=2", ghHosts.Steps.Count, 2);
        EngineSmokeTests.AssertEq("更新GitHubHosts第二步=Toast", ghHosts.Steps[1].Module, "Toast");
        EngineSmokeTests.Assert("更新GitHubHosts脚本写Result且不调用Notify",
            ghHosts.Steps[0].Params["script"].Contains("Result = ")
            && !ghHosts.Steps[0].Params["script"].Contains("Notify("));
        EngineSmokeTests.Assert("更新GitHubHosts Toast引用脚本结果",
            ghHosts.Steps[1].Params["message"].Contains("{result}"));
        EngineSmokeTests.AssertEq("更新GitHubHosts图标=builtin:github-hosts", ghHosts.Icon, "builtin:github-hosts");
        EngineSmokeTests.Assert("更新GitHubHosts提示管理员权限与hosts路径",
            ghHostsT.Description.Contains("管理员") && ghHostsT.Description.Contains(@"C:\Windows\System32\drivers\etc\hosts"));

        var pwdT = all.First(t => t.Name == "随机密码生成并复制");
        var pwd = pwdT.Build() as SimpleAction;
        EngineSmokeTests.AssertEq("随机密码类型=RunScript", pwd!.Simple.Type, SimpleActionType.RunScript);
        EngineSmokeTests.AssertEq("随机密码引擎=python", pwd.Simple.Engine, "python");
        EngineSmokeTests.Assert("随机密码脚本含 secrets 与 clip",
            pwd.Simple.Script.Contains("secrets") && pwd.Simple.Script.Contains("clip"));
        EngineSmokeTests.Assert("随机密码描述提示 Python3 与 PATH",
            pwdT.Description.Contains("Python 3") && pwdT.Description.Contains("PATH"));

        var ipT = all.First(t => t.Name == "显示本机 IP 地址");
        var ip = ipT.Build() as SimpleAction;
        EngineSmokeTests.AssertEq("本机IP类型=RunScript", ip!.Simple.Type, SimpleActionType.RunScript);
        EngineSmokeTests.AssertEq("本机IP引擎=python", ip.Simple.Engine, "python");
        EngineSmokeTests.Assert("本机IP脚本含 socket 与 MessageBoxW",
            ip.Simple.Script.Contains("socket") && ip.Simple.Script.Contains("MessageBoxW"));
        EngineSmokeTests.Assert("本机IP描述提示 Python3 与 PATH",
            ipT.Description.Contains("Python 3") && ipT.Description.Contains("PATH"));

        // JSON 多态往返
        var json = JsonSerializer.Serialize((ActionBase)upper);
        var back = JsonSerializer.Deserialize<ActionBase>(json);
        EngineSmokeTests.Assert("JSON往返保留Combo", back is ComboAction);
        EngineSmokeTests.AssertEq("JSON往返步数=4", ((ComboAction)back!).Steps.Count, 4);
        EngineSmokeTests.AssertEq("JSON往返变量引用保持", ((ComboAction)back).Steps[2].Params["text"], "@result");
    }
}
