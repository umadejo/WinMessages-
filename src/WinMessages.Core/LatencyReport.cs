using System.Globalization;

namespace WinMessages.Core;

/// <summary>Hasta dónde iba bien la red durante un tirón.</summary>
public enum LatencyPlace
{
    /// <summary>Ya fallaba el router.</summary>
    Local,

    /// <summary>El router iba bien e internet no.</summary>
    Outside,

    /// <summary>Solo fallaba el servidor del juego.</summary>
    Game,

    /// <summary>El router no contesta nunca: no se puede separar la red de casa de lo demás.</summary>
    Unknown,
}

/// <summary>Resumen de un equipo durante toda la medida.</summary>
public sealed record LatencyStat(LatencyRole Role, string Address, int Count, int Lost, double? Median, double? Max)
{
    /// <summary>No ha contestado ni una vez: no se puede sacar nada de él.</summary>
    public bool IsSilent => Count > 0 && Lost == Count;

    public string Name => LatencyReport.NameOf(Role);

    public string MedianText => Median is { } value ? LatencyReport.Milliseconds(value) : "";

    public string MaxText => Max is { } value ? LatencyReport.Milliseconds(value) : "";

    public string LostText => Count == 0 ? "" : IsSilent ? Tr("no contesta") : Lost == 0 ? "0" : $"{Lost} ({ResourceReport.Percent(100.0 * Lost / Count)})";

    public string Summary => Count == 0 || IsSilent ? $"{Name} ({Address}): {(IsSilent ? Tr("no contesta") : "")}"
        : Tr($"{Name} ({Address}): normal {MedianText}, máximo {MaxText}, sin respuesta {LostText}");
}

/// <summary>Un tirón: uno o varios segundos seguidos en los que internet o el juego tardan mucho más de lo normal o no contestan.</summary>
/// <param name="IsLoaded">Coincide con mucho tráfico de este equipo.</param>
public sealed record LatencyIncident(DateTime Start, DateTime End, LatencyPlace Place, double? Router, double? Internet, double? Game, int Lost, double Received, double Sent, bool IsLoaded, string Programs)
{
    public double Seconds => (End - Start).TotalSeconds + 1;

    public string TimeText => Start.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string DurationText => $"{Seconds:0} s";

    public string PlaceText => LatencyReport.Describe(Place) + (IsLoaded ? Tr(", con mucho tráfico") : "");

    /// <summary>Lo que más ha tardado, sin contar los que no han contestado.</summary>
    public double? Worst => Internet is null && Game is null ? null : Math.Max(Internet ?? 0, Game ?? 0);

    public string WorstText => (Worst, Lost) switch
    {
        (null, _) => Tr($"{Lost} sin respuesta"),
        ({ } value, 0) => LatencyReport.Milliseconds(value),
        ({ } value, _) => Tr($"{LatencyReport.Milliseconds(value)}, {Lost} sin respuesta"),
    };

    public string RouterText => Router is { } value ? LatencyReport.Milliseconds(value) : "";

    public string TrafficText => $"↓ {TrafficReport.Rate(Received)}  ↑ {TrafficReport.Rate(Sent)}";
}

/// <summary>Busca los tirones de una medida y dice hasta dónde llega el problema.</summary>
/// <param name="IsWarning">Hay algo que revisar en la conexión.</param>
public sealed record LatencyReport(string Verdict, bool IsWarning, IReadOnlyList<LatencyStat> Stats, IReadOnlyList<LatencyIncident> Incidents)
{
    /// <summary>Con menos segundos no se saca ninguna conclusión.</summary>
    public const int MinSamples = 60;

    // Un tirón es tardar bastante más de lo normal en esa conexión: 60 ms es normal en unas y malo en otras.
    private const double MinJump = 30;
    private const double Megabit = 1_000_000 / 8.0;
    private static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(3);

    public static string NameOf(LatencyRole role) => role switch
    {
        LatencyRole.Router => Tr("Tu router"),
        LatencyRole.Internet => "Internet",
        _ => Tr("Servidor del juego"),
    };

