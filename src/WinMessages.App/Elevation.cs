using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Permisos de administrador del programa.</summary>
public interface IElevation
{
    bool IsElevated { get; }

    /// <summary>Abre otra copia como administrador con esos argumentos. Devuelve <c>false</c> si el usuario lo rechaza.</summary>
    bool Restart(IEnumerable<string> arguments);
}

/// <summary>Un cambio que exige permisos, hecho por otra copia del programa que termina enseguida.</summary>
public interface IAdminTask
{
    /// <summary>Devuelve el código de salida de la copia, o <c>null</c> si el usuario no da el permiso.</summary>
    Task<int?> RunAsync(IReadOnlyList<string> arguments);
}

public sealed class Elevation : IElevation, IAdminTask
{
    private const int CancelledByUser = 1223;

    public bool IsElevated => Environment.IsPrivilegedProcess;

    public bool Restart(IEnumerable<string> arguments)
    {
        using var process = Start(arguments);
        return process is not null;
    }

    // Fuera del hilo de la ventana, que se quedaría parada mientras Windows pregunta.
    public Task<int?> RunAsync(IReadOnlyList<string> arguments) => Task.Run(async () =>
    {
        using var process = Start(arguments);
        if (process is null)
        {
            return (int?)null;
        }

        await process.WaitForExitAsync();
        return process.ExitCode;
    });

    /// <summary>Devuelve <c>null</c> si el usuario rechaza el permiso.</summary>
    private static Process? Start(IEnumerable<string> arguments)
    {
        // Con permisos, una biblioteca falsa podría cambiar cualquier cosa del equipo.
        if (NativeLibraries.FindFakes(Path.GetDirectoryName(Environment.ProcessPath)!) is [var fake, ..])
        {
            throw new InvalidOperationException(
                Tr($"junto al programa hay una biblioteca que no es suya (\"{fake}\") y sería peligroso darle permisos. Copia WinMessages.App.exe a una carpeta vacía y ábrelo desde allí."));
        }

        if (NativeLibraries.FindLoaders() is [var variable, ..])
        {
            throw new InvalidOperationException(
                Tr($"Windows tiene puesta la variable de entorno \"{variable}\", que haría cargar código de otro programa con permisos de administrador. Si no la has puesto tú, analiza el equipo con el antivirus. Quítala, cierra la sesión y vuelve a intentarlo."));
        }

        try
        {
            // "runas" muestra la confirmación de Windows.
            return Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
            }) ?? throw new InvalidOperationException(Tr("Windows no ha abierto la copia del programa."));
        }
        catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
        {
            return null;
        }
    }
}
