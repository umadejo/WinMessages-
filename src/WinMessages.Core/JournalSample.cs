namespace WinMessages.Core;

/// <summary>Contadores del equipo en un momento, tal como los da Windows.</summary>
/// <param name="Time">En UTC, cuando se leyó la lista de procesos.</param>
/// <param name="DiskTime">Momento de los contadores de disco, en unidades de 100 ns.</param>
/// <param name="DiskRead">Bytes leídos de todos los discos desde que se encendió el equipo.</param>
/// <param name="Processes"><c>null</c> si Windows no da la lista.</param>
/// <param name="Temperatures"><c>null</c> si esta vez no se han preguntado.</param>
public sealed record JournalReading(
    DateTime Time, LoadReading Load, long DiskTime, long DiskRead, long DiskWritten, TrafficCounters Traffic,
    IReadOnlyList<PagingCounter>? Processes, IReadOnlyList<Temperature>? Temperatures)
{
    /// <summary>Páginas traídas del disco a la RAM y llevadas de la RAM al disco desde que se encendió el equipo. Vuelven a cero al llegar a 2^32.</summary>
    public (uint In, uint Out) Pages { get; init; }
}

/// <summary>Lo que ha pedido un programa al disco entre dos lecturas, en bytes.</summary>
/// <param name="PageReads">Veces que ha necesitado algo que no estaba en la RAM.</param>
public sealed record ProgramDisk(string Name, long Read, long Written, long PageReads);

/// <summary>Consumo del equipo entre dos lecturas seguidas. La memoria va en bytes; el disco y la red, en bytes por segundo.</summary>
/// <param name="Time">En UTC, al final del intervalo.</param>
/// <param name="Cores">Uso de cada núcleo, en tanto por ciento.</param>
/// <param name="PageReads">Veces por segundo que un programa ha leído del disco lo que no estaba en la RAM.</param>
public sealed record JournalSample(
    DateTime Time, double User, double System, IReadOnlyList<double> Cores, long MemoryUsed, long MemoryCache, long PageUsed,
    double DiskRead, double DiskWritten, double Received, double Sent, double PageReads,
    IReadOnlyList<ProcessUse> Programs, IReadOnlyList<Temperature>? Temperatures)
{
    /// <summary>Solo los programas que han pedido algo.</summary>
    public IReadOnlyList<ProgramDisk> Disk { get; init; } = [];

    /// <summary>Bytes por segundo traídos del disco a la RAM, porque hacían falta y no estaban.</summary>
    public double PagedIn { get; init; }

    /// <summary>Bytes por segundo llevados de la RAM al disco, para dejar sitio.</summary>
    public double PagedOut { get; init; }

    /// <summary>Red de cada programa en el último minuto que ha contado Windows, o <c>null</c> si no hay nada nuevo.</summary>
    public TrafficSlice? Network { get; init; }
}

/// <summary>Compara cada lectura con la anterior.</summary>
/// <param name="interval">Cada cuánto se lee.</param>
public sealed class JournalTracker(TimeSpan interval)
{
    private const int PageSize = 4096;
    private static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(200);

    private JournalReading? previous;

    /// <summary>Más separadas, el equipo ha estado apagado o suspendido: es un hueco, no una media.</summary>
    public static TimeSpan MaxGap(TimeSpan interval) => TimeSpan.FromSeconds(Math.Max(15, 5 * interval.TotalSeconds));

    /// <returns><c>null</c> si no hay con qué comparar.</returns>
    public JournalSample? Add(JournalReading next)
    {
        var before = previous;
        var gap = next.Time - (before?.Time ?? DateTime.MinValue);
        if (before is not null && gap >= TimeSpan.Zero && gap < MinGap)
        {
            return null;
        }

        previous = next;
        var loadGap = next.Load.Time - (before?.Load.Time ?? 0);
        if (before is null || gap < TimeSpan.Zero || gap > MaxGap(interval) || loadGap <= 0 || next.Load.Cores.Count == 0)
        {
            return null;
        }

        var (user, system, cores) = CompareCores(before.Load.Cores, next.Load.Cores, loadGap);
        var diskSeconds = (double)(next.DiskTime - before.DiskTime) / TimeSpan.TicksPerSecond;
        var netSeconds = (next.Traffic.Time - before.Traffic.Time).TotalSeconds;
        var (received, sent) = next.Traffic.Since(before.Traffic);
        var (programs, disk, pageReads) = ComparePrograms(before, next, gap);
        return new(
            next.Time, user, system, cores, next.Load.Memory.Used, next.Load.Memory.Cache, next.Load.Memory.PageUsed,
            Rate(next.DiskRead - before.DiskRead, diskSeconds), Rate(next.DiskWritten - before.DiskWritten, diskSeconds),
            Rate(received, netSeconds), Rate(sent, netSeconds), pageReads, programs, next.Temperatures)
        {
            Disk = disk,
            PagedIn = PageRate(before.Pages.In, next.Pages.In, gap),
            PagedOut = PageRate(before.Pages.Out, next.Pages.Out, gap),
        };
    }