    public static string Describe(LatencyPlace place) => place switch
    {
        LatencyPlace.Local => Tr("Entre este PC y tu router"),
        LatencyPlace.Outside => Tr("Después de tu router"),
        LatencyPlace.Game => Tr("Solo el servidor del juego"),
        _ => Tr("Sin poder situarlo"),
    };

    public static string Milliseconds(double value) => value < 1 ? Tr("< 1 ms") : value.ToString("0", CultureInfo.InvariantCulture) + " ms";

    /// <param name="samples">Por orden.</param>
    /// <param name="slices">Uso por programas, por orden.</param>
    public static LatencyReport Create(IReadOnlyList<LatencyTarget> targets, IReadOnlyList<LatencySample> samples, IReadOnlyList<TrafficSlice> slices)
    {
        var stats = targets.OrderBy(target => target.Role).Select(target => Measure(target, samples)).ToList();
        var bad = stats.ToDictionary(stat => stat.Role, stat => FindBad(stat, samples));
        var incidents = FindIncidents(stats, bad, samples, slices);
        var (verdict, isWarning) = Conclude(stats, bad, samples, incidents);
        return new(verdict, isWarning, stats, incidents);
    }

    public static string ToText(string title, LatencyReport report) => string.Join(Environment.NewLine,
    [
        title,
        report.Verdict,
        "",
        Tr("Equipo\tNormal\tMáximo\tSin respuesta"),
        .. report.Stats.Select(stat => string.Join('\t', $"{stat.Name} ({stat.Address})", stat.MedianText, stat.MaxText, stat.LostText)),
        "",
        Tr("Hora\tDuración\tDónde\tRespuesta\tRouter\tTráfico\tProgramas entonces"),
        .. report.Incidents.Select(item => string.Join('\t', item.TimeText, item.DurationText, item.PlaceText, item.WorstText, item.RouterText, item.TrafficText, item.Programs)),
    ]);

    private static LatencyStat Measure(LatencyTarget target, IReadOnlyList<LatencySample> samples)
    {
        var times = samples.Select(sample => sample.Get(target.Role)).OfType<double>().Order().ToList();
        return new(target.Role, target.Target.Address, samples.Count, samples.Count - times.Count, times.Count == 0 ? null : times[times.Count / 2], times.Count == 0 ? null : times[^1]);
    }

    private static bool[] FindBad(LatencyStat stat, IReadOnlyList<LatencySample> samples)
    {
        var limit = stat.Median + Math.Max(MinJump, stat.Median.GetValueOrDefault() / 2);
        return stat.IsSilent ? new bool[samples.Count] : [.. samples.Select(sample => sample.Get(stat.Role) is not { } time || time > limit)];
    }

