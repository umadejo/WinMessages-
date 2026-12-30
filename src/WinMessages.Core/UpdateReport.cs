using System.Globalization;
using System.Text.RegularExpressions;

namespace WinMessages.Core;

/// <summary>Actualización que Windows ha encontrado y no está instalada.</summary>
/// <param name="Articles">Números de los artículos de Microsoft (KB), sin letras.</param>
/// <param name="Categories">Identificadores de su clasificación.</param>
/// <param name="Severity">Gravedad según Microsoft, en inglés, o vacío si no la da.</param>
/// <param name="Restart">0, no reinicia; 1, siempre; 2, puede pedirlo.</param>
public sealed record PendingUpdate(
    string Title, string Description, IReadOnlyList<string> Articles, IReadOnlyList<string> Categories, string Severity, bool IsBeta, bool IsOptional, bool IsDownloaded, int Restart)
{
    /// <summary>Microsoft la marca como obligatoria: suelen ser piezas del propio Windows Update.</summary>
    public bool IsMandatory { get; init; }
}

public enum UpdateNeed
{
    /// <summary>Windows ya no la tiene en su lista, y el historial no lo dice.</summary>
    Unknown,

    /// <summary>La marca así Microsoft.</summary>
    Mandatory,

    /// <summary>No lleva esa marca, pero Windows la instala sin que nadie la elija.</summary>
    Automatic,

    /// <summary>Solo si el usuario la elige.</summary>
    Optional,
}

/// <summary>Anotación del historial de Windows Update.</summary>
/// <param name="Time">En hora local.</param>
/// <param name="Result">2, bien; 3, con errores; 4, ha fallado; 5, cancelada.</param>
/// <param name="Service">Identificador del servicio que la trajo.</param>
public sealed record InstalledUpdate(DateTime Time, string Title, int Result, int Code, string Service, bool IsRemoval = false)
{
    public UpdateNeed Need { get; init; }
}

/// <param name="LastSearch">En hora local, o <c>null</c> si no se sabe.</param>
/// <param name="NeedsRestart"><c>null</c> si Windows no lo dice.</param>
/// <param name="Problem">Por qué falta el historial, o vacío.</param>
public sealed record UpdateSnapshot(
    DateTime Time, string Windows, IReadOnlyList<PendingUpdate> Pending, IReadOnlyList<InstalledUpdate> History, DateTime? LastSearch, bool? NeedsRestart, string Problem = "");

public enum UpdateKind
{
    /// <summary>Marcada como prueba por Microsoft.</summary>
    Beta,

    /// <summary>Solo se instala si el usuario la elige. Suelen ser las preliminares de fin de mes.</summary>
    Optional,
    Security,
    Antivirus,
    Final,
}

/// <summary>Fila de cualquiera de las dos listas.</summary>
public abstract record UpdateRow(string Title, string Article, string Detail)
{
    /// <summary>Página de Microsoft con lo que cambia y sus fallos conocidos, o <c>null</c> si no tiene artículo.</summary>
    public Uri? Page => UpdateReport.PageOf(Article);

    public string ArticleText => Article.Length == 0 ? "" : $"KB{Article}";
}

public sealed record PendingRow(string Title, string Article, string Detail, UpdateKind Kind, string KindText, UpdateNeed Need, string Stability, string State) : UpdateRow(Title, Article, Detail)
{
    public string NeedText => UpdateReport.Describe(Need);

    public bool IsUnstable => Kind is UpdateKind.Beta or UpdateKind.Optional;
}

/// <param name="IsProblem">Ha fallado y no consta que se instalara después.</param>
/// <param name="IsRoutine">Definiciones del antivirus o aplicaciones de la Tienda.</param>
public sealed record InstalledRow(string Title, string Article, string Detail, DateTime Time, UpdateNeed Need, string State, bool IsProblem, bool IsRoutine) : UpdateRow(Title, Article, Detail)
{
    public string NeedText => UpdateReport.Describe(Need);

    public string TimeText => Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>Qué actualizaciones de Windows faltan y qué se puede esperar de ellas.</summary>
/// <param name="IsWarning">Conviene hacer algo.</param>
public sealed partial record UpdateReport(string Summary, bool IsWarning, string Windows, IReadOnlyList<PendingRow> Pending, IReadOnlyList<InstalledRow> History)
{
    public static string Limits =>
        Tr("Windows no dice si una actualización es estable, solo de qué tipo es. Una versión final también puede tener fallos: los conocidos están en su página de Microsoft.");

    /// <summary>Estado de cada versión de Windows y sus fallos conocidos, según Microsoft.</summary>
    public static Uri HealthPage => new($"https://learn.microsoft.com/{Region}/windows/release-health/");

