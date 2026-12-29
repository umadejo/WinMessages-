using System.Runtime.InteropServices;

namespace WinMessages.App;

public interface IForegroundReader
{
    /// <returns>El número del proceso cuya ventana está delante, o <c>null</c>.</returns>
    int? Read();
}

/// <summary>Único archivo que mira qué ventana está delante, aprobado por el usuario. Solo de qué proceso es: ni su título ni su contenido.</summary>
public sealed class ForegroundReader : IForegroundReader
{
    public int? Read() => GetForegroundWindow() is var window && window != 0 && GetWindowThreadProcessId(window, out var id) != 0 ? id : null;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);
}