    private static List<LatencyIncident> FindIncidents(
        List<LatencyStat> stats, Dictionary<LatencyRole, bool[]> bad, IReadOnlyList<LatencySample> samples, IReadOnlyList<TrafficSlice> slices)
    {
        var none = new bool[samples.Count];
        var router = bad.GetValueOrDefault(LatencyRole.Router, none);
        var internet = bad.GetValueOrDefault(LatencyRole.Internet, none);
        var game = bad.GetValueOrDefault(LatencyRole.Game, none);
        var knowsRouter = stats.Any(stat => stat is { Role: LatencyRole.Router, IsSilent: false });
        var knowsInternet = stats.Any(stat => stat is { Role: LatencyRole.Internet, IsSilent: false });
        var answers = stats.Where(stat => stat.Role != LatencyRole.Router && !stat.IsSilent).Select(stat => stat.Role).ToList();
        var (maxReceived, maxSent) = samples.Count == 0 ? (0, 0) : (samples.Max(sample => sample.Received), samples.Max(sample => sample.Sent));

        var longest = slices.Count == 0 ? 0 : slices.Max(slice => slice.Seconds);

        var incidents = new List<LatencyIncident>();
        for (var first = 0; first < samples.Count; first++)
        {
            if (!internet[first] && !game[first])
            {
                continue;
            }

            var last = first;
            for (var next = first + 1; next < samples.Count && samples[next].Time - samples[last].Time <= MaxPause; next++)
            {
                last = internet[next] || game[next] ? next : last;
            }

            // Las respuestas no llegan a la vez: se mira también el segundo de antes y el de después.
            var around = Enumerable.Range(Math.Max(0, first - 1), Math.Min(samples.Count - 1, last + 1) - Math.Max(0, first - 1) + 1).ToList();
            var inside = samples.Skip(first).Take(last - first + 1).ToList();
            var place = !knowsRouter ? LatencyPlace.Unknown
                : around.Any(index => router[index]) ? LatencyPlace.Local
                : knowsInternet && !inside.Where((_, index) => internet[first + index]).Any() ? LatencyPlace.Game
                : LatencyPlace.Outside;
            if (place == LatencyPlace.Unknown && knowsInternet && !inside.Where((_, index) => internet[first + index]).Any())
            {
                // Si internet iba bien, tu red también, aunque el router no conteste.
                place = LatencyPlace.Game;
            }

            var (received, sent) = (around.Max(index => samples[index].Received), around.Max(index => samples[index].Sent));
            var isLoaded = (received >= 10 * Megabit && received >= 0.6 * maxReceived) || (sent >= 2 * Megabit && sent >= 0.6 * maxSent);
            incidents.Add(new(
                samples[first].Time, samples[last].Time, place,
                around.Max(index => samples[index].Router), inside.Max(sample => sample.Internet), inside.Max(sample => sample.Game),
                inside.Count(sample => answers.Any(role => sample.Get(role) is null)), received, sent, isLoaded,
                FindPrograms(samples[first].Time, samples[last].Time, slices, longest)));
            first = last;
        }

        return incidents;
    }

    /// <param name="longest">Segundos del tramo más largo: antes de eso no hay ninguno que llegue hasta aquí.</param>
    private static string FindPrograms(DateTime start, DateTime end, IReadOnlyList<TrafficSlice> slices, double longest)
    {
        // En una medida de horas hay miles de tramos y se busca una vez por tirón: se va directo al primero que puede servir.
        var from = start.AddSeconds(-longest - 1);
        var (low, high) = (0, slices.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = slices[middle].Start < from ? (middle + 1, high) : (low, middle);
        }

        // Las medidas por segundo llegan con uno o dos de retraso.
        var limit = end.AddSeconds(2);
        var found = new List<TrafficSlice>();
        for (var index = low; index < slices.Count && slices[index].Start <= limit; index++)
        {
            var slice = slices[index];
            if (slice.End >= start && (slice.Seconds < 10 || slice.Start <= end))
            {
                found.Add(slice);
            }
        }

        // Donde hay medidas por segundo, sobra la de ese minuto.
        if (found.Exists(slice => slice.Seconds < 10))
        {
            found.RemoveAll(slice => slice.Seconds >= 10);
        }

        return found.Count == 0 ? Tr("Windows aún no lo ha dado")
            : TrafficReport.Describe(TrafficSlice.Create(found[0].Start, found[^1].End, TrafficReport.Merge(found.SelectMany(slice => slice.Programs))), 3);
    }

