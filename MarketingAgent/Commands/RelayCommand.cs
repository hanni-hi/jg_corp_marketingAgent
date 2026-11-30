using System.Windows.Input;

namespace MarketingAgent.Commands;

/// <summary>화면에서 호출하는 명령을 실행 및 실행 조건 대리자에 연결합니다.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    /// <summary>명령의 동작과 선택적인 실행 조건을 받습니다.</summary>
    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    /// <summary>현재 매개변수로 명령을 실행할 수 있는지 확인합니다.</summary>
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    /// <summary>전달받은 동작에 명령 매개변수를 넘겨 실행합니다.</summary>
    public void Execute(object? parameter) => _execute(parameter);

    /// <summary>화면에 명령의 실행 가능 여부를 다시 확인하도록 알립니다.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
