using System.Globalization;

namespace WinMessages.Core;

/// <summary>Bytes que han pasado por los adaptadores desde que se encendieron.</summary>
/// <param name="Speed">Velocidad del adaptador más rápido, en bits por segundo, o 0 si no se sabe.</param>
public readonly record struct TrafficCounters(DateTime Time, long Received, long Sent, long Speed = 0)
{
    /// <summary>
    /// Lo de cada adaptador, por su identificador. Al volver uno que se había caído trae todo lo que lleva contado desde que se encendió:
    /// solo se comparan los que están en las dos lecturas.
    /// </summary>
    public IReadOnlyDictionary<string, (long Received, long Sent)>? Adapters { get; init; }

    /// <summary>Bytes desde la lectura anterior. Al desconectar un adaptador, el total baja: no es tráfico.</summary>
    public (double Received, double Sent) Since(TrafficCounters previous)
    {
        if (Adapters is null || previous.Adapters is not { } before)
        {
            return (Math.Max(0, Received - previous.Received), Math.Max(0, Sent - previous.Sent));
        }

        var (received, sent) = (0.0, 0.0);
        foreach (var (id, now) in Adapters)
        {
            if (before.TryGetValue(id, out var old))
            {
                (received, sent) = (received + Math.Max(0, now.Received - old.Received), sent + Math.Max(0, now.Sent - old.Sent));
            }
        }

        return (received, sent);
    }
}

/// <param name="Name">Nombre limpio, sin ruta.</param>
public sealed record ProgramTraffic(string Name, double Received, double Sent)
{
    public double Total => Received + Sent;
}

/// <summary>Tráfico entre dos momentos, en UTC.</summary>
/// <param name="Programs">Vacío si solo se conoce el total.</param>
public sealed record TrafficSlice(DateTime Start, DateTime End, double Received, double Sent, IReadOnlyList<ProgramTraffic> Programs)
{
    public double Seconds => Math.Max(0.001, (End - Start).TotalSeconds);

    public static TrafficSlice Create(DateTime start, DateTime end, IReadOnlyList<ProgramTraffic> programs) =>
        new(start, end, programs.Sum(item => item.Received), programs.Sum(item => item.Sent), programs);

    /// <returns><c>null</c> si no ha pasado tiempo entre las dos lecturas.</returns>
    public static TrafficSlice? Create(TrafficCounters previous, TrafficCounters next) =>
        next.Time > previous.Time && next.Since(previous) is var (received, sent) ? new(previous.Time, next.Time, received, sent, []) : null;
}

/// <summary>
/// Saca lo que ha usado cada programa en el último minuto, comparando el total que da Windows con el de la vez anterior.
/// Windows actualiza ese total una vez por minuto, no atribuye todo el tráfico y, cuando junta los minutos en bloques de una hora,
/// da saltos falsos de cientos de MB. Por eso se contrasta siempre con lo que ha pasado por el adaptador.
/// </summary>
public sealed class ProgramTracker
{
    // Las dos lecturas no son del mismo instante.
    private const double Tolerance = 1.2;
    private const double Margin = 2 << 20;

    private Dictionary<string, ProgramTraffic>? last;
    private TrafficCounters changed;

    /// <param name="totals">Lo gastado desde un principio que no cambia de una llamada a otra.</param>
    /// <returns>Lo gastado desde el cambio anterior, o <c>null</c> si Windows no ha actualizado el dato.</returns>
    public TrafficSlice? Add(TrafficCounters counters, IReadOnlyList<ProgramTraffic> totals)
    {
        var next = totals.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        if (last is null)
        {
            (last, changed) = (next, counters);
            return null;
        }

        if (counters.Time <= changed.Time || (next.Count == last.Count && next.Values.All(item => last.GetValueOrDefault(item.Name) == item)))
        {
            return null;
        }

        var whole = TrafficSlice.Create(changed, counters)!;
        List<ProgramTraffic> programs = [];
        foreach (var item in totals)
        {
            var before = last.GetValueOrDefault(item.Name);
            var use = new ProgramTraffic(item.Name, Math.Max(0, item.Received - (before?.Received ?? 0)), Math.Max(0, item.Sent - (before?.Sent ?? 0)));
            if (use.Total > 0)
            {
                programs.Add(use);
            }
        }

        (last, changed) = (next, counters);
        var (received, sent) = (programs.Sum(item => item.Received), programs.Sum(item => item.Sent));
        if (received > (whole.Received * Tolerance) + Margin || sent > (whole.Sent * Tolerance) + Margin)
        {
            // Más de lo que ha pasado por el adaptador: es un salto falso, y no se sabe de quién fue el tráfico.
            (programs, received, sent) = ([], 0, 0);
        }

        var rest = new ProgramTraffic(TrafficReport.Unattributed, Math.Max(0, whole.Received - received), Math.Max(0, whole.Sent - sent));
        return whole with { Programs = rest.Total > 0 ? [.. programs, rest] : programs };
    }
}