    // Los idiomas añadidos leen las páginas en inglés: no todas están en el suyo.
    private static string Region => Languages.Current == Languages.Spanish ? "es-es" : "en-us";

    private const string SecurityUpdates = "0fa1201d-4330-4fa8-8ae9-b877473b6441";
    private const string DefinitionUpdates = "e0789628-ce08-4437-be74-2495b842f43b";
    private const string DefinitionsArticle = "2267602";
    private const string Store = "855e8a7c-ecb4-4ca3-b045-1dfa50104289";
    private const int Installed = 2;
    private const int InstalledWithErrors = 3;
    private const int Failed = 4;
    private const int Cancelled = 5;
    private const int MaxText = 2000;
    private static readonly TimeSpan OldSearch = TimeSpan.FromDays(7);

    public static UpdateReport Create(UpdateSnapshot snapshot)
    {
        List<PendingRow> pending = [.. snapshot.Pending.Select(Describe).OrderBy(row => Order(row.Kind)).ThenBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase)];
        var history = Describe(snapshot.History);
        var (summary, isWarning) = Summarize(snapshot, pending);
        return new(summary, isWarning, LineFormatter.ToSingleLine(snapshot.Windows), pending, history);
    }

    /// <summary>La dirección es fija y solo lleva el número: nunca sale entera de los datos del equipo.</summary>
    public static Uri? PageOf(string article) =>
        article.Length is >= 6 and <= 8 && article.All(char.IsAsciiDigit) ? new($"https://support.microsoft.com/{Region}/help/{article}") : null;

    public static UpdateKind KindOf(PendingUpdate update) => update switch
    {
        { IsBeta: true } => UpdateKind.Beta,
        { IsOptional: true } => UpdateKind.Optional,
        _ when Has(update, DefinitionUpdates) => UpdateKind.Antivirus,
        _ when Has(update, SecurityUpdates) || update.Severity.Length > 0 => UpdateKind.Security,
        _ => UpdateKind.Final,
    };

    /// <summary>Si es obligatoria, en pocas palabras.</summary>
    public static string Describe(UpdateNeed need) => need switch
    {
        UpdateNeed.Mandatory => Tr("Sí"),
        UpdateNeed.Automatic => Tr("Se instala sola"),
        UpdateNeed.Optional => Tr("No: es opcional"),
        _ => Tr("No consta"),
    };

    public static UpdateNeed NeedOf(bool isMandatory, bool isOptional) => isMandatory ? UpdateNeed.Mandatory : isOptional ? UpdateNeed.Optional : UpdateNeed.Automatic;

    private static string Explain(UpdateNeed need) => need switch
    {
        UpdateNeed.Mandatory => Tr("Obligatoria: Microsoft la marca así, y recomienda instalar todas las que lo están."),
        UpdateNeed.Automatic => Tr("No lleva la marca de obligatoria, pero Windows la instala solo, sin que la elijas, salvo que hayas pausado las actualizaciones."),
        UpdateNeed.Optional => Tr("No es obligatoria: solo se instala si tú la eliges."),
        _ => Tr("No consta si era obligatoria: el historial de Windows no lo guarda, y ya no la tiene en su lista, normalmente porque otra más nueva la ha sustituido."),
    };

    public string ToText(IEnumerable<InstalledRow> history) => string.Join(Environment.NewLine,
    [
        Windows,
        Summary,
        "",
        Tr("Pendiente\tArtículo\t¿Es obligatoria?\tTipo\t¿Es estable?\tEstado"),
        .. Pending.Select(row => string.Join('\t', row.Title, row.ArticleText, row.NeedText, row.KindText, row.Stability, row.State)),
        "",
        Tr("Fecha\tInstalada\tArtículo\t¿Era obligatoria?\tResultado"),
        .. history.Select(row => string.Join('\t', row.TimeText, row.Title, row.ArticleText, row.NeedText, row.State)),
        "",
        Limits,
    ]);

    private static bool Has(PendingUpdate update, string category) => update.Categories.Contains(category, StringComparer.OrdinalIgnoreCase);

    // Lo que conviene instalar, primero; las pruebas, al final.
    private static int Order(UpdateKind kind) => kind switch { UpdateKind.Security => 0, UpdateKind.Final => 1, UpdateKind.Antivirus => 2, UpdateKind.Optional => 3, _ => 4 };

