using System.Diagnostics;
using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Navegador del usuario.</summary>
public interface IBrowser
{
    /// <summary>Abre una página web. Rechaza lo que no lo sea: archivos, programas o direcciones sin cifrar.</summary>
    void Open(Uri address);

    /// <summary>Abre la pantalla de Windows Update. No busca ni instala nada.</summary>
    void OpenUpdates();

    /// <summary>Abre el Explorador de Windows con ese archivo o carpeta marcado. No lo abre ni lo ejecuta.</summary>
    void ShowInExplorer(string path);

    /// <summary>Abre una carpeta en el Explorador. Si es de otro equipo y hace falta, Windows pide ahí el usuario y la contraseña.</summary>
    void OpenFolder(string path);
}

public sealed class Browser : IBrowser
{
    public void Open(Uri address)
    {
        if (!WebSearch.IsSafe(address))
        {
            throw new ArgumentException(Tr("Solo se abren páginas web."), nameof(address));
        }

        ThrowIfElevated();

        using var process = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
    }

    public void OpenUpdates()
    {
        ThrowIfElevated();
        using var process = Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true });
    }

    public void ShowInExplorer(string path)
    {
        ThrowIfElevated();
        if (!Path.IsPathFullyQualified(path) || path.Contains('"'))
        {
            throw new ArgumentException(Tr("La ruta no es válida."), nameof(path));
        }

        // La ruta completa, para no abrir otro programa con ese nombre.
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var process = Process.Start(new ProcessStartInfo(explorer, $"/select,\"{path}\"") { UseShellExecute = false });
    }

    public void OpenFolder(string path)
    {
        ThrowIfElevated();

        // Un archivo se ejecutaría. Sin la contraseña de otro equipo no se puede mirar qué es: se abre la raíz de su carpeta compartida, que no puede serlo.
        var isOpen = Directory.Exists(path);
        if (!isOpen && path.StartsWith(@"\\", StringComparison.Ordinal) && path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries) is [var computer, var share, ..] && computer is not ("?" or "."))
        {
            (path, isOpen) = ($@"\\{computer}\{share}", true);
        }

        if (!isOpen || !Path.IsPathFullyQualified(path) || path.Contains('"'))
        {
            throw new ArgumentException(Tr("Esa carpeta no existe, o no se puede entrar en ella."), nameof(path));
        }

        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var process = Process.Start(new ProcessStartInfo(explorer, $"\"{path}\"") { UseShellExecute = false });
    }

    // El programa que se abre heredaría los permisos.
    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("No se abren otros programas como administrador."));
        }
    }
}