/// <summary>Programa en la lista de uso de la red.</summary>
/// <param name="Percent">Su parte de todo el tráfico de ese tiempo.</param>
/// <param name="Seconds">Para mostrar la velocidad media en ese tiempo, o <c>null</c> para mostrar la cantidad.</param>
public sealed record TrafficRow(string Name, double Received, double Sent, double Percent, double? Seconds = null)
{
    public double Total => Received + Sent;

    /// <summary>De 0 a 1, para la barra.</summary>
    public double Share => Percent / 100;

    public string PercentText => ResourceReport.Percent(Percent);

    public string ReceivedText => Describe(Received);

    public string SentText => Describe(Sent);

    public string TotalText => Describe(Total);

    private string Describe(double bytes) => Seconds is { } seconds ? TrafficReport.Rate(bytes / seconds) : TrafficReport.Size(bytes);
}

/// <summary>Textos y cálculos del uso de la red.</summary>
public static class TrafficReport
{
    public static string Unknown => Tr("(sin identificar)");

    /// <summary>Lo que ha pasado por el adaptador y Windows no asigna a ningún programa.</summary>
    public static string Unattributed => Tr("(resto: cabeceras y tráfico sin proceso)");

    private const string Windows = "System (Windows)";

    /// <summary>Nombre que no depende del idioma, y el mismo que tiene en la lista de procesos.</summary>
    internal static string ToStoredName(string name) => name == Unknown || name == Unattributed ? JournalFormat.Rest : name == Windows ? "System" : name;

    /// <summary>En megabits por segundo.</summary>
    public const int MaxSpeed = 100_000;

    private const int MaxName = 100;
    private const int PackageHash = 13;
    private static CultureInfo Culture => Languages.Current.Culture;

    /// <summary>
    /// Nombre corto del identificador que da Windows: la ruta de un programa, el nombre de un paquete de la Tienda o «System».
    /// Lo decide quien instala el programa: es texto no fiable.
    /// </summary>
    public static string NameOf(string? id)
    {
        var text = LineFormatter.ToSingleLine(id ?? "").Trim();
        var name = text[(text.LastIndexOf('\\') + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }
        else if (name.LastIndexOf('_') is > 0 and var cut && name.Length - cut - 1 == PackageHash)
        {
            name = name[..cut];
        }

        name = name.Trim();
        return name.Length == 0 ? Unknown
            : name.Equals("System", StringComparison.OrdinalIgnoreCase) ? Windows
            : name.Length > MaxName ? name[..MaxName]
            : name;
    }

    /// <summary>Junta los que tienen el mismo nombre.</summary>
    public static IReadOnlyList<ProgramTraffic> Merge(IEnumerable<ProgramTraffic> programs) =>
    [
        .. programs.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProgramTraffic(group.First().Name, group.Sum(item => item.Received), group.Sum(item => item.Sent))),
    ];

    /// <summary>Un programa por fila, con lo que ha gastado en todos los tramos.</summary>
    public static IReadOnlyList<TrafficRow> Create(IEnumerable<TrafficSlice> slices)
    {
        var programs = Merge(slices.SelectMany(slice => slice.Programs)).Where(item => item.Total > 0).OrderByDescending(item => item.Total).ToList();
        var total = programs.Sum(item => item.Total);
        return [.. programs.Select(item => new TrafficRow(item.Name, item.Received, item.Sent, 100 * item.Total / total))];
    }

