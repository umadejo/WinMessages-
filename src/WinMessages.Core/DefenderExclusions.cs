using System.Text;

namespace WinMessages.Core;

/// <summary>Estado de Microsoft Defender, que se lee sin permisos.</summary>
/// <param name="IsFound">Defender ha contestado.</param>
/// <param name="Mode">Cómo trabaja, según Windows.</param>
public sealed record DefenderStatus(DateTime Time, bool IsFound, string Mode, bool IsOn, bool IsRealTime)
{
    /// <summary>Es el antivirus que vigila este equipo. Con otro instalado, Defender está apagado o solo mira.</summary>
    public bool IsMain => IsFound && IsOn && !Mode.Contains("Passive", StringComparison.OrdinalIgnoreCase) && !Mode.Contains("EDR", StringComparison.OrdinalIgnoreCase);
}

public enum ExclusionKind
{
    /// <summary>Carpeta, con todo lo de dentro, o archivo.</summary>
    Path,

    /// <summary>Todos los archivos de un tipo.</summary>
    Extension,

    /// <summary>Lo que abre un programa.</summary>
    Process,

    /// <summary>Una dirección de la red.</summary>
    Address,
}

/// <summary>Algo que Microsoft Defender no vigila.</summary>
/// <param name="Value">Tal como lo tiene Windows: hace falta exacto para quitarlo.</param>
public sealed record Exclusion(ExclusionKind Kind, string Value)
{
    private const int MaxValue = 32_767;

    /// <summary>Línea para pasarla de la copia auxiliar a la ventana.</summary>
    public override string ToString() => $"{(int)Kind}\t{Convert.ToBase64String(Encoding.Unicode.GetBytes(Value))}";

    /// <returns><c>null</c> si la línea no es exactamente lo que se espera.</returns>
    public static Exclusion? Parse(string line)
    {
        if (line.Split('\t') is not [var kind, var value] || ParseKind(kind) is not { } known || value.Length is 0 or > MaxValue * 3)
        {
            return null;
        }

        var bytes = new byte[value.Length];
        return Convert.TryFromBase64String(value, bytes, out var length) && length > 0 && length % 2 == 0
            ? new(known, Encoding.Unicode.GetString(bytes, 0, length))
            : null;
    }

    internal static ExclusionKind? ParseKind(string text) => text switch
    {
        "0" => ExclusionKind.Path,
        "1" => ExclusionKind.Extension,
        "2" => ExclusionKind.Process,
        "3" => ExclusionKind.Address,
        _ => null,
    };
}

/// <summary>Decide qué se puede excluir desde el programa: una carpeta o un archivo concretos. Ante la duda, no.</summary>
public static class ExclusionGuard
{
    public const int MaxPath = 250;

    // En estas sí se puede excluir la carpeta de un programa, pero no enteras.
    private static readonly string[] ProgramFolders = ["Program Files", "Program Files (x86)", "ProgramData"];

    // Donde cae primero casi todo lo que llega de fuera, estén donde estén.
    private static readonly string[] Entrances = ["Temp", "Tmp", "Downloads", "Descargas", "INetCache", "Startup"];

    private static readonly string[] MainFolders =
        ["Desktop", "Documents", "Pictures", "Music", "Videos", "AppData", "Favorites", "Contacts", "Links", "Searches", "Saved Games", "3D Objects"];

    private static readonly string[] SharedFolders = ["Microsoft", "Packages", "Programs", "Common Files", "WindowsApps"];

    /// <summary>Lo escrito por el usuario, sin comillas ni barra final.</summary>
    public static string Clean(string text) => Path.TrimEndingDirectorySeparator(text.Trim().Trim('"').Trim());

    /// <summary>Por qué no se puede excluir, o <c>null</c> si se puede. Mira también que exista y que no sea un enlace.</summary>
    public static string? Check(string path) => Check(path, item => File.Exists(item) || Directory.Exists(item), FinalPath.OfFolder);

    /// <param name="resolve">Da la ruta verdadera.</param>
    public static string? Check(string path, Func<string, bool> exists, Func<string, string> resolve)
    {
        if (CheckForm(path) is { } reason)
        {
            return reason;
        }

        if (!exists(path))
        {
            return Tr("Esa carpeta o ese archivo no existe, o no se puede llegar a él.");
        }

        try
        {
            // Un enlace o un nombre corto podrían llevar a un sitio prohibido.
            return resolve(path).Equals(path, StringComparison.OrdinalIgnoreCase) ? null
                : Tr("Es un enlace, está dentro de uno o es de otro equipo. Escribe la ruta verdadera, en una unidad de este equipo.");
        }
        catch (IOException error)
        {
            return error.Message;
        }
    }