    private static PendingRow Describe(PendingUpdate update)
    {
        var kind = KindOf(update);
        var need = NeedOf(update.IsMandatory, update.IsOptional);
        var (name, stability, meaning) = kind switch
        {
            UpdateKind.Beta => (Tr("Beta"), Tr("No: es de prueba"), Tr("Microsoft la marca como versión de prueba. No la instales en un equipo que necesites.")),
            UpdateKind.Optional => (Tr("Opcional o preliminar"), Tr("Mejor esperar"),
                Tr("Windows no la instala si tú no la eliges. Las opcionales de fin de mes son preliminares: adelantan lo que llega a todos el mes siguiente, para comprobarlo antes. Si buscas estabilidad, espera.")),
            UpdateKind.Security => (Tr("De seguridad"), Tr("Versión final"), Tr("Publicada para todos. Corrige fallos de seguridad: conviene no retrasarla.")),
            UpdateKind.Antivirus => (Tr("Antivirus"), Tr("Versión final"), Tr("Definiciones del antivirus de Windows. Salen muy a menudo y se instalan solas.")),
            _ => (Tr("Normal"), Tr("Versión final"), Tr("Publicada para todos.")),
        };
        var severity = update.Severity switch
        {
            "" => "",
            "Critical" => Tr("crítica"),
            "Important" => Tr("importante"),
            "Moderate" => Tr("moderada"),
            "Low" => Tr("baja"),
            _ => Clean(update.Severity),
        };
        var restart = update.Restart switch { 0 => Tr("No hace falta reiniciar."), 1 => Tr("Hay que reiniciar."), _ => Tr("Puede pedir que reinicies.") };
        var title = Clean(update.Title);
        var article = update.Articles.FirstOrDefault(item => PageOf(item) is not null) ?? "";
        return new(
            title,
            article,
            string.Join(Environment.NewLine,
            [
                title,
                Explain(need),
                $"{stability}. {meaning}",
                $"{(severity.Length == 0 ? "" : Tr($"Gravedad según Microsoft: {severity}. "))}{(update.IsDownloaded ? Tr("Ya está descargada") : Tr("Aún no está descargada"))}. {restart}",
                .. update.Description.Length == 0 ? (string[])[] : [Clean(update.Description)],
            ]),
            kind,
            name,
            need,
            stability,
            update.IsDownloaded ? Tr("Descargada") : Tr("Sin descargar"));
    }

    private static List<InstalledRow> Describe(IReadOnlyList<InstalledUpdate> history)
    {
        var rows = new List<InstalledRow>();

        // De la más nueva a la más antigua: al llegar a un fallo ya se sabe si después se instaló.
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in history.OrderByDescending(item => item.Time))
        {
            var title = Clean(item.Title);
            var article = Article().Match(title) is { Success: true } match ? match.Groups[1].Value : "";

            // El artículo de las definiciones es siempre el mismo: cada una se distingue por su título.
            var key = article.Length > 0 && article != DefinitionsArticle ? article : title;
            var isBad = item.Result is Failed or Cancelled or InstalledWithErrors;
            var isFixed = isBad && !item.IsRemoval && done.Contains(key);
            var state = (item.Result, item.IsRemoval) switch
            {
                (Installed, false) => Tr("Instalada"),
                (Installed, true) => Tr("Desinstalada"),
                (InstalledWithErrors, _) => Tr("Terminó con errores"),
                (Failed, false) => Tr("Falló"),
                (Failed, true) => Tr("No se pudo desinstalar"),
                (Cancelled, _) => Tr("Cancelada"),
                _ => Tr("Sin terminar"),
            } + (isFixed ? Tr(", pero se instaló después") : "");
            if (item is { Result: Installed, IsRemoval: false })
            {
                done.Add(key);
            }

            var isRoutine = article == DefinitionsArticle || item.Service.Equals(Store, StringComparison.OrdinalIgnoreCase);
            var need = item.Need == UpdateNeed.Unknown && isRoutine ? UpdateNeed.Automatic : item.Need;
            rows.Add(new(
                title,
                article,
                string.Join(Environment.NewLine,
                [
                    title,
                    $"{state} · {item.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}",
                    .. item.IsRemoval ? (string[])[] : [Explain(need)],
                    .. isBad && item.Code != 0 ? (string[])[UpdateCodes.Describe(item.Code)] : [],
                    .. isBad && !isFixed && !item.IsRemoval ? (string[])[Tr("Si no vuelve a aparecer como pendiente, puede que otra más nueva la haya sustituido.")] : [],
                ]),
                item.Time,
                need,
                state,
                isBad && !isFixed,
                isRoutine));
        }

