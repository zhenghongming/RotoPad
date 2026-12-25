using System;
using System.Windows.Input;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// WPF 版 RelayCommand：实现 <see cref="System.Windows.Input.ICommand"/>，
/// 用于 XAML 的 Button.Command 等绑定场景，满足 WPF 绑定系统对接口类型的要求。
/// </summary>
public sealed class WpfRelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public WpfRelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

   /// <summary>简化构造：无需参数的命令。</summary>
    public WpfRelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : (Predicate<object?>)(_ => canExecute!()))
    {
    }

    public bool CanExecute(object? parameter) => _canExecute is null || _canExecute(parameter);

    public void Execute(object? parameter) => _execute(parameter);

   /// <summary>手动通知 WPF 重新评估 CanExecute（属性变化时调用）。</summary>
    public void RaiseCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
}
