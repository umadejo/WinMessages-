using System.Text;

namespace WinMessages.Core;

/// <summary>Guarda una exportación sin dañar otros archivos. Los errores son <see cref="IOException"/> o de permisos.</summary>
public static class ExportFile
{
    /// <summary>Comprueba el destino sin escribir nada y devuelve su ruta completa.</summary>
    public static string CheckTarget(string path, bool force) => Check(path, force).Shown;

    // Shown es la ruta que escribió el usuario, completa; Real, la verdadera, ya sin enlaces.
    private static (string Shown, string Real) Check(string path, bool force)
    {
        var target = Path.GetFullPath(path);

        // Rutas de dispositivo y flujos alternativos ("archivo.txt:otro"), que esquivarían las comprobaciones.
        if (target.StartsWith(@"\\?\", StringComparison.Ordinal)
            || target.StartsWith(@"\\.\", StringComparison.Ordinal)
            || target.IndexOf(':', Math.Min(2, target.Length)) >= 0)
        {
            throw new IOException(Tr($"\"{path}\" no es una ruta de archivo normal."));
        }

        if (Path.GetFileName(target).AsSpan().ContainsAny(Path.GetInvalidFileNameChars()))
        {
            throw new IOException(Tr($"\"{path}\" tiene caracteres que Windows no permite en un nombre de archivo."));
        }

        if (Path.GetExtension(target).ToLowerInvariant() is ".evtx" or ".evt")
        {
            throw new IOException(Tr("No se escribe en archivos de registro de Windows (.evtx)."));
        }

        if (Directory.Exists(target))
        {
            throw new IOException(Tr($"\"{target}\" es una carpeta."));
        }

        if (!Directory.Exists(Path.GetDirectoryName(target)))
        {
            throw new IOException(Tr($"No existe la carpeta \"{Path.GetDirectoryName(target)}\"."));
        }

        var folder = FinalPath.OfFolder(Path.GetDirectoryName(target)!);
        CheckFolder(
            folder,
            FinalPath.OfFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
            Environment.IsPrivilegedProcess);

        if (!force && File.Exists(target))
        {
            throw new IOException(Tr($"\"{target}\" ya existe. Usa --force para reemplazarlo."));
        }

        return (target, Path.Combine(folder, Path.GetFileName(target)));
    }

    /// <summary>Rechaza las carpetas protegidas. Las rutas son las verdaderas, ya sin enlaces.</summary>
    public static void CheckFolder(string folder, string windows, bool isAdministrator)
    {
        if (IsInside(Path.Combine(folder, "x"), windows))
        {
            throw new IOException(Tr("No se escribe dentro de la carpeta de Windows."));
        }

        // Una ruta de red puede llevar a la carpeta de Windows de este equipo, y como administrador nada lo impediría.
        if (isAdministrator && folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new IOException(Tr("Como administrador no se guarda en carpetas de red. Elige una carpeta de este equipo."));
        }
    }

    /// <summary>
    /// Escribe en un archivo temporal de la misma carpeta y le da el nombre final al terminar:
    /// si algo falla, el archivo anterior sigue intacto.
    /// </summary>
    public static void Write(string path, bool force, Encoding encoding, Action<TextWriter> write)
    {
        // Se escribe en la ruta verdadera, la misma que se ha comprobado: un enlace cambiado después no influye.
        var target = Check(path, force).Real;
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";

        // CreateNew garantiza que el temporal es nuestro y que se puede borrar si algo falla.
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (var writer = new StreamWriter(stream, encoding))
            {
                write(writer);
            }

            File.Move(temporary, target, overwrite: force);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>Sustituye un archivo de texto propio: el anterior sigue entero hasta que el nuevo está completo.</summary>
    public static void WriteLines(string path, IEnumerable<string> lines) => Write(path, force: true, new UTF8Encoding(false), writer =>
    {
        foreach (var line in lines)
        {
            writer.WriteLine(line);
        }
    });

    /// <summary>Explica un error al guardar. Los textos de .NET salen en inglés y no dicen qué hacer.</summary>
    public static string Describe(Exception error) => (error, error.HResult & 0xFFFF) switch
    {
        (UnauthorizedAccessException, _) =>
            Tr("sin permiso. Puede que el archivo esté abierto en otro programa, que sea de solo lectura o que no puedas escribir en esa carpeta."),
        (IOException, 0x20 or 0x21) => Tr("el archivo está abierto en otro programa."),
        (IOException, 0x27 or 0x70) => Tr("no queda espacio en el disco."),
        _ => error.Message,
    };

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
