using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <summary>Contadores de paginación de un proceso.</summary>
/// <param name="Start">Cuándo empezó: con el número lo identifica, porque Windows reutiliza los números.</param>
/// <param name="DiskReads">Veces que ha necesitado algo que no estaba en la RAM y se ha leído del disco. Vuelve a cero al llegar a 2^32.</param>
/// <param name="Faults">Todas las veces que Windows ha tenido que buscarle una página, casi siempre sin salir de la RAM.</param>
/// <param name="Cpu">Tiempo de procesador acumulado, en unidades de 100 ns.</param>
/// <param name="Memory">Bytes de RAM que solo usa él, como en el Administrador de tareas.</param>
/// <param name="Commit">Bytes que ha pedido a Windows y son solo suyos, estén en la RAM o en el archivo de paginación.</param>
/// <param name="Read">Bytes que ha pedido leer desde que empezó. Cuenta archivos y también lo que recibe de otros programas, pero no la red.</param>
/// <param name="Written">Lo mismo con lo que ha pedido escribir.</param>
public sealed record PagingCounter(int Id, long Start, string Name, uint DiskReads, uint Faults, long Cpu = 0, long Memory = 0, long Commit = 0,
    long Read = 0, long Written = 0);

/// <summary>
/// Interpreta la lista de procesos de Windows. Microsoft no documenta el contador de lecturas del disco:
/// ante cualquier cosa rara, <see cref="InvalidDataException"/>, para no enseñar un número falso.
/// </summary>
public static class PagingParser
{
    private const int MemoryAt = 0x08;
    private const int DiskReadsAt = 0x10;
    private const int StartAt = 0x20;
    private const int UserTimeAt = 0x28;
    private const int SystemTimeAt = 0x30;
    private const int NameLengthAt = 0x38;

