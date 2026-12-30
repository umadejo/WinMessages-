namespace WinMessages.Core;

/// <param name="Time">En UTC.</param>
/// <param name="Disk">Bytes leídos y escritos por todos los discos desde que se encendió el equipo, o <c>null</c> si Windows no lo da.</param>
/// <param name="Programs"><c>null</c> si Windows no los da.</param>
public sealed record DiskReading(DateTime Time, (long Read, long Written)? Disk, IReadOnlyList<PagingCounter>? Programs);

/// <summary>Programa en la lista de quién escribe.</summary>
/// <param name="Read">Bytes por segundo, como <paramref name="Written"/>.</param>
/// <param name="Percent">Su parte de lo que piden escribir todos los programas, no de lo que escribe el disco.</param>
/// <param name="TotalRead">Bytes desde que se empezó a mirar, como <paramref name="TotalWritten"/>.</param>
public sealed record DiskProgramRow(string Name, double Read, double Written, double Percent, double TotalRead, double TotalWritten)
{
    /// <summary>De 0 a 1, para la barra.</summary>
    public double Share => Percent / 100;

    public string PercentText => ResourceReport.Percent(Percent);

    public string ReadText => DiskActivityReport.Rate(Read);

    public string WrittenText => DiskActivityReport.Rate(Written);

    public string TotalReadText => TrafficReport.Size(TotalRead);

    public string TotalWrittenText => TrafficReport.Size(TotalWritten);
}

/// <summary>
/// Compara cada lectura con la anterior. Cada tramo es un <see cref="TrafficSlice"/>: lo recibido es lo leído y lo enviado, lo escrito.
/// Los programas pueden sumar más que el disco: Windows cuenta lo que piden, también lo que se pasan entre ellos.
/// </summary>
public sealed class DiskActivityTracker
{
    private Dictionary<string, ProgramTraffic> totals = new(StringComparer.OrdinalIgnoreCase);
    private DiskReading? previous;

    /// <summary>Lo que ha pedido cada programa desde que se empezó a mirar.</summary>
    public IReadOnlyDictionary<string, ProgramTraffic> Totals => totals;

    /// <returns><c>null</c> si no hay con qué comparar, o si ha pasado tanto tiempo que la media no diría nada.</returns>
    public TrafficSlice? Add(DiskReading next)
    {
        var before = previous;
        if (before is not null && next.Time >= before.Time && next.Time - before.Time < LoadTracker.MinGap)
        {
            return null;
        }

        previous = next;
        if (before is null || next.Time < before.Time)
        {
            return null;
        }

        var programs = Compare(before, next);
        foreach (var program in programs)
        {
            var total = totals.GetValueOrDefault(program.Name);
            totals[program.Name] = new(program.Name, (total?.Received ?? 0) + program.Received, (total?.Sent ?? 0) + program.Sent);
        }

        // Al quitar un disco, el total baja: no es que se haya leído ni escrito.
        var (read, written) = before.Disk is { } old && next.Disk is { } now ? (Math.Max(0, now.Read - old.Read), Math.Max(0, now.Written - old.Written)) : (0, 0);
        return next.Time - before.Time > LoadTracker.MaxGap ? null : new(before.Time, next.Time, read, written, programs);
    }

    /// <summary>Pone los totales a cero.</summary>
    public void Forget() => totals = new(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<ProgramTraffic> Compare(DiskReading before, DiskReading next)
    {
        if (before.Programs is null || next.Programs is null)
        {
            return [];
        }

        var old = new Dictionary<(int, long), PagingCounter>();
        foreach (var counter in before.Programs)
        {
            old[(counter.Id, counter.Start)] = counter;
        }

        var limit = before.Time.ToFileTimeUtc();
        List<ProgramTraffic> uses = [];
        foreach (var counter in next.Programs)
        {
            // Uno nuevo cuenta desde que empezó. Uno que ya existía y no estaba en la lectura anterior no se puede medir.
            if (!old.TryGetValue((counter.Id, counter.Start), out var start) && counter.Start < limit)
            {
                continue;
            }

            var use = new ProgramTraffic(TrafficReport.NameOf(counter.Name), Math.Max(0, counter.Read - (start?.Read ?? 0)), Math.Max(0, counter.Written - (start?.Written ?? 0)));
            if (use.Total > 0)
            {
                uses.Add(use);
            }
        }

        return TrafficReport.Merge(uses);
    }
}

/// <summary>Textos y cálculos de quién escribe en el disco.</summary>
public static class DiskActivityReport
{
    /// <summary>Lo que piden los programas ahora: la media de los últimos segundos. Los que han pedido algo antes siguen en la lista.</summary>
    /// <param name="slices">Por orden.</param>
    public static IReadOnlyList<DiskProgramRow> CreateNow(IReadOnlyCollection<TrafficSlice> slices, IReadOnlyDictionary<string, ProgramTraffic> totals, TimeSpan average)
    {
        var last = slices.Count == 0 ? [] : slices.Where(slice => slice.End > slices.Last().End - average).ToList();
        var now = TrafficReport.Merge(last.SelectMany(slice => slice.Programs)).ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return Create(totals.Values.Select(total => now.GetValueOrDefault(total.Name) ?? new(total.Name, 0, 0)), last.Sum(slice => slice.Seconds), totals);
    }

    /// <summary>Lo que pedía cada uno en un tramo.</summary>
    public static IReadOnlyList<DiskProgramRow> CreateAt(TrafficSlice slice, IReadOnlyDictionary<string, ProgramTraffic> totals) => Create(slice.Programs, slice.Seconds, totals);

    public static string Rate(double bytesPerSecond) => bytesPerSecond <= 0 ? "0" : TrafficReport.Size(bytesPerSecond) + "/s";

    public static string ToText(string title, string note, IEnumerable<DiskProgramRow> rows) => string.Join(
        Environment.NewLine,
        [title, Tr("Programa\tPide escribir\t% de lo que se pide escribir\tTotal que ha pedido escribir\tPide leer\tTotal que ha pedido leer"),
            .. rows.Select(row => string.Join('\t', row.Name, row.WrittenText, row.PercentText, row.TotalWrittenText, row.ReadText, row.TotalReadText)), "", note]);

    private static IReadOnlyList<DiskProgramRow> Create(IEnumerable<ProgramTraffic> uses, double seconds, IReadOnlyDictionary<string, ProgramTraffic> totals)
    {
        var programs = uses.ToList();
        var written = Math.Max(1, programs.Sum(item => item.Sent));
        var length = Math.Max(0.001, seconds);
        return
        [
            .. programs.Select(item => (Use: item, Total: totals.GetValueOrDefault(item.Name) ?? new(item.Name, 0, 0)))
                .OrderByDescending(item => item.Use.Sent).ThenByDescending(item => item.Total.Sent).ThenByDescending(item => item.Total.Received)
                .Select(item => new DiskProgramRow(item.Use.Name, item.Use.Received / length, item.Use.Sent / length, 100 * item.Use.Sent / written, item.Total.Received, item.Total.Sent)),
        ];
    }
}