    // El contador da la vuelta al llegar a 2^32. Una diferencia de más de la mitad no es una vuelta: ha empezado de cero.
    private static double PageRate(uint before, uint next, TimeSpan gap) =>
        unchecked(next - before) is var pages && pages <= int.MaxValue ? pages * (double)PageSize / gap.TotalSeconds : 0;

    private static (double User, double System, double[] Cores) CompareCores(IReadOnlyList<CoreCounter> before, IReadOnlyList<CoreCounter> next, long gap)
    {
        var old = new Dictionary<(int, int), CoreCounter>();
        foreach (var core in before)
        {
            old[(core.Group, core.Number)] = core;
        }

        var (users, systems) = (0.0, 0.0);
        var totals = new List<double>();
        foreach (var core in next.OrderBy(core => core.Group).ThenBy(core => core.Number))
        {
            var start = old.GetValueOrDefault((core.Group, core.Number), core);
            var system = Percent(core.System - start.System, gap);
            var user = Math.Min(Percent(core.User - start.User, gap), 100 - system);
            (users, systems) = (users + user, systems + system);
            totals.Add(user + system);
        }

        return (users / totals.Count, systems / totals.Count, [.. totals]);
    }

    private static (IReadOnlyList<ProcessUse> Programs, IReadOnlyList<ProgramDisk> Disk, double PageReads) ComparePrograms(JournalReading before, JournalReading next, TimeSpan gap)
    {
        if (before.Processes is null || next.Processes is null)
        {
            return ([], [], 0);
        }

        var old = new Dictionary<(int, long), PagingCounter>();
        foreach (var process in before.Processes)
        {
            old[(process.Id, process.Start)] = process;
        }

        var limit = before.Time.ToFileTimeUtc();
        var reads = 0L;
        var programs = new Dictionary<string, (long Cpu, long Memory, int Count)>(StringComparer.OrdinalIgnoreCase);
        var disk = new Dictionary<string, ProgramDisk>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in next.Processes)
        {
            // Uno nuevo cuenta desde que empezó. Uno que ya existía y no estaba en la lectura anterior no se puede medir.
            var start = old.GetValueOrDefault((process.Id, process.Start)) ?? (process.Start >= limit ? process with { Cpu = 0, DiskReads = 0, Read = 0, Written = 0 } : process);
            var use = new ProgramDisk(process.Name, Math.Max(0, process.Read - start.Read), Math.Max(0, process.Written - start.Written), unchecked(process.DiskReads - start.DiskReads));
            reads += use.PageReads;
            if (use.Read > 0 || use.Written > 0 || use.PageReads > 0)
            {
                disk[process.Name] = disk.TryGetValue(process.Name, out var other)
                    ? use with { Read = use.Read + other.Read, Written = use.Written + other.Written, PageReads = use.PageReads + other.PageReads }
                    : use;
            }

            var sum = programs.GetValueOrDefault(process.Name);
            programs[process.Name] = (sum.Cpu + Math.Max(0, process.Cpu - start.Cpu), sum.Memory + process.Memory, sum.Count + 1);
        }

        var available = gap.Ticks * next.Load.Cores.Count;
        return ([.. programs.Select(item => new ProcessUse(item.Key, Percent(item.Value.Cpu, available), item.Value.Memory, item.Value.Count))], [.. disk.Values], reads / gap.TotalSeconds);
    }

    private static double Percent(long used, long time) => Math.Clamp(100d * used / time, 0, 100);

    private static double Rate(double bytes, double seconds) => seconds <= 0 || bytes <= 0 ? 0 : bytes / seconds;
}
