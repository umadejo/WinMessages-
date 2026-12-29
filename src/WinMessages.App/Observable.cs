using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WinMessages.App;

/// <summary>Avisa a la ventana de los cambios.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        field = value;
        Notify(name);
    }

    protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
