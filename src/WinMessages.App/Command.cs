using System.Windows.Input;

namespace WinMessages.App;

/// <summary>Acción de un botón o una tecla.</summary>
public sealed class Command(Action execute, Func<bool> canExecute) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute();

    public void Execute(object? parameter)
    {
        // WPF ya lo comprueba en los botones, pero no quien la llama desde el código.
        if (canExecute())
        {
            execute();
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
