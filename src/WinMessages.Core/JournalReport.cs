namespace WinMessages.Core;

/// <summary>Gráficas de un registro que se pueden elegir.</summary>
public enum JournalChartKind
{
    Cpu,
    Cores,
    Memory,
    Paging,
    Disk,
    Network,
    Temperatures,
}

/// <summary>Textos de los registros detallados.</summary>
public static class JournalReport
{
    public static string NameOf(JournalChartKind kind) => kind switch
    {
        JournalChartKind.Cpu => Tr("Procesador (CPU)"),
        JournalChartKind.Cores => Tr("Núcleos"),
        JournalChartKind.Memory => Tr("Memoria RAM"),
        JournalChartKind.Paging => Tr("Paginación"),
        JournalChartKind.Disk => Tr("Disco"),
        JournalChartKind.Network => Tr("Red"),
        _ => Tr("Temperaturas"),
    };

    /// <param name="core">Desde 0, aunque se enseña desde 1.</param>
    public static string CoreName(int core) => Tr($"Núcleo {core + 1}");

    /// <summary>Velocidad de un disco.</summary>
    public static string DiskRate(double bytesPerSecond) => TrafficReport.Size(bytesPerSecond) + "/s";

    /// <param name="day">En hora local.</param>
    public static string Day(DateTime day) => day.ToString("ddd d MMM yyyy", Languages.Current.Culture);

    /// <param name="start">En UTC, como <paramref name="end"/>.</param>
    public static string Range(DateTime start, DateTime end) => Tr($"de {start.ToLocalTime():HH:mm:ss} a {end.ToLocalTime():HH:mm:ss}");

    public static string Duration(TimeSpan time) =>
        time.TotalHours >= 1 ? Tr($"{(int)time.TotalHours} h {time.Minutes} min") : time.TotalMinutes >= 1 ? Tr($"{(int)time.TotalMinutes} min {time.Seconds} s") : $"{time.TotalSeconds:0} s";

    /// <summary>Qué equipo es y cómo se anotó: el fichero puede venir de otro.</summary>
    public static string Describe(JournalDay day) => Tr(
        $"{(day.Header.Computer.Length == 0 ? "?" : day.Header.Computer)} · {day.Header.Cores} núcleos · {ResourceReport.Size(day.Header.TotalMemory)} de RAM · una muestra cada {day.Header.Interval.TotalSeconds:0} s · {day.Times.Count.ToString("N0", Languages.Current.Culture)} muestras");

    /// <summary>Todo lo que se anotó en un momento, menos los programas.</summary>
    /// <param name="first">Lo que va primero, por si no cabe todo.</param>
    public static string Describe(JournalDay day, int index, JournalChartKind? first = null)
    {
        var (user, system) = (day.Get(JournalMetric.User, index), day.Get(JournalMetric.System, index));
        List<(JournalChartKind Kind, string Text)> parts =
        [
            (JournalChartKind.Cpu, Tr($"CPU {ResourceReport.Percent(user + system)} (usuario {ResourceReport.Percent(user)}, sistema {ResourceReport.Percent(system)})")),
            (JournalChartKind.Memory, Tr($"RAM {ResourceReport.Size(day.Get(JournalMetric.MemoryUsed, index))}")),
            (JournalChartKind.Disk, Tr($"disco: lee {DiskRate(day.Get(JournalMetric.DiskRead, index))}, escribe {DiskRate(day.Get(JournalMetric.DiskWritten, index))}")),
            .. day.Get(JournalMetric.PagedIn, index) is var pagedIn && float.IsNaN(pagedIn) ? ((JournalChartKind, string)[])[]
                : [(JournalChartKind.Paging, Tr($"paginación: lee {DiskRate(pagedIn)}, escribe {DiskRate(day.Get(JournalMetric.PagedOut, index))}"))],
            (JournalChartKind.Network, Tr($"red: baja {TrafficReport.Rate(day.Get(JournalMetric.Received, index))}, sube {TrafficReport.Rate(day.Get(JournalMetric.Sent, index))}")),
        ];
        return string.Join(" · ", parts.OrderByDescending(part => part.Kind == first).Select(part => part.Text));
    }

    /// <summary>Un tramo, para copiar: el resumen, cada medida con su media y su máximo, y los programas.</summary>
    /// <param name="programs">Lo que da <see cref="JournalRows.ToText"/>.</param>
    public static string ToText(JournalDay day, DateTime start, DateTime end, string programs)
    {
        var lines = new List<string> { Describe(day), $"{Day(start.ToLocalTime())}, {Range(start, end)}", "", Tr("Medida\tMedia\tMáximo") };
        void Add(string name, IReadOnlyList<IReadOnlyList<JournalPoint>> parts, Func<double, string> format)
        {
            var points = parts.SelectMany(part => part).ToList();
            if (points.Count > 0)
            {
                lines.Add($"{name}\t{format(points.Average(point => point.Average))}\t{format(points.Max(point => point.Max))}");
            }
        }

        const int Points = 1000;
        IReadOnlyList<IReadOnlyList<JournalPoint>> Get(JournalMetric metric) => day.Reduce(metric, start, end, Points);
        Add(Tr("Procesador (CPU)"), day.ReduceCpu(start, end, Points), ResourceReport.Percent);
        Add(Tr("Procesador (CPU): usuario"), Get(JournalMetric.User), ResourceReport.Percent);
        Add(Tr("Procesador (CPU): sistema"), Get(JournalMetric.System), ResourceReport.Percent);
        for (var core = 0; core < day.Cores; core++)
        {
            Add(CoreName(core), day.ReduceCore(core, start, end, Points), ResourceReport.Percent);
        }

        Add(Tr("Memoria RAM en uso"), Get(JournalMetric.MemoryUsed), ResourceReport.Size);
        Add(Tr("Memoria RAM usada como caché"), Get(JournalMetric.MemoryCache), ResourceReport.Size);
        Add(Tr("Memoria paginada en disco"), Get(JournalMetric.PageUsed), ResourceReport.Size);
        Add(Tr("Paginación: leído del disco a la RAM"), Get(JournalMetric.PagedIn), DiskRate);
        Add(Tr("Paginación: escrito de la RAM al disco"), Get(JournalMetric.PagedOut), DiskRate);
        Add(Tr("Disco: lectura"), Get(JournalMetric.DiskRead), DiskRate);
        Add(Tr("Disco: escritura"), Get(JournalMetric.DiskWritten), DiskRate);
        Add(Tr("Red: descarga"), Get(JournalMetric.Received), TrafficReport.Rate);
        Add(Tr("Red: subida"), Get(JournalMetric.Sent), TrafficReport.Rate);
        foreach (var sensor in day.Sensors)
        {
            Add(Tr($"Temperatura: {sensor}"), day.ReduceTemperature(sensor, start, end, Points), TemperatureReport.Degrees);
        }

        return string.Join(Environment.NewLine, [.. lines, "", programs]);
    }
}
