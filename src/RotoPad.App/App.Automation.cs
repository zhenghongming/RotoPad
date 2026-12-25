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
   // ---------------- 自动运行 + 事件触发（§3.7 / §11） ----------------

   /// <summary>初始化并启动自动运行与事件触发引擎（读取当前 _config 中的规则）。</summary>
    private void StartAutomation(bool runStartupTasks)
    {
        if (_launcher is null || _globalPage is null) return;
        _automation ??= new AutomationCoordinator(
            FindActionByRef, ExecuteActionByRefNonInteractiveAsync,
            msg => _tray?.ShowBalloon("RotoPad", msg));
        _automation.Start(_config, runStartupTasks);
    }

   /// <summary>停止并释放两个引擎（设置变更/恢复配置/退出时调用）。</summary>
    private void StopAutomation()
    {
        _automation?.Stop();
    }

   /// <summary>按 actionRef 解析动作：先按 Id，再按名称（忽略大小写）。</summary>
    private ActionBase? FindActionByRef(string actionRef)
    {
        if (_globalPage is null) return null;
        var byId = _globalPage.Actions.FirstOrDefault(a => a.Id == actionRef);
        if (byId is not null) return byId;
        return _globalPage.Actions.FirstOrDefault(a =>
            string.Equals(a.Name, actionRef, StringComparison.OrdinalIgnoreCase));
    }

   /// <summary>跨全部动作页按 Id 查找动作（热键重映射用）。</summary>
    private ActionBase? FindActionById(string? actionId)
    {
        if (string.IsNullOrEmpty(actionId))
        {
            return null;
        }

        foreach (var page in _allPages)
        {
            var found = page.Actions.FirstOrDefault(a => a.Id == actionId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

   /// <summary>
   /// 按 actionRef 执行动作（供自动运行/事件触发共用）。<paramref name="params"/> 是「运行参数」
   /// （事件触发已做 {输出参数} 插值），此前一路传到这里就被丢掉，界面上的输入框形同虚设。
   /// </summary>
    private async Task ExecuteActionByRefAsync(string actionRef, string? @params, IReadOnlyDictionary<string, object?>? eventOutput = null, bool interactive = true)
    {
        var action = FindActionByRef(actionRef);
        if (action is null)
        {
            Logger.Warn($"未找到目标动作（actionRef={actionRef}），跳过自动运行/事件触发");
            _tray?.ShowBalloon("RotoPad", $"未找到动作：{actionRef}");
            return;
        }

   // 动作执行需在 UI 线程（SendKeys/SendText 走 SendInput，需 STA 线程）。
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp is not null && !disp.CheckAccess())
        {
            disp.Invoke(() => ExecuteActionByRefCore(action, @params, eventOutput, interactive));
        }
        else
        {
            ExecuteActionByRefCore(action, @params, eventOutput, interactive);
        }
    }

   /// <summary>
   /// 非交互入口：自动运行 / 事件触发没有「用户正在等列表」的语境，
   /// 文件夹列表动作改按 AutoRunIndex 直接打开或跳过，不弹浮层。
   /// </summary>
    private Task ExecuteActionByRefNonInteractiveAsync(string actionRef, string? @params, IReadOnlyDictionary<string, object?>? eventOutput)
    {
        return ExecuteActionByRefAsync(actionRef, @params, eventOutput, interactive: false);
    }

    private void ExecuteActionByRefCore(ActionBase action, string? @params, IReadOnlyDictionary<string, object?>? eventOutput = null, bool interactive = true)
    {
   // 自动运行/事件触发无特定目标窗口：传 IntPtr.Zero，模拟器会自行取当前前台窗口。
        _ = ExecuteActionAsync(action, IntPtr.Zero, eventOutput, interactive, @params);
    }

   /// <summary>文本指令命中后触发对应动作（命中已在 UI 线程确认，转发到通用按引用执行入口）。</summary>
    private void OnTextCommandMatched(object? sender, TextCommand cmd)
    {
        if (!string.IsNullOrWhiteSpace(cmd.ActionRef))
        {
            Logger.Info($"文本指令命中：{cmd.Command} → 动作 {cmd.ActionRef}");
            _ = ExecuteActionByRefAsync(cmd.ActionRef, null);
        }
    }
}