    /// <summary>
    /// Uso en este momento: la velocidad media de los últimos segundos. Los que han usado la red hace poco siguen en la lista, a cero,
    /// para que las filas no aparezcan y desaparezcan.
    /// </summary>
    /// <param name="slices">Por orden.</param>
    public static IReadOnlyList<TrafficRow> CreateNow(IReadOnlyCollection<TrafficSlice> slices, TimeSpan average, TimeSpan recent)
    {
        if (slices.Count == 0)
        {
            return [];
        }

        var end = slices.Last().End;
        var near = slices.Where(slice => slice.End > end - recent).ToList();
        var last = near.Where(slice => slice.End > end - average).ToList();
        var seconds = last.Sum(slice => slice.Seconds);
        var now = Merge(last.SelectMany(slice => slice.Programs)).ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        var total = Math.Max(1, now.Values.Sum(item => item.Total));
        return
        [
            .. Merge(near.SelectMany(slice => slice.Programs)).Where(item => item.Total > 0)
                .Select(item => (Recent: item, Now: now.GetValueOrDefault(item.Name) ?? new(item.Name, 0, 0)))
                .OrderByDescending(item => item.Now.Total).ThenByDescending(item => item.Recent.Total)
                .Select(item => new TrafficRow(item.Recent.Name, item.Now.Received, item.Now.Sent, 100 * item.Now.Total / total, seconds)),
        ];
    }

    /// <summary>Velocidad de la conexión escrita por el usuario, en megabits por segundo.</summary>
    /// <returns><c>null</c> si está vacía o no es un número válido.</returns>
    public static int? ParseSpeed(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= MaxSpeed ? value : null;

    /// <summary>
    /// Divide un periodo en horas o grupos de horas en punto. Windows guarda lo pasado por horas: tramos más cortos serían inventados.
    /// </summary>
    /// <param name="end">En hora local.</param>
    /// <returns>En UTC. El último llega solo hasta <paramref name="end"/>.</returns>
    public static IReadOnlyList<(DateTime Start, DateTime End)> Split(DateTime end, int hours, int count)
    {
        var local = end.Date.AddHours(end.Hour / hours * hours);
        var parts = new List<(DateTime, DateTime)>();
        for (var index = count - 1; index >= 0; index--)
        {
            // En hora local, para que caigan en punto también con el cambio de hora.
            var (from, to) = (ToUtc(local.AddHours(-index * hours)), index == 0 ? end.ToUniversalTime() : ToUtc(local.AddHours((1 - index) * hours)));
            if (to > from)
            {
                parts.Add((from, to));
            }
        }

        return parts;

        static DateTime ToUtc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Local).ToUniversalTime();
    }

    /// <summary>Los que más han usado la red en un tramo, con su velocidad media.</summary>
    public static string Describe(TrafficSlice slice, int count)
    {
        // Menos de 0,1 Mb/s no se nota.
        var top = slice.Programs.Where(item => item.Total * 8 / slice.Seconds >= 100_000).OrderByDescending(item => item.Total).Take(count).ToList();
        return top.Count == 0 ? Tr("ninguno con tráfico apreciable") : string.Join(", ", top.Select(item => $"{item.Name} ({Rate(item.Total / slice.Seconds)})"));
    }

    /// <summary>Velocidad en las unidades con las que se contrata una conexión.</summary>
    public static string Rate(double bytesPerSecond)
    {
        var megabits = bytesPerSecond * 8 / 1_000_000;
        return megabits is > 0 and < 0.1 ? Tr("< 0,1 Mb/s") : megabits.ToString(megabits < 10 ? "0.0" : "0", Culture) + Tr(" Mb/s");
    }

    public static string Size(double bytes) => bytes switch
    {
        0 => "0",
        < 1 << 20 => Math.Max(1, bytes / (1 << 10)).ToString("0", Culture) + " KB",
        < 1 << 30 => (bytes / (1 << 20)).ToString("0", Culture) + " MB",
        _ => (bytes / (1 << 30)).ToString("0.0", Culture) + " GB",
    };

    /// <summary>Tope redondo para una escala que empieza en cero.</summary>
    public static double RoundUp(double value)
    {
        if (value <= 0)
        {
            return 1;
        }

        var power = Math.Pow(10, Math.Floor(Math.Log10(value)));
        return new[] { 1, 2, 5, 10 }.Select(step => step * power).First(limit => limit >= value * 0.9999);
    }

    public static string ToText(string title, IEnumerable<TrafficRow> rows) =>
        string.Join(Environment.NewLine,
            [title, Tr("Proceso\t% de la red en uso\tDescarga\tSubida\tTotal"), .. rows.Select(row => string.Join('\t', row.Name, row.PercentText, row.ReceivedText, row.SentText, row.TotalText))]);
}
