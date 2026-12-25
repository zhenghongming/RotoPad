using System;
using System.Collections.Generic;
using System.Linq;
using RotoPad.App.Infrastructure;
using RotoPad.Core;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>
/// 文本指令服务。
///
/// 内部持有 <see cref="LowLevelKeyboardHook"/>：用户在任意程序输入框中输入
/// 「激活符 + 指令词」后敲终止符（空格/回车/Tab），钩子提交词 → 本服务匹配配置 →
/// 命中则删除已输入的指令文本（Backspace 序列）并触发 <see cref="CommandMatched"/>，
/// 由订阅者（App）执行对应面板动作；同时抑制该终止符，避免留下多余空格/回车/Tab。
///
/// 纯匹配逻辑见 <see cref="TextCommandMatcher"/>（可离线测试）。
/// </summary>
public sealed class TextCommandService : IDisposable
{
    private readonly LowLevelKeyboardHook _hook;
    private List<TextCommand> _commands = new();
    private char _activationChar = '/';
    private bool _enabled = true;
    private bool _disposed;

   /// <summary>命中文本指令时触发；事件参数即命中的 <see cref="TextCommand"/>（含 ActionRef）。</summary>
    public event EventHandler<TextCommand>? CommandMatched;

    public TextCommandService()
    {
        _hook = new LowLevelKeyboardHook();
        _hook.WordCommitted += OnWordCommitted;
    }

   /// <summary>是否启用文本指令监听。</summary>
    public bool Enabled
    {
        get => _enabled;
        set => SetEnabled(value);
    }

   /// <summary>更新指令列表与激活符（热更新，无需重启钩子）。</summary>
    public void SetCommands(IEnumerable<TextCommand>? commands, char activationChar)
    {
        _commands = commands?.ToList() ?? new List<TextCommand>();
        _activationChar = activationChar;
    }

   /// <summary>启用 / 禁用监听（热切换钩子）。</summary>
    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (enabled)
        {
            _hook.Start();
            Logger.Info("文本指令已启用，激活符='" + (_activationChar == '\0' ? "(无)" : _activationChar.ToString()) + "'，指令数=" + _commands.Count);
        }
        else
        {
            _hook.Stop();
            Logger.Info("文本指令已禁用");
        }
    }

    public void Start()
    {
        if (_enabled)
        {
            _hook.Start();
        }
    }

    /// <summary>鼠标等指针操作可能切换了输入焦点：立即作废尚未提交的指令词。</summary>
    public void NotifyPointerActivity() => _hook.ResetBuffer();

    private bool OnWordCommitted(KeyboardWordEventArgs e)
    {
        try
        {
            if (!_enabled || _commands.Count == 0)
            {
                return false;
            }

   // 仅对「以激活符开头」的词记录候选日志，避免正常打字（每个空格/回车/Tab）刷屏。
            bool isCandidate = _activationChar == '\0' || e.Word.StartsWith(_activationChar.ToString());

            var cmd = TextCommandMatcher.Match(e.Word, _activationChar, _commands, e.Terminator);
            if (cmd is null)
            {
   // 未命中的候选词不写日志：用户在任何程序里输入的以激活符开头的内容都会被原样记进日志文件
                return false;
            }

            if (isCandidate)
            {
                Logger.Info("文本指令命中: '" + e.Word + "' 终止符=" + e.Terminator + " → 动作=" + cmd.ActionRef);
            }

   // 删除已输入的指令文本（激活符 + 指令词）；终止符总被抑制，不计入。
            int del = TextCommandMatcher.DeleteLength(e.Word, cmd.RemoveTyped);
            if (del > 0)
            {
                if (!KeyboardSimulator.SendBackspaces(del))
                {
                    Logger.Warn("文本指令：退格删除失败（可能目标窗口权限更高或前台已切换），本次不执行动作");
                    return false;
                }

                Logger.Info("已发送退格删除指令文本，字符数=" + del);
            }

   // 触发动作：在 UI 线程异步执行，避免阻塞键盘回调（动作内部可能耗时 / 注入按键）。
            var actionRef = cmd.ActionRef;
            if (!string.IsNullOrWhiteSpace(actionRef))
            {
                var handler = CommandMatched;
                var captured = cmd;
                System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                    handler?.Invoke(this, captured));
                Logger.Info("已派发动作触发（UI 线程）: " + actionRef);
            }

   // 命中即抑制终止符，避免留下多余的空格 / 回车 / Tab。
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "文本指令匹配 / 触发异常");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hook.WordCommitted -= OnWordCommitted;
        _hook.Dispose();
        CommandMatched = null;
    }
}
