using System.Windows.Input;

namespace AudioControl.App;

internal sealed class UiCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
            execute();
    }

    public void UpdateAvailability() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