    /// <summary>Lo mismo, sin mirar el disco.</summary>
    public static string? CheckForm(string path)
    {
        // Defender entiende * y ? como comodines y %…% como variables: excluiría más de lo escrito.
        if (path.Length is < 3 or > MaxPath || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
            || path.Any(letter => RuleRequest.IsHidden(letter) || letter is '*' or '?' or '%' or '"' or '<' or '>' or '|' or '/')
            || path.IndexOf(':', 2) >= 0 || (path.Length > 3 && path[^1] == '\\') || (path.Length > 3 && !Path.GetFullPath(path).Equals(path, StringComparison.Ordinal)))
        {
            return Tr("Escribe la ruta completa de una carpeta o un archivo de este equipo, como C:\\Juegos\\MiJuego, sin comodines.");
        }

        var parts = path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return Tr("Es la unidad entera: Defender dejaría de proteger el equipo.");
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if ((FolderGuard.ClosedInRoot.Contains(parts[0], StringComparer.OrdinalIgnoreCase) && !Is(ProgramFolders, parts[0]))
            || path.Equals(windows, StringComparison.OrdinalIgnoreCase) || path.StartsWith(windows + '\\', StringComparison.OrdinalIgnoreCase))
        {
            return Tr("Es de Windows: un virus ahí tiene que poder detectarse.");
        }

        if (parts.Any(part => Is(Entrances, part)))
        {
            return Tr("Las descargas y las carpetas temporales no se excluyen: por ahí entran casi todos los virus. Mueve el programa a una carpeta propia.");
        }

        return IsTooWide(parts) ? Tr("Es una carpeta demasiado amplia. Elige solo la del programa que da el problema.") : null;
    }

    private static bool IsTooWide(string[] parts)
    {
        if (Is(ProgramFolders, parts[0]))
        {
            return parts.Length == 1 || (parts.Length == 2 && Is(SharedFolders, parts[1]))
                || (Is(["ProgramData"], parts[0]) && Is(["Microsoft"], parts[1]));
        }

        if (!Is(["Users"], parts[0]))
        {
            return false;
        }

        // Users, la de cada usuario, las principales de dentro y las que reúnen los datos de todos los programas. En OneDrive, tampoco
        // las de primer nivel: Documentos y Escritorio pueden estar ahí, con el nombre en cualquier idioma.
        var isCloud = parts.Length > 2 && parts[2].StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase);
        return parts.Length switch
        {
            <= 2 => true,
            3 => isCloud || Is(MainFolders, parts[2]),
            4 => isCloud || Is(["AppData"], parts[2]),
            5 => Is(["AppData"], parts[2]) && Is(SharedFolders, parts[4]),
            _ => false,
        };
    }

    private static bool Is(string[] names, string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);
}

public enum DefenderAction
{
    /// <summary>Solo leer la lista, que Windows no enseña sin permiso.</summary>
    List,
    Add,
    Remove,
}

/// <summary>Lo que la ventana pide a la copia elevada. Viaja como argumentos y se comprueba de nuevo al llegar.</summary>
/// <param name="Id">Canal por el que la copia devuelve la lista.</param>
/// <param name="Language">Idioma de la pregunta, de los de dentro del programa.</param>
/// <param name="Item">Lo que se añade o se quita.</param>
public sealed record DefenderCommand(string Id, string Language, DefenderAction Action, Exclusion? Item = null)
{
    public const string Switch = "--defender";

    /// <summary>Última línea de la lista. Sin ella, está cortada.</summary>
    public const string End = ".";

    public string PipeName => TrafficCommand.PipeName(Id);

    public IReadOnlyList<string> ToArguments() => Action switch
    {
        DefenderAction.List => [Switch, Id, Language, nameof(DefenderAction.List)],
        DefenderAction.Add => [Switch, Id, Language, nameof(DefenderAction.Add), Item!.Value],
        _ => [Switch, Id, Language, nameof(DefenderAction.Remove), $"{(int)Item!.Kind}", Item.Value],
    };

    /// <returns><c>null</c> con cualquier cosa que no haya podido escribir <see cref="ToArguments"/>.</returns>
    public static DefenderCommand? Parse(IReadOnlyList<string> arguments)
    {
        if (arguments is not [Switch, var id, "es" or "en", ..] || TrafficCommand.Parse([TrafficCommand.Switch, id]) is null)
        {
            return null;
        }

        return arguments.Skip(3).ToArray() switch
        {
            [nameof(DefenderAction.List)] => new(id, arguments[2], DefenderAction.List),
            [nameof(DefenderAction.Add), var path] when ExclusionGuard.CheckForm(path) is null => new(id, arguments[2], DefenderAction.Add, new(ExclusionKind.Path, path)),
            [nameof(DefenderAction.Remove), var kind, { Length: > 0 } value] when Exclusion.ParseKind(kind) is { } known => new(id, arguments[2], DefenderAction.Remove, new(known, value)),
            _ => null,
        };
    }
}

/// <summary>Con qué acaba la copia elevada. Un número negativo es un error de Windows.</summary>
public static class DefenderResult
{
    public const int Done = 0;
    public const int NotElevated = 2;
    public const int BadArguments = 3;
    public const int NoWindow = 4;

    /// <summary>Ha contestado que no a la pregunta.</summary>
    public const int Declined = 5;

    /// <summary>La organización ha ocultado la lista también a los administradores.</summary>
    public const int Hidden = 6;
    public const int NotAllowed = 7;
    public const int AlreadyThere = 8;
    public const int NotFound = 9;

