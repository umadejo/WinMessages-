namespace WinMessages.Core;

/// <summary>Decide qué carpetas se pueden borrar desde el programa. Ante la duda, no.</summary>
/// <param name="closed">Carpetas que no se borran, ni nada de lo que tienen dentro.</param>
/// <param name="kept">Carpetas que no se borran, aunque sí las de dentro.</param>
/// <param name="usersFolder">Donde están las carpetas de todos los usuarios.</param>
/// <param name="profile">La del usuario actual: en las de los demás no se toca nada.</param>
/// <param name="resolve">Da la ruta verdadera de una carpeta.</param>
public sealed class FolderGuard(IEnumerable<string> closed, IEnumerable<string> kept, string usersFolder, string profile, Func<string, string> resolve)
{
    // De Windows, en la raíz de cualquier unidad.
    internal static readonly string[] ClosedInRoot =
        ["$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI", "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "Documents and Settings", "$WinREAgent", "$SysReset", "$GetCurrent", "Config.Msi", "MSOCache", "inetpub", "PerfLogs"];

    private readonly List<string> closed = [.. closed.Where(path => path.Length > 0).Select(Normalize)];
    private readonly List<string> kept = [.. kept.Where(path => path.Length > 0).Append(profile).Select(Normalize)];
    private readonly string usersFolder = Normalize(usersFolder);
    private readonly string profile = Normalize(profile);

    public static FolderGuard ForThisComputer()
    {
        static string Get(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        var profile = Get(Environment.SpecialFolder.UserProfile);
        return new(
            [
                Get(Environment.SpecialFolder.Windows), Get(Environment.SpecialFolder.ProgramFiles), Get(Environment.SpecialFolder.ProgramFilesX86),
                Get(Environment.SpecialFolder.CommonApplicationData),
            ],
            [
                Get(Environment.SpecialFolder.MyDocuments), Get(Environment.SpecialFolder.DesktopDirectory), Get(Environment.SpecialFolder.MyPictures),
                Get(Environment.SpecialFolder.MyMusic), Get(Environment.SpecialFolder.MyVideos), Path.Combine(profile, "Downloads"),
                Path.Combine(profile, "Documents"), Path.Combine(profile, "Desktop"), Path.Combine(profile, "Pictures"), Path.Combine(profile, "Music"), Path.Combine(profile, "Videos"),
                Path.Combine(profile, "OneDrive"), Environment.GetEnvironmentVariable("OneDrive") ?? "",
                Environment.GetEnvironmentVariable("OneDriveConsumer") ?? "", Environment.GetEnvironmentVariable("OneDriveCommercial") ?? "", Path.Combine(profile, "AppData", "LocalLow"),
                Get(Environment.SpecialFolder.ApplicationData), Get(Environment.SpecialFolder.LocalApplicationData),
                Path.Combine(Get(Environment.SpecialFolder.LocalApplicationData), "Microsoft"), Path.Combine(Get(Environment.SpecialFolder.ApplicationData), "Microsoft"),
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()),

                // La del propio programa, y la que lo contiene.
                Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                Path.GetDirectoryName(Environment.ProcessPath) ?? "",
            ],
            Path.GetDirectoryName(profile) ?? profile, profile, FinalPath.OfFolder);
    }

    /// <summary>Por qué no se puede borrar, o <c>null</c> si se puede.</summary>
    public string? Check(string path)
    {
        // Solo una ruta completa y normal, de una unidad con letra: ni de red, ni de dispositivo, ni con «..».
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' || !Path.IsPathFullyQualified(path)
            || !Normalize(path).Equals(Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase))
        {
            return Tr("Solo se borran carpetas de una unidad de este equipo.");
        }

        var folder = Normalize(path);
        if (Path.GetPathRoot(folder) is not { } root || folder.Length <= root.Length)
        {
            return Tr("Es la unidad entera: no se borra desde aquí.");
        }

        string real;
        try
        {
            real = Normalize(resolve(folder));
        }
        catch (IOException error)
        {
            return error.Message;
        }

        // Un enlace en cualquier punto de la ruta llevaría a otro sitio.
        if (!real.Equals(folder, StringComparison.OrdinalIgnoreCase))
        {
            return Tr("Es un enlace, o está dentro de uno: lleva a otra carpeta y no se borra desde aquí.");
        }

        var first = folder[root.Length..].Split('\\')[0];
        if (closed.Any(item => IsInside(folder, item) || IsInside(item, folder)) || ClosedInRoot.Contains(first, StringComparer.OrdinalIgnoreCase))
        {
            return Tr("Es de Windows o de los programas instalados: no se borra desde aquí. Los programas se quitan en Configuración > Aplicaciones.");
        }

        if (kept.Any(item => IsInside(item, folder)))
        {
            return Tr("Es una de las carpetas principales de tu usuario o de Windows. Puedes borrar carpetas de dentro, pero no esta.");
        }

        return IsInside(folder, usersFolder) && !IsInside(folder, profile) ? Tr("Es de otro usuario del equipo: no se borra desde aquí.") : null;
    }

    /// <summary><paramref name="path"/> es esa carpeta o está dentro de ella.</summary>
    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == '\\' || folder[^1] == '\\');

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
