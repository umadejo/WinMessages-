using System.Globalization;

namespace WinMessages.Core;

/// <param name="Folder">Carpeta donde se copian los registros, o vacío si se quedan en la de WinMessages.</param>
public sealed record JournalSettings(TimeSpan Interval, string Folder = "")
{
    /// <summary>Segundos entre dos muestras que se pueden elegir.</summary>
    public static readonly IReadOnlyList<int> Seconds = [1, 5, 10, 60];

    public static readonly JournalSettings Default = new(TimeSpan.FromSeconds(1));

    public IReadOnlyList<string> Format() => [$"intervalo={((int)Interval.TotalSeconds).ToString(CultureInfo.InvariantCulture)}", $"carpeta={Folder}"];

    /// <summary>Lo que no se entiende se queda como viene de fábrica.</summary>
    public static JournalSettings Parse(IEnumerable<string> lines)
    {
        var settings = Default;
        foreach (var line in lines)
        {
            if (line.StartsWith("intervalo=", StringComparison.Ordinal) && int.TryParse(line.AsSpan(10), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && Seconds.Contains(seconds))
            {
                settings = settings with { Interval = TimeSpan.FromSeconds(seconds) };
            }
            else if (line.StartsWith("carpeta=", StringComparison.Ordinal))
            {
                settings = settings with { Folder = line[8..].Trim() };
            }
        }

        return settings;
    }
}

/// <summary>Resultado de la última copia a la carpeta elegida.</summary>
/// <param name="Copied">En UTC, la última copia que salió bien.</param>
/// <param name="Error">Por qué ha fallado la última, o vacío.</param>
public sealed record JournalCopyState(DateTime? Copied, string Error)
{
    public IReadOnlyList<string> Format() => [Copied is { } time ? DayFile.FormatTime(time) : "", LineFormatter.ToSingleLine(Error)];

    public static JournalCopyState? Parse(IReadOnlyList<string> lines) =>
        lines.Count < 2 ? null : new(DayFile.IsTime(lines[0], out var time) ? time : null, LineFormatter.ToSingleLine(lines[1]));
}

/// <summary>Decide qué carpetas valen para guardar los registros, y pone los textos de la prueba.</summary>
public static class JournalFolder
{
    /// <summary>
    /// Ruta verdadera de una carpeta que existe, sin enlaces. Una letra de unidad de red pasa a la ruta del otro equipo,
    /// porque la letra puede no estar cuando se copie.
    /// </summary>
    /// <exception cref="IOException">No vale, o no se puede entrar. También puede ser de permisos.</exception>
    public static string Resolve(string text)
    {
        var path = Normalize(text);

        // Mirar dentro es lo que da el motivo exacto cuando no se puede entrar.
        using (var items = Directory.EnumerateFileSystemEntries(path).GetEnumerator())
        {
            items.MoveNext();
        }

        var folder = Path.TrimEndingDirectorySeparator(FinalPath.OfFolder(path));
        ExportFile.CheckFolder(folder, FinalPath.OfFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), Environment.IsPrivilegedProcess);
        return folder;
    }

    /// <summary>Comprueba lo escrito sin tocar el disco ni la red.</summary>
    /// <exception cref="IOException">No es la ruta completa de una carpeta.</exception>
    public static string Normalize(string text)
    {
        var path = text.Trim().Trim('"').Trim();
        if (!Path.IsPathFullyQualified(path) || path.Contains('"') || path.StartsWith(@"\\?", StringComparison.Ordinal) || path.StartsWith(@"\\.", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal) || path.IndexOf(':', Math.Min(2, path.Length)) >= 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
            || (path.StartsWith(@"\\", StringComparison.Ordinal) && path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length < 2))
        {
            throw new IOException(Tr("Escribe la ruta completa de una carpeta, como D:\\Registros o \\\\NAS\\registros."));
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>El otro equipo, si la ruta es de red. Si no, vacío.</summary>
    public static string GetComputer(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path[2..].Split('\\')[0] : "";

    /// <summary>Cuántos días caben.</summary>
    /// <param name="perDay">Bytes que ocupa un día.</param>
    public static string DescribeSpace(long free, long perDay)
    {
        var days = free / Math.Max(1, perDay);
        return days >= JournalFormat.Days
            ? Tr($"{ResourceReport.Size(free)} libres: caben de sobra los {JournalFormat.Days} días que se guardan (unos {ResourceReport.Size(perDay * JournalFormat.Days)}).")
            : Tr($"{ResourceReport.Size(free)} libres: solo caben unos {days} días de los {JournalFormat.Days} que se guardan.");
    }

    /// <summary>El motivo de un fallo con archivos, en una frase.</summary>
    public static string DescribeError(Exception error) => (error, error.HResult & 0xFFFF) switch
    {
        (UnauthorizedAccessException, _) or (_, 5) => Tr("Sin permiso."),
        (_, 2 or 3 or 267) => Tr("Esa carpeta no existe."),
        (_, 53 or 51 or 64 or 121 or 1231) => Tr("El otro equipo no contesta."),
        (_, 67 or 55) => Tr("Ese equipo no comparte ninguna carpeta con ese nombre."),
        (_, 1326 or 86 or 1327 or 1330 or 1331 or 1907 or 1909) => Tr("El usuario o la contraseña no valen."),
        (_, 1219) => Tr("Ya hay una conexión abierta con ese equipo y otro usuario."),
        (_, 1272) => Tr("Windows no deja entrar sin usuario y contraseña."),
        (_, 0x27 or 0x70) => Tr("No queda espacio."),
        (_, 19) => Tr("Está protegida contra escritura."),
        (TimeoutException, _) => Tr("No ha contestado a tiempo."),
        _ => error.Message,
    };

    /// <summary>Qué mirar. Nada que cambie el equipo.</summary>
    public static string Advise(Exception error) => (error.HResult & 0xFFFF) switch
    {
        2 or 3 or 267 => Tr("Créala antes, o elige otra."),
        67 or 55 => Tr("Revisa el nombre de la carpeta compartida en el NAS o en el otro equipo."),
        53 or 51 or 64 or 121 or 1231 => Tr("Comprueba que esté encendido y en la misma red."),
        1219 => Tr("Cierra la sesión de Windows y vuelve a entrar, o usa el mismo usuario que en la otra conexión."),
        _ => Tr("Pulsa Abrir carpeta: Windows te pedirá el usuario y la contraseña. Marca Recordar mis credenciales y repite la prueba."),
    };
}