    /// <param name="address">Dónde estaba <paramref name="data"/> en la memoria: los nombres vienen como direcciones.</param>
    /// <param name="pointerSize">Lo que ocupa una dirección en el programa que ha pedido la lista: 8 bytes, o 4 en la versión de 32 bits.</param>
    public static IReadOnlyList<PagingCounter> Parse(ReadOnlySpan<byte> data, long address, int pointerSize = 8)
    {
        var (minSize, nameAt, idAt, faultsAt, commitAt, readAt, writtenAt) = pointerSize == 8 ? (0x100, 0x40, 0x50, 0x80, 0xC8, 0xE8, 0xF0) : (0xB8, 0x3C, 0x44, 0x60, 0x84, 0xA0, 0xA8);
        var counters = new List<PagingCounter>();
        var offset = 0;
        while (true)
        {
            if (offset < 0 || offset > data.Length - minSize)
            {
                throw new InvalidDataException(Tr("La lista de procesos está cortada."));
            }

            var item = data[offset..];
            var id = ReadPointer(item[idAt..], pointerSize);
            if (id is < 0 or > int.MaxValue)
            {
                throw new InvalidDataException(Tr("Hay un número de proceso imposible."));
            }

            // El 0 no es un programa: es el tiempo libre.
            if (id != 0)
            {
                counters.Add(new(
                    (int)id,
                    BinaryPrimitives.ReadInt64LittleEndian(item[StartAt..]),
                    ReadName(data, ReadPointer(item[nameAt..], pointerSize) - address, BinaryPrimitives.ReadUInt16LittleEndian(item[NameLengthAt..])),
                    BinaryPrimitives.ReadUInt32LittleEndian(item[DiskReadsAt..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(item[faultsAt..]),
                    ReadAmount(item[UserTimeAt..]) + ReadAmount(item[SystemTimeAt..]),
                    ReadAmount(item[MemoryAt..]),
                    Math.Max(0, ReadPointer(item[commitAt..], pointerSize)),
                    ReadAmount(item[readAt..]),
                    ReadAmount(item[writtenAt..])));
            }

            var next = BinaryPrimitives.ReadUInt32LittleEndian(item);
            if (next == 0)
            {
                return counters;
            }

            if (next < minSize || next > data.Length)
            {
                throw new InvalidDataException(Tr("La lista de procesos está dañada."));
            }

            offset += (int)next;
        }
    }

    /// <summary>
    /// Contrasta la lista con lo que se sabe seguro: el proceso propio está, con su hora de inicio,
    /// y nadie lee del disco más veces de las que le ha faltado una página.
    /// </summary>
    public static bool IsPlausible(IReadOnlyList<PagingCounter> counters, int ownId, long ownStart)
    {
        // El contador de todas vuelve a cero antes que el del disco en un proceso que lleva mucho tiempo abierto.
        var wrong = counters.Count(counter => counter.DiskReads > counter.Faults);
        return counters.SingleOrDefault(counter => counter.Id == ownId) is { } own && own.Start == ownStart && own.DiskReads <= own.Faults && wrong * 20 <= counters.Count;
    }

    /// <summary>Contrasta el procesador y la memoria del proceso propio con lo que él sabe por otra vía.</summary>
    /// <param name="before">Tiempo de procesador antes de pedir la lista, y <paramref name="after"/>, después.</param>
    public static bool IsPlausibleUse(PagingCounter own, TimeSpan before, TimeSpan after, long workingSet)
    {
        // Windows lo cuenta a saltos de 16 ms.
        var margin = TimeSpan.FromMilliseconds(50);
        var used = TimeSpan.FromTicks(own.Cpu);
        return used >= before - margin && used <= after + margin && own.Memory > 0 && own.Memory <= workingSet * 5 / 4;
    }

    private static long ReadPointer(ReadOnlySpan<byte> data, int size) =>
        size == 8 ? BinaryPrimitives.ReadInt64LittleEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);

    // Con este límite, la suma de miles de procesos no se desborda.
    private static long ReadAmount(ReadOnlySpan<byte> data) => Math.Clamp(BinaryPrimitives.ReadInt64LittleEndian(data), 0, 1L << 48);

    private static string ReadName(ReadOnlySpan<byte> data, long offset, int length)
    {
        if (length == 0)
        {
            return "";
        }

        if (offset < 0 || offset > data.Length - length || length % 2 != 0)
        {
            throw new InvalidDataException(Tr("El nombre de un proceso está fuera de la lista."));
        }

        var name = LineFormatter.ToSingleLine(Encoding.Unicode.GetString(data.Slice((int)offset, length)));
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

/// <summary>Lecturas del disco de un programa desde que se empezó a mirar. Cambia por dentro, para que la lista no pierda la elección.</summary>
public sealed class PagingTotal : INotifyPropertyChanged
{
    private long? value;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary><c>null</c> si todavía no se sabe, o Windows no lo da.</summary>
    public long? Value
    {
        get => value;
        internal set
        {
            if (this.value != value)
            {
                this.value = value;
                PropertyChanged?.Invoke(this, new(nameof(Value)));
                PropertyChanged?.Invoke(this, new(nameof(Text)));
            }
        }
    }

    public string Text => value is { } count ? count.ToString("N0", Languages.Current.Culture) : "—";
}

/// <param name="Rate">Lecturas del disco por segundo.</param>
public sealed record PagingRate(string Name, double Rate);

/// <summary>Junta los procesos de cada programa y compara cada lectura con la anterior.</summary>
public sealed class PagingTracker
{
    public const int Top = 5;

    private readonly Dictionary<string, PagingTotal> totals = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<PagingCounter>? previous;
    private long previousTime;

    /// <summary>Total de un programa, con el nombre que usa la lista. Es siempre el mismo objeto.</summary>
    public PagingTotal GetTotal(string name)
    {
        var key = ToKey(name);
        if (!totals.TryGetValue(key, out var total))
        {
            totals[key] = total = new() { Value = previous is null ? null : 0 };
        }

        return total;
    }

    /// <param name="time">En UTC, en el formato de fecha de los archivos de Windows.</param>
    /// <returns>Los que más leen, o <c>null</c> si todavía no hay con qué comparar.</returns>
    public IReadOnlyList<PagingRate>? Add(long time, IReadOnlyList<PagingCounter> next)
    {
        var gap = time - previousTime;
        if (previous is not null && gap >= 0 && gap < LoadTracker.MinGap.Ticks)
        {
            return null;
        }

        var (before, beforeTime) = (previous, previousTime);
        (previous, previousTime) = (next, time);
        if (before is null || gap < 0)
        {
            foreach (var total in totals.Values)
            {
                total.Value ??= 0;
            }

            return null;
        }

        var old = new Dictionary<(int, long), uint>();
        foreach (var counter in before)
        {
            old[(counter.Id, counter.Start)] = counter.DiskReads;
        }

        var rates = new List<PagingRate>();
        foreach (var program in next.GroupBy(counter => counter.Name, StringComparer.OrdinalIgnoreCase))
        {
            // Uno nuevo cuenta desde que empezó. Uno que ya existía y no estaba en la lectura anterior no se puede medir.
            var reads = program.Sum(counter =>
                old.TryGetValue((counter.Id, counter.Start), out var start) ? unchecked(counter.DiskReads - start)
                : counter.Start >= beforeTime ? (long)counter.DiskReads
                : 0);
            if (reads > 0)
            {
                var total = GetTotal(program.Key);
                total.Value = (total.Value ?? 0) + reads;
                rates.Add(new(program.Key, (double)reads / gap * TimeSpan.TicksPerSecond));
            }
        }

        return gap > LoadTracker.MaxGap.Ticks ? null : [.. rates.OrderByDescending(rate => rate.Rate).Take(Top)];
    }

    // Los contadores de rendimiento, de donde sale la lista, cambian estos signos en los nombres.
    private static string ToKey(string name) => name.Replace('(', '[').Replace(')', ']').Replace('#', '_').Replace('/', '_').Replace('\\', '_');
}

/// <summary>Textos y barras de la paginación por programa.</summary>
public static class PagingReport
{
    private static readonly double[] Scales = [20, 100, 200, 1_000, 2_000, 10_000, 20_000, 100_000];

    /// <summary>Hasta dónde llega la barra. Con el mayor como tope, una sola lectura la llenaría entera.</summary>
    public static double GetScale(IReadOnlyList<PagingRate> rates)
    {
        var most = rates.Select(rate => rate.Rate).DefaultIfEmpty().Max();
        return Scales.FirstOrDefault(scale => scale >= most) is > 0 and var found ? found : most;
    }

    public static IReadOnlyList<LoadBar> ToBars(IReadOnlyList<PagingRate> rates)
    {
        var scale = GetScale(rates);
        return [.. rates.Select(rate => new LoadBar(rate.Name, Tr($"{Format(rate.Rate)} por segundo"), rate.Rate / scale, 0, null))];
    }

    /// <summary>
    /// Nadie lee ahora. Si hay algo en el archivo de paginación, se explica: con las dos cifras a la vista, parecía una contradicción.
    /// </summary>
    /// <param name="stored">Bytes guardados en el archivo de paginación.</param>
    public static string DescribeQuiet(long stored) => Tr("Ningún programa está leyendo del disco ahora.")
        + (stored <= 0 ? "" : Tr($"\nLos {ResourceReport.Size(stored)} paginados están guardados en el disco, pero nadie los está pidiendo: mientras siga así, no frenan el equipo."));

    public static string Format(double rate) => rate.ToString(rate < 10 ? "0.#" : "N0", Languages.Current.Culture);
}