        return rows;
    }

    private static (string Summary, bool IsWarning) Summarize(UpdateSnapshot snapshot, List<PendingRow> pending)
    {
        var restart = snapshot.NeedsRestart == true ? Tr("Falta reiniciar el equipo para terminar una actualización. ") : "";
        var isOld = snapshot.LastSearch is { } last && snapshot.Time - last > OldSearch;
        var search = snapshot.LastSearch is not { } time ? Tr("No se sabe cuándo buscó Windows por última vez.")
            : Tr($"Es lo que Windows encontró en su última búsqueda, del {time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}.")
                + (isOld ? Tr($" Han pasado {(int)(snapshot.Time - time).TotalDays} días: ábrelo para buscar de nuevo.") : "");
        if (pending.Count == 0)
        {
            return (Tr($"{restart}No hay actualizaciones pendientes. {search}"), restart.Length > 0 || isOld);
        }

        var unstable = pending.Count(row => row.IsUnstable);
        var final = pending.Count - unstable;
        var parts = new List<string>();
        if (final > 0)
        {
            var security = pending.Count(row => row.Kind == UpdateKind.Security);
            parts.Add($"{final} {(final == 1 ? Tr("es una versión final") : Tr("son versiones finales"))}{(security == 0 ? "" : Tr($" ({security} de seguridad)"))}");
        }

        if (unstable > 0)
        {
            parts.Add($"{unstable} {(unstable == 1 ? Tr("es opcional o de prueba") : Tr("son opcionales o de prueba"))}");
        }

        var (mandatory, automatic) = (pending.Count(row => row.Need == UpdateNeed.Mandatory), pending.Count(row => row.Need == UpdateNeed.Automatic));
        var needs = Tr($"Obligatorias: {mandatory}. Se instalan solas: {automatic}. Opcionales: {pending.Count - mandatory - automatic}. ");
        return ($"{restart}{(pending.Count == 1 ? Tr("Hay 1 actualización pendiente") : Tr($"Hay {pending.Count} actualizaciones pendientes"))}: {string.Join(Tr(" y "), parts)}. {needs}{search}",
            restart.Length > 0 || isOld || pending.Exists(row => row.Kind == UpdateKind.Security));
    }

    private static string Clean(string text)
    {
        var line = LineFormatter.ToSingleLine(text).Trim();
        return line.Length > MaxText ? line[..MaxText] + "…" : line;
    }

    [GeneratedRegex(@"\bKB(\d{6,8})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Article();
}

/// <summary>Errores de Windows Update que explica la documentación de Microsoft. Lo que se propone solo mira.</summary>
public static class UpdateCodes
{
    public const string Source = "https://learn.microsoft.com/troubleshoot/windows-client/installing-updates-features-roles/common-windows-update-errors";

    private static readonly PerLanguage<Dictionary<uint, string>> MeaningsTable = new(() => new()
    {
        [0x80070005] = Tr("Acceso denegado: a Windows le faltan permisos en algún archivo o clave. La línea del error está en CBS.log, que puedes ver en Eventos con el canal CBS."),
        [0x80070020] = Tr("Otro programa tenía abierto un archivo que hacía falta, a menudo un antivirus."),
        [0x80070422] = Tr("El servicio de Windows Update está parado o desactivado."),
        [0x80070570] = Tr("Un archivo o carpeta está dañado y no se puede leer."),
        [0x80070BC9] = Tr("Falló y hay que reiniciar para deshacer los cambios."),
        [0x80072EFE] = Tr("Se agotó el tiempo de espera o se cortó la conexión. Puede ser un cortafuegos o un proxy que bloquea las descargas de Microsoft."),
        [0x80D02002] = Tr("Se agotó el tiempo de la descarga. Puede ser un cortafuegos o un proxy que bloquea las descargas de Microsoft."),
        [0x80073701] = Tr("Falta un componente de Windows, normalmente porque otra instalación se quedó a medias."),
        [0x800F0831] = Tr("El almacén de componentes de Windows está dañado."),
        [0x800F081F] = Tr("No se encontró un archivo que hacía falta: el almacén de componentes de Windows puede estar dañado."),
        [0x8024000B] = Tr("La operación se canceló."),
        [0x80240020] = Tr("No terminó porque no había ningún usuario con la sesión iniciada."),
        [0x80240022] = Tr("Fallaron todas las actualizaciones. Lo más común es que un antivirus bloquee alguna carpeta de Windows Update."),
        [0x80240034] = Tr("No se pudo descargar."),
        [0x80242014] = Tr("Falta terminar algo después de reiniciar."),
        [0x80244022] = Tr("El servidor de actualizaciones estaba saturado en ese momento."),
    });

    private static Dictionary<uint, string> Meanings => MeaningsTable.Value;

    public static string Describe(int code)
    {
        var text = Tr($"Código 0x{unchecked((uint)code):X8}");
        return Meanings.TryGetValue(unchecked((uint)code), out var meaning) ? $"{text}: {meaning}" : Tr($"{text}, sin explicación en este programa.");
    }
}
