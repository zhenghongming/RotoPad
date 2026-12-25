using System.Collections.Generic;
using System.Linq;
using RotoPad.Core.Models;
using RotoPad.Core.ViewModels;

namespace RotoPad.Tests;

/// <summary>
/// 搜索启动器视图模型增强测试：MRU 置顶、过滤标签（全部/类型/分组）切换、过滤后结果裁剪。
/// 纯 Core 逻辑，零 UI 依赖。
/// </summary>
internal static class LauncherVmTests
{
    public static void Run()
    {
        Console.WriteLine("LauncherViewModel:");

        var acts = new List<ActionBase>
        {
            new SimpleAction { Id = "v1", Name = "打开记事本", Group = "工具" },
            new SimpleAction { Id = "v2", Name = "打开浏览器", Group = "工具" },
            new ComboAction { Id = "v3", Name = "备份脚本", Group = "系统" },
            new TextAction { Id = "v4", Name = "发送邮件", Group = "通讯" },
        };

   // 1) MRU 置顶：空查询时最近使用（v3）排在最前
        var vm = new ActionLauncherViewModel(acts, _ => { }, new List<string> { "v3" });
        EngineSmokeTests.Assert("VM 空查询 MRU 置顶", vm.Results.Count == 4 && vm.Results[0].Id == "v3", $"{vm.Results[0].Id}");

   // 2) 过滤标签：默认只有“全部”激活
        EngineSmokeTests.Assert("VM 默认全部激活", vm.FilterChips.First(c => c.Kind == FilterChipKind.All).IsActive);
        EngineSmokeTests.Assert("VM 初始未过滤", !vm.IsFiltered);

   // 3) 按类型过滤（Text）：仅剩文本动作
        var textChip = vm.FilterChips.First(c => c.Kind == FilterChipKind.Type && c.Value == "Text");
        vm.ToggleFilter(textChip);
        EngineSmokeTests.Assert("VM 类型过滤 IsFiltered", vm.IsFiltered);
        EngineSmokeTests.Assert("VM 类型过滤命中1项", vm.Results.Count == 1 && vm.Results[0].Id == "v4", $"count={vm.Results.Count}");
        EngineSmokeTests.Assert("VM 类型过滤激活态", vm.ActiveFilter == textChip && textChip.IsActive);

   // 4) 切回“全部”：恢复全部
        vm.ToggleFilter(vm.FilterChips.First(c => c.Kind == FilterChipKind.All));
        EngineSmokeTests.Assert("VM 切回全部恢复", !vm.IsFiltered && vm.Results.Count == 4, $"count={vm.Results.Count}");

   // 5) 按分组过滤（工具）：仅 2 项
        var grpChip = vm.FilterChips.First(c => c.Kind == FilterChipKind.Group && c.Value == "工具");
        vm.ToggleFilter(grpChip);
        EngineSmokeTests.Assert("VM 分组过滤命中2项", vm.Results.Count == 2 && vm.Results.All(a => a.Group == "工具"), $"count={vm.Results.Count}");

   // 6) 过滤 + 关键字联动：在“工具”组内搜“浏览器”
        vm.Query = "浏览器";
        EngineSmokeTests.Assert("VM 分组+关键字联动", vm.Results.Count == 1 && vm.Results[0].Id == "v2", $"count={vm.Results.Count}");

   // 7) 再次点击已激活标签 → 清除过滤（先清空关键字以隔离验证，不受残留查询影响）
        vm.Query = string.Empty;
        vm.ToggleFilter(grpChip);
        EngineSmokeTests.Assert("VM 再点激活标签清除过滤", !vm.IsFiltered && vm.Results.Count == 4, $"count={vm.Results.Count}");

   // 8) 多列预览：选中动作的预览信息随 SelectedIndex 同步
        var pvActs = new List<ActionBase>
        {
            new SimpleAction { Id = "p1", Name = "打开记事本", Group = "工具", Hotkey = "Ctrl+N",
                Simple = { Type = SimpleActionType.LaunchApp, Exe = @"C:\notepad.exe", Args = "-x" } },
            new ComboAction { Id = "p2", Name = "备份流程", Group = "系统",
                Steps = { new Step { Module = "打开记事本" }, new Step { Module = "发送文本" }, new Step { Module = "运行脚本" } } },
            new TextAction { Id = "p3", Name = "插入日期", Group = "文本",
                Text = { Content = "今天是 {datetime}", AppendEnter = true, SendViaClipboard = true } },
        };
        var pvm = new ActionLauncherViewModel(pvActs, _ => { });
        EngineSmokeTests.Assert("VM 预览-默认选中第0项", pvm.SelectedPreview is not null && pvm.SelectedPreview.TypeLabel == "简单动作");
        EngineSmokeTests.Assert("VM 预览-简单操作标签", pvm.SelectedPreview!.Operation == "启动程序", pvm.SelectedPreview.Operation ?? "null");
        EngineSmokeTests.Assert("VM 预览-简单目标", (pvm.SelectedPreview.Target ?? "").Contains("notepad.exe"), pvm.SelectedPreview.Target ?? "null");

        pvm.SelectedIndex = 1; // 组合动作
        EngineSmokeTests.Assert("VM 预览-组合步骤数", pvm.SelectedPreview!.StepCount == 3, $"{pvm.SelectedPreview.StepCount}");
        EngineSmokeTests.Assert("VM 预览-组合步骤摘要含箭头", (pvm.SelectedPreview.StepSummary ?? "").Contains("→"), pvm.SelectedPreview.StepSummary ?? "null");

        pvm.SelectedIndex = 2; // 文本动作
        EngineSmokeTests.Assert("VM 预览-文本类型标签", pvm.SelectedPreview!.TypeLabel == "文本动作", pvm.SelectedPreview.TypeLabel);
        EngineSmokeTests.Assert("VM 预览-文本目标标签=内容", pvm.SelectedPreview.TargetLabel == "内容", pvm.SelectedPreview.TargetLabel);
        EngineSmokeTests.Assert("VM 预览-文本追加回车", pvm.SelectedPreview.AppendEnter);
        EngineSmokeTests.Assert("VM 预览-文本剪贴板", pvm.SelectedPreview.SendViaClipboard);

        var emptyVm = new ActionLauncherViewModel(new List<ActionBase>(), _ => { });
        EngineSmokeTests.Assert("VM 预览-空结果无选中", emptyVm.SelectedPreview is null);
    }
}
