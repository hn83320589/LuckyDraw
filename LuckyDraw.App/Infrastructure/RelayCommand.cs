using System.Windows.Input;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 最小可用的 ICommand。CanExecute 掛在 <see cref="CommandManager.RequerySuggested"/> 上,
/// 讓按鈕的啟用狀態在使用者操作(勾選缺席、輸入獎項名稱)之後自動重新評估。
/// </summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    private readonly Action _execute = execute ?? throw new ArgumentNullException(nameof(execute));

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => _execute();
}