    /// <summary>Windows ha aceptado el cambio, pero la lista sigue igual.</summary>
    public const int NotApplied = 10;

    /// <param name="code"><c>null</c> si el usuario no ha dado el permiso.</param>
    public static string Describe(int? code) => code switch
    {
        null => Tr("Sin el permiso no se ha leído ni cambiado nada."),
        Declined => Tr("No se ha cambiado nada."),
        NotElevated => Tr("Windows no ha dado el permiso."),
        Hidden => Tr("No disponible: la organización que administra este equipo ha ocultado las excepciones."),
        NotAllowed => Tr("Esa ruta no se puede excluir desde aquí. No se ha cambiado nada."),
        AlreadyThere => Tr("Esa excepción ya estaba."),
        NotFound => Tr("Esa excepción ya no está. La lista está al día."),
        NotApplied => Tr("Windows no ha aplicado el cambio. Puede que lo controle la organización que administra este equipo."),
        _ => Tr($"Microsoft Defender no ha contestado como se esperaba (código {code})."),
    };
}

/// <summary>Fila de la lista de excepciones.</summary>
/// <param name="Note">Lo que conviene saber de ella, o vacío.</param>
public sealed record ExclusionRow(Exclusion Item, string Note, bool IsWarning)
{
    public string KindText => DefenderReport.Describe(Item.Kind);

    public string Value => LineFormatter.ToSingleLine(Item.Value);
}

public static class DefenderReport
{
    public static string Describe(ExclusionKind kind) => kind switch
    {
        ExclusionKind.Path => Tr("Carpeta o archivo"),
        ExclusionKind.Extension => Tr("Tipo de archivo"),
        ExclusionKind.Process => Tr("Lo que abre un programa"),
        _ => Tr("Dirección de la red"),
    };

    public static string DescribeState(DefenderStatus status) =>
        !status.IsFound ? Tr("Microsoft Defender no contesta. Puede estar apagado, o usas otro antivirus: sus excepciones se gestionan en ese programa.")
        : !status.IsMain ? Tr("Microsoft Defender no es el antivirus que vigila este equipo. Si usas otro, sus excepciones se gestionan en ese programa.")
        : status.IsRealTime ? Tr("Microsoft Defender está encendido y vigila en tiempo real.")
        : Tr("Microsoft Defender está encendido, pero su protección en tiempo real está apagada.");

    /// <param name="exists">Si está en el disco. Solo se pregunta por rutas normales de este equipo.</param>
    public static ExclusionRow ToRow(Exclusion item, Func<string, bool> exists)
    {
        var (note, isWarning) = item.Kind switch
        {
            ExclusionKind.Extension => (Tr("Vale para todos los archivos de ese tipo, en cualquier carpeta."), true),
            ExclusionKind.Process => (Tr("No se vigilan los archivos que abre ese programa."), false),
            ExclusionKind.Address => (Tr("No se vigila lo que llega de esa dirección."), false),
            _ => DescribePath(item.Value, exists),
        };
        return new(item, note, isWarning);
    }

    /// <summary>Lo que se pregunta antes de añadirla. Lo enseña la copia elevada.</summary>
    public static string AskAdd(string path, bool isFolder) =>
        (isFolder ? Tr("¿Quieres que Microsoft Defender deje de vigilar esta carpeta?") : Tr("¿Quieres que Microsoft Defender deje de vigilar este archivo?"))
        + $"\n\n{path}\n\n"
        + (isFolder ? Tr("Vale para todo lo que tiene dentro y para lo que se guarde después. ") : "")
        + Tr("Un virus ahí no se detectaría. Hazlo solo si te fías del programa y sabes que es una falsa alarma.\n\nSi no has pulsado tú Añadir excepción en WinMessages, contesta que no.");

    public static string AskRemove(ExclusionRow row) =>
        Tr($"{row.KindText}:\n{row.Value}\n\nMicrosoft Defender volverá a vigilarlo. Si un programa dependía de esta excepción, puede ir más lento o quedar bloqueado. ¿Quito la excepción?");

    public static string ToText(IEnumerable<ExclusionRow> rows) =>
        string.Join(Environment.NewLine, rows.Select(row => string.Join('\t', row.KindText, row.Value, row.Note)));

    private static (string Note, bool IsWarning) DescribePath(string path, Func<string, bool> exists)
    {
        if (path.AsSpan().IndexOfAny("*?%") >= 0)
        {
            return (Tr("Lleva comodines o variables: puede abarcar más de lo que parece."), true);
        }

        // Preguntar por una carpeta de otro equipo sería conectarse a él.
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return (Tr("Está en otro equipo de la red."), false);
        }

        var clean = Path.TrimEndingDirectorySeparator(path);
        return ExclusionGuard.CheckForm(clean) is not null ? (Tr("Es muy amplia o delicada. Si no la has puesto tú, conviene quitarla."), true)
            : exists(clean) ? ("", false)
            : (Tr("No se encuentra en este equipo: quizá ya no haga falta."), false);
    }
}