    private static (string Verdict, bool IsWarning) Conclude(
        List<LatencyStat> stats, Dictionary<LatencyRole, bool[]> bad, IReadOnlyList<LatencySample> samples, List<LatencyIncident> incidents)
    {
        var notes = Note(stats, bad, samples);
        if (samples.Count < MinSamples)
        {
            return (Tr($"Midiendo. Hace falta al menos un minuto para sacar una conclusión.{notes}"), false);
        }

        var internet = stats.Find(stat => stat.Role == LatencyRole.Internet);
        if (internet is not { IsSilent: false })
        {
            return (Tr($"No se puede sacar una conclusión sobre internet: {internet?.Address ?? Tr("el equipo de internet")} no ha contestado ni una vez. "
                + $"O no hay conexión, o ese equipo no contesta a los pings: prueba con otro.{notes}"), true);
        }

        if (incidents.Count == 0)
        {
            return (Tr($"Tu conexión no parece la causa: ni tu router ni internet han fallado durante la medida. "
                + $"Si has notado tirones en ese tiempo, mira el servidor del juego o el propio PC (pestañas Recursos y Temperaturas).{notes}"), false);
        }

        var groups = incidents.GroupBy(item => item.Place).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Sum(item => item.Seconds)).ToList();
        var main = groups[0].ToList();
        var text = main[0].Place switch
        {
            LatencyPlace.Local => Tr("El problema parece estar en tu red: en la mayoría ya fallaba tu router. Si usas wifi, repite la medida con cable o más cerca del router."),
            LatencyPlace.Outside => Tr("Tu router iba bien y lo que hay después no: apunta a tu proveedor o a una conexión saturada."),
            LatencyPlace.Game => Tr("Tu conexión no parece la causa: tu router e internet iban bien y solo fallaba el servidor del juego, o el camino hasta él."),
            _ => Tr("Falla la conexión, pero tu router no contesta a estas pruebas y no se puede saber si es tu red o tu proveedor."),
        };
        var loaded = main.Count(item => item.IsLoaded);
        if (loaded * 2 >= main.Count && main[0].Place != LatencyPlace.Game)
        {
            text += Tr($" {loaded} de {main.Count} coinciden con mucho tráfico de este equipo: mira en la lista qué programa era y repite la medida sin él.");
        }
        else if (main[0].Place != LatencyPlace.Game)
        {
            text += Tr(" No coinciden con mucho tráfico de este equipo, aunque otro aparato de la casa también puede llenar la conexión.");
        }

        // Un tirón suelto en una medida larga le pasa a cualquier conexión.
        var isRare = incidents.Count < 3 && incidents.Sum(item => item.Seconds) < 0.01 * samples.Count;
        return (Tr($"{(incidents.Count == 1 ? Tr("1 tirón") : Tr($"{incidents.Count} tirones"))} en {Duration(samples)}. {(isRare ? Tr("Son muy pocos para culpar a la conexión. ") : "")}{text}{notes}"),
            !isRare && main[0].Place != LatencyPlace.Game);
    }

    private static string Note(List<LatencyStat> stats, Dictionary<LatencyRole, bool[]> bad, IReadOnlyList<LatencySample> samples)
    {
        var text = "";
        if (stats.Any(stat => stat is { Role: LatencyRole.Game, IsSilent: true }) && samples.Count >= 5)
        {
            text += Tr(" El servidor del juego no contesta a los pings, algo habitual: no se tiene en cuenta.");
        }

        if (stats.All(stat => stat.Role != LatencyRole.Router))
        {
            text += Tr(" No se ha encontrado tu router, así que no se puede separar tu red de lo demás.");
        }
        else if (bad.TryGetValue(LatencyRole.Internet, out var internet) && stats.Any(stat => stat is { Role: LatencyRole.Internet, IsSilent: false }))
        {
            var router = bad[LatencyRole.Router];
            var alone = Enumerable.Range(0, samples.Count).Count(index => router[index] && !Enumerable.Range(index - 1, 3).Any(near => near >= 0 && near < samples.Count && internet[near]));
            if (alone > 0)
            {
                text += Tr($" Tu router ha contestado tarde {alone} {(alone == 1 ? Tr("vez") : Tr("veces"))} sin que internet lo notara: no cuenta, porque muchos routers dejan estas respuestas para el final.");
            }
        }

        return text;
    }

    private static string Duration(IReadOnlyList<LatencySample> samples)
    {
        var time = samples[^1].Time - samples[0].Time + TimeSpan.FromSeconds(1);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{Math.Max(1, time.TotalMinutes):0} min";
    }
}
