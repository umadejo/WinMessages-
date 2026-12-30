using System.Buffers.Text;
using System.Text;

namespace WinMessages.Core;

/// <summary>Lo que se puede dibujar de un registro. La memoria va en bytes; el disco y la red, en bytes por segundo.</summary>
public enum JournalMetric
{
    User,
    System,
    MemoryUsed,
    MemoryCache,
    PageUsed,
    DiskRead,
    DiskWritten,
    Received,
    Sent,
    PageReads,

    /// <summary>Del disco a la RAM, en bytes por segundo. <c>NaN</c> en los registros de versiones que no lo anotaban.</summary>
    PagedIn,

    /// <summary>De la RAM al disco.</summary>
    PagedOut,
}

/// <summary>Lo que ha hecho un programa en un rato. La memoria y las cantidades van en bytes; los máximos, en bytes por segundo.</summary>
/// <param name="IsOpen">Consta entre los programas abiertos. Los que Windows solo conoce por su red no traen procesador ni memoria.</param>
public sealed record JournalProgram(string Name, bool IsOpen)
{
    /// <summary>Repartida entre todas las muestras.</summary>
    public double Cpu { get; init; }

    public double MaxCpu { get; init; }

    /// <summary>En UTC, como los demás momentos: el de su máximo, o <c>null</c> si no ha hecho nada.</summary>
    public DateTime? CpuTime { get; init; }

    /// <summary>Media de las muestras en las que estaba abierto.</summary>
    public double Memory { get; init; }

    public double MaxMemory { get; init; }

    public DateTime? MemoryTime { get; init; }

    /// <summary>Lo que ha crecido entre la primera vez que se le ve y la última.</summary>
    public double MemoryChange { get; init; }

    public double Read { get; init; }

    public double Written { get; init; }

    public double MaxRead { get; init; }

    public double MaxWritten { get; init; }

    /// <summary>Leyendo y escribiendo a la vez.</summary>
    public DateTime? DiskTime { get; init; }

    public DateTime? ReadTime { get; init; }

    public DateTime? WriteTime { get; init; }

    /// <summary>Veces que ha necesitado algo que no estaba en la RAM.</summary>
    public long PageReads { get; init; }

    public double MaxPageReads { get; init; }

    public DateTime? PageTime { get; init; }

    public double Received { get; init; }

    public double Sent { get; init; }

    public double MaxReceived { get; init; }

    public double MaxSent { get; init; }

    public DateTime? NetworkTime { get; init; }
}

/// <summary>Media y máximo de un rato, que ocupa un píxel de la gráfica.</summary>
public readonly record struct JournalPoint(DateTime Time, double Average, double Max);

/// <summary>Un día de registro ya leído. Ocupa pocos bytes por muestra, porque un día trae 86.400.</summary>
public sealed class JournalDay
{
    private readonly DateTime[] times;
    private readonly float[][] metrics;
    private readonly byte[][] cores;
    private readonly Dictionary<string, float[]> sensors;
    private readonly Dictionary<string, Entry> programs;
    private readonly (DateTime Start, DateTime End)[] minutes;

    private JournalDay(
        JournalHeader header, DateTime[] times, float[][] metrics, byte[][] cores, Dictionary<string, float[]> sensors, Dictionary<string, Entry> programs, (DateTime Start, DateTime End)[] minutes)
    {
        (Header, this.times, this.metrics, this.cores, this.sensors, this.programs, this.minutes) = (header, times, metrics, cores, sensors, programs, minutes);
        MaxGap = JournalTracker.MaxGap(header.Interval);
        HasDetails = Array.Exists(metrics[(int)JournalMetric.PagedIn], value => !float.IsNaN(value));
    }

    private readonly record struct Change(int Index, short Cpu, int Memory);

    // Lo pedido al disco en una muestra, en KB. Lo que no está es cero.
    private readonly record struct DiskUse(int Index, uint Read, uint Written, uint PageReads);

    // Lo pasado por la red en uno de los minutos, en KB.
    private readonly record struct NetworkUse(int Minute, uint Received, uint Sent);

    private sealed record Entry(Change[] Changes, DiskUse[] Disk, NetworkUse[] Network);

    public JournalHeader Header { get; }

    /// <summary>Con más separación entre dos muestras, la línea se corta.</summary>
    public TimeSpan MaxGap { get; }

    /// <summary>Se anotó qué pedía al disco cada programa, al menos en parte del día.</summary>
    public bool HasDetails { get; }

    /// <summary>Se anotó la red de cada programa. Windows solo la da por minutos.</summary>
    public bool HasNetwork => minutes.Length > 0;

    /// <summary>En UTC y en orden.</summary>
    public IReadOnlyList<DateTime> Times => times;

    public int Cores => cores.Length;

    public IReadOnlyCollection<string> Sensors => sensors.Keys;

    public IReadOnlyCollection<string> Programs => programs.Keys;

    public float Get(JournalMetric metric, int index) => metrics[(int)metric][index];

    public byte GetCore(int core, int index) => cores[core][index];

    /// <summary>Temperatura en ese momento, o <c>NaN</c>.</summary>
    public float GetTemperature(string sensor, int index) => sensors[sensor][index];

    /// <summary>Muestras de un rato: la primera y la que va después de la última.</summary>
    public (int From, int To) Find(DateTime start, DateTime end) => (LowerBound(start), LowerBound(end.AddTicks(1)));

    /// <summary>La muestra más cercana, o -1 si no hay ninguna.</summary>
    public int FindNearest(DateTime time)
    {
        var next = LowerBound(time);
        return next == times.Length ? next - 1 : next > 0 && time - times[next - 1] <= times[next] - time ? next - 1 : next;
    }

    public IReadOnlyList<IReadOnlyList<JournalPoint>> Reduce(JournalMetric metric, DateTime start, DateTime end, int points) => Reduce(index => metrics[(int)metric][index], start, end, points);

    /// <summary>Usuario y sistema juntos.</summary>
    public IReadOnlyList<IReadOnlyList<JournalPoint>> ReduceCpu(DateTime start, DateTime end, int points) => Reduce(index => metrics[0][index] + metrics[1][index], start, end, points);

    /// <summary>Un núcleo, de 0 a 100.</summary>
    public IReadOnlyList<IReadOnlyList<JournalPoint>> ReduceCore(int core, DateTime start, DateTime end, int points)
    {
        var values = cores[core];
        return Reduce(index => values[index], start, end, points);
    }

    public IReadOnlyList<IReadOnlyList<JournalPoint>> ReduceTemperature(string sensor, DateTime start, DateTime end, int points) => Reduce(index => sensors[sensor][index], start, end, points);

    /// <summary>Un programa: CPU en tanto por ciento de todo el equipo, y memoria en bytes. La línea se corta mientras está cerrado.</summary>
    public (IReadOnlyList<IReadOnlyList<JournalPoint>> Cpu, IReadOnlyList<IReadOnlyList<JournalPoint>> Memory) ReduceProgram(string name, DateTime start, DateTime end, int points)
    {
        if (!programs.TryGetValue(name, out var program))
        {
            return ([], []);
        }

        var (from, to) = FindWithEdges(start, end);
        var (cpu, memory) = (new float[Math.Max(0, to - from)], new float[Math.Max(0, to - from)]);
        foreach (var (first, last, change) in Walk(program.Changes, from, to))
        {
            cpu.AsSpan(first - from, last - first).Fill(change.Memory < 0 ? float.NaN : change.Cpu / 10f);
            memory.AsSpan(first - from, last - first).Fill(change.Memory < 0 ? float.NaN : change.Memory * (float)JournalWriter.Megabyte);
        }

        return (Reduce(index => cpu[index - from], start, end, points), Reduce(index => memory[index - from], start, end, points));
    }

    /// <summary>Lo que pide un programa al disco, por segundo. La línea se corta donde no se anotaba.</summary>
    public (IReadOnlyList<IReadOnlyList<JournalPoint>> Read, IReadOnlyList<IReadOnlyList<JournalPoint>> Written, IReadOnlyList<IReadOnlyList<JournalPoint>> PageReads) ReduceDisk(
        string name, DateTime start, DateTime end, int points)
    {
        if (!programs.TryGetValue(name, out var program))
        {
            return ([], [], []);
        }

        var (from, to) = FindWithEdges(start, end);
        var length = Math.Max(0, to - from);
        var (read, written, reads) = (new float[length], new float[length], new float[length]);
        for (var index = from; index < to; index++)
        {
            if (float.IsNaN(metrics[(int)JournalMetric.PagedIn][index]))
            {
                (read[index - from], written[index - from], reads[index - from]) = (float.NaN, float.NaN, float.NaN);
            }
        }

        for (var item = LowerBound(program.Disk, from); item < program.Disk.Length && program.Disk[item].Index < to; item++)
        {
            var use = program.Disk[item];
            var seconds = SecondsOf(use.Index);
            read[use.Index - from] = (float)(use.Read * JournalWriter.Kilobyte / seconds);
            written[use.Index - from] = (float)(use.Written * JournalWriter.Kilobyte / seconds);
            reads[use.Index - from] = (float)(use.PageReads / seconds);
        }

        return (Reduce(index => read[index - from], start, end, points), Reduce(index => written[index - from], start, end, points), Reduce(index => reads[index - from], start, end, points));
    }

    /// <summary>Red de un programa, en bytes por segundo: la media de cada minuto. La línea se corta donde no se anotaba.</summary>
    public (IReadOnlyList<IReadOnlyList<JournalPoint>> Received, IReadOnlyList<IReadOnlyList<JournalPoint>> Sent) ReduceNetwork(string name, DateTime start, DateTime end, int points)
    {
        if (!programs.TryGetValue(name, out var program))
        {
            return ([], []);
        }

        var (from, to) = FindWithEdges(start, end);
        var (received, sent) = (new float[Math.Max(0, to - from)], new float[Math.Max(0, to - from)]);
        Array.Fill(received, float.NaN);
        Array.Fill(sent, float.NaN);
        for (var minute = 0; minute < minutes.Length; minute++)
        {
            Fill(minute, 0, 0);
        }

        foreach (var use in program.Network)
        {
            var seconds = SecondsOf(minutes[use.Minute]);
            Fill(use.Minute, (float)(use.Received * JournalWriter.Kilobyte / seconds), (float)(use.Sent * JournalWriter.Kilobyte / seconds));
        }

        return (Reduce(index => received[index - from], start, end, points), Reduce(index => sent[index - from], start, end, points));

        void Fill(int minute, float down, float up)
        {
            // La muestra del principio es la última del minuto anterior.
            var first = Math.Max(from, LowerBound(minutes[minute].Start.AddTicks(1)));
            var last = Math.Min(to, LowerBound(minutes[minute].End.AddTicks(1)));
            if (last > first)
            {
                received.AsSpan(first - from, last - first).Fill(down);
                sent.AsSpan(first - from, last - first).Fill(up);
            }
        }
    }

    /// <summary>Programas de un rato, por lo que usan el procesador. De la red cuentan los minutos enteros que lo tocan.</summary>
    public IReadOnlyList<JournalProgram> GetPrograms(int from, int to, CancellationToken cancellation = default)
    {
        var rows = new List<JournalProgram>();
        if (from >= to)
        {
            return rows;
        }

        var (firstMinute, lastMinute) = FindMinutes(times[from], times[to - 1]);
        foreach (var (name, program) in programs)
        {
            cancellation.ThrowIfCancellationRequested();
            var (cpu, memory, maxCpu, maxMemory, open) = (0L, 0L, 0, 0, 0);
            var (cpuAt, memoryAt, firstMemory, lastMemory) = (-1, -1, 0, 0);
            foreach (var (first, last, change) in Walk(program.Changes, from, to))
            {
                if (change.Memory >= 0)
                {
                    var length = last - first;
                    (firstMemory, lastMemory) = (open == 0 ? change.Memory : firstMemory, change.Memory);
                    (cpuAt, memoryAt) = (change.Cpu > maxCpu ? first : cpuAt, change.Memory > maxMemory ? first : memoryAt);
                    open += length;
                    cpu += (long)change.Cpu * length;
                    memory += (long)change.Memory * length;
                    (maxCpu, maxMemory) = (Math.Max(maxCpu, change.Cpu), Math.Max(maxMemory, change.Memory));
                }
            }

            var row = new JournalProgram(name, open > 0)
            {
                Cpu = cpu / 10.0 / (to - from),
                MaxCpu = maxCpu / 10.0,
                CpuTime = TimeAt(cpuAt),
                Memory = open == 0 ? 0 : (double)memory / open * JournalWriter.Megabyte,
                MaxMemory = (double)maxMemory * JournalWriter.Megabyte,
                MemoryTime = TimeAt(memoryAt),
                MemoryChange = (double)(lastMemory - firstMemory) * JournalWriter.Megabyte,
            };
            row = AddNetwork(AddDisk(row, program.Disk, from, to), program.Network, firstMinute, lastMinute);
            if (row.IsOpen || row.DiskTime is not null || row.PageTime is not null || row.NetworkTime is not null)
            {
                rows.Add(row);
            }
        }

        return [.. rows.OrderByDescending(row => row.Cpu).ThenByDescending(row => row.Memory).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private JournalProgram AddDisk(JournalProgram row, DiskUse[] uses, int from, int to)
    {
        var (read, written, reads, max, diskAt, readsAt) = (0L, 0L, 0L, 0.0, -1, -1);
        var (maxRead, maxWritten, maxReads) = (0.0, 0.0, 0.0);
        var (readAt, writeAt) = (-1, -1);
        for (var item = LowerBound(uses, from); item < uses.Length && uses[item].Index < to; item++)
        {
            var use = uses[item];
            (read, written, reads) = (read + use.Read, written + use.Written, reads + use.PageReads);
            var seconds = SecondsOf(use.Index);
            var (rate, often) = (((double)use.Read + use.Written) / seconds, use.PageReads / seconds);
            (max, diskAt) = rate > max ? (rate, use.Index) : (max, diskAt);
            (maxReads, readsAt) = often > maxReads ? (often, use.Index) : (maxReads, readsAt);
            (maxRead, readAt) = use.Read / seconds > maxRead ? (use.Read / seconds, use.Index) : (maxRead, readAt);
            (maxWritten, writeAt) = use.Written / seconds > maxWritten ? (use.Written / seconds, use.Index) : (maxWritten, writeAt);
        }

        return row with
        {
            Read = read * JournalWriter.Kilobyte,
            Written = written * JournalWriter.Kilobyte,
            MaxRead = maxRead * JournalWriter.Kilobyte,
            MaxWritten = maxWritten * JournalWriter.Kilobyte,
            DiskTime = TimeAt(diskAt),
            ReadTime = TimeAt(readAt),
            WriteTime = TimeAt(writeAt),
            PageReads = reads,
            MaxPageReads = maxReads,
            PageTime = TimeAt(readsAt),
        };
    }

    private JournalProgram AddNetwork(JournalProgram row, NetworkUse[] uses, int from, int to)
    {
        var (received, sent, max, at) = (0L, 0L, 0.0, -1);
        var (maxReceived, maxSent) = (0.0, 0.0);
        foreach (var use in uses)
        {
            if (use.Minute >= from && use.Minute < to)
            {
                (received, sent) = (received + use.Received, sent + use.Sent);
                var seconds = SecondsOf(minutes[use.Minute]);
                var rate = ((double)use.Received + use.Sent) / seconds;
                (max, at) = rate > max ? (rate, use.Minute) : (max, at);
                (maxReceived, maxSent) = (Math.Max(maxReceived, use.Received / seconds), Math.Max(maxSent, use.Sent / seconds));
            }
        }

        return row with
        {
            Received = received * JournalWriter.Kilobyte,
            Sent = sent * JournalWriter.Kilobyte,
            MaxReceived = maxReceived * JournalWriter.Kilobyte,
            MaxSent = maxSent * JournalWriter.Kilobyte,
            NetworkTime = at < 0 ? null : minutes[at].End,
        };
    }

    // El primer minuto que toca el rato y el que va después del último.
    private (int From, int To) FindMinutes(DateTime first, DateTime last)
    {
        var from = 0;
        while (from < minutes.Length && minutes[from].End < first)
        {
            from++;
        }

        var to = from;
        while (to < minutes.Length && minutes[to].Start < last)
        {
            to++;
        }

        return (from, to);
    }

    private DateTime? TimeAt(int index) => index < 0 ? null : times[index];

    private static double SecondsOf((DateTime Start, DateTime End) minute) => (minute.End - minute.Start).TotalSeconds;

    // Lo que ha durado una muestra: desde la anterior, salvo tras un hueco.
    private double SecondsOf(int index) =>
        index > 0 && times[index] - times[index - 1] is var gap && gap <= MaxGap ? gap.TotalSeconds : Header.Interval.TotalSeconds;

    private static int LowerBound(DiskUse[] uses, int index)
    {
        var (low, high) = (0, uses.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = uses[middle].Index < index ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    // Tramos en los que un programa no cambia, dentro del rato pedido.
    private static IEnumerable<(int First, int Last, Change Change)> Walk(Change[] changes, int from, int to)
    {
        var (low, high) = (0, changes.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = changes[middle].Index <= from ? (middle + 1, high) : (low, middle);
        }

        for (var item = Math.Max(0, low - 1); item < changes.Length && changes[item].Index < to; item++)
        {
            var first = Math.Max(from, changes[item].Index);
            var last = item + 1 < changes.Length ? Math.Min(to, changes[item + 1].Index) : to;
            if (last > first)
            {
                yield return (first, last, changes[item]);
            }
        }

        // Antes de verlo por primera vez no se sabe nada: no cuenta.
        if (changes.Length > 0 && changes[0].Index > from)
        {
            yield return (from, Math.Min(to, changes[0].Index), new(from, 0, -1));
        }
    }

    private List<IReadOnlyList<JournalPoint>> Reduce(Func<int, float> get, DateTime start, DateTime end, int points)
    {
        var parts = new List<IReadOnlyList<JournalPoint>>();
        var part = new List<JournalPoint>();
        var (from, to) = FindWithEdges(start, end);
        var width = Math.Max(1, (end - start).Ticks / Math.Max(1, points));
        var index = from;
        DateTime? last = null;
        while (index < to)
        {
            var bucket = Bucket(index);
            var (sum, max, count, ticks, first) = (0.0, double.MinValue, 0, 0.0, index);
            for (; index < to && Bucket(index) == bucket; index++)
            {
                var value = get(index);
                if (!float.IsNaN(value))
                {
                    if (last is { } before && times[index] - before > MaxGap)
                    {
                        break;
                    }

                    (sum, max, count, ticks) = (sum + value, Math.Max(max, value), count + 1, ticks + (times[index] - times[first]).Ticks);
                    last = times[index];
                }
            }

            if (count > 0)
            {
                part.Add(new(times[first].AddTicks((long)(ticks / count)), sum / count, max));
            }

            if (index < to && last is { } end2 && times[index] - end2 > MaxGap)
            {
                Close();
                last = null;
            }
        }

        Close();
        return parts;

        long Bucket(int item) => (long)Math.Floor((double)(times[item] - start).Ticks / width);

        void Close()
        {
            if (part.Count > 0)
            {
                parts.Add(part);
                part = [];
            }
        }
    }

    // Con una muestra más a cada lado, para que la línea llegue hasta el borde.
    private (int From, int To) FindWithEdges(DateTime start, DateTime end) => Find(start, end) is var (from, to) ? (Math.Max(0, from - 1), Math.Min(times.Length, to + 1)) : default;

    private int LowerBound(DateTime time)
    {
        var index = Array.BinarySearch(times, time);
        return index >= 0 ? index : ~index;
    }

    /// <summary>Interpreta las líneas. No se fía de ninguna: el fichero puede venir de otro equipo o estar dañado.</summary>
    internal sealed class Builder
    {
        private const int MaxSamples = 200_000;
        private const int MaxCores = 2048;
        private const int MaxNames = 20_000;
        private const int MaxSensors = 100;
        private const int MaxChanges = 30_000_000;
        private const int MaxUses = 10_000_000;
        private const int MaxMinutes = 10_000;
        private const int Fields = 11;

        private readonly List<DateTime> times = [];
        private readonly List<float>[] metrics = [.. Enumerable.Range(0, Enum.GetValues<JournalMetric>().Length).Select(_ => new List<float>())];
        private readonly List<List<byte>> cores = [];
        private readonly Dictionary<string, List<(int Index, float Value)>> sensors = [];
        private readonly Dictionary<string, Lists> programs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(DateTime Start, DateTime End)> minutes = [];
        private List<Lists?> chunkPrograms = [];
        private List<string?> chunkSensors = [];
        private JournalHeader header = JournalHeader.Empty;
        private DateTime? time;
        private bool isOurs;
        private bool isNew;
        private bool isRestart;
        private bool isKept;
        private bool wasOurs;
        private bool hasDetails;
        private int changes;
        private int uses;

        private sealed record Lists(List<Change> Changes, List<DiskUse> Disk, List<NetworkUse> Network);

        public void StartChunk()
        {
            (time, isOurs, isNew, isRestart, isKept, hasDetails) = (null, false, true, true, false, false);
            chunkPrograms = [];
            chunkSensors = [];
        }

        public void Add(ReadOnlySpan<byte> line)
        {
            // Si el trozo anterior no se pudo cerrar, el siguiente va detrás en el mismo fichero, con sus propios números para los nombres.
            if (isOurs && line.SequenceEqual(JournalFormat.MarkBytes))
            {
                StartChunk();
            }

            if (!isOurs)
            {
                // La primera línea del trozo es la marca. Sin ella, no es nuestro.
                isOurs = isNew && line.SequenceEqual(JournalFormat.MarkBytes);
                wasOurs |= isOurs;
                isNew = false;
                return;
            }

            if (line.Length < 3 || line[1] != (byte)'\t')
            {
                return;
            }

            var rest = line[2..];
            switch (line[0])
            {
                case (byte)'H': AddHeader(rest); break;
                case (byte)'V': hasDetails = rest.SequenceEqual("2"u8); break;
                case (byte)'N': AddName(rest); break;
                case (byte)'D': AddSensor(rest); break;
                case (byte)'S': AddSample(rest); break;
                case (byte)'P' when isKept: AddPrograms(rest); break;
                case (byte)'T' when isKept: AddTemperatures(rest); break;
                case (byte)'X' when isKept: AddPaging(rest); break;
                case (byte)'W' when isKept: AddDisk(rest); break;
                case (byte)'U' when isKept: AddNetwork(rest); break;
            }
        }

        public JournalDay Build()
        {
            if (!wasOurs)
            {
                throw new InvalidDataException(Tr("No es un registro de WinMessages."));
            }

            var count = times.Count;
            var readings = new Dictionary<string, float[]>();
            foreach (var (name, items) in sensors)
            {
                // Se pregunta cada pocos segundos: hasta la siguiente vale la última, y nada más.
                var values = new float[count];
                Array.Fill(values, float.NaN);
                for (var item = 0; item < items.Count; item++)
                {
                    var limit = times[items[item].Index] + JournalTracker.MaxGap(header.Interval);
                    var end = item + 1 < items.Count ? items[item + 1].Index : count;
                    for (var index = items[item].Index; index < end && times[index] <= limit; index++)
                    {
                        values[index] = items[item].Value;
                    }
                }

                readings[name] = values;
            }

            foreach (var core in cores)
            {
                core.AddRange(new byte[count - core.Count]);
            }

            return new(
                header, [.. times], [.. metrics.Select(metric => metric.ToArray())], [.. cores.Select(core => core.ToArray())], readings,
                programs.Where(item => item.Value is { Changes.Count: > 0 } or { Disk.Count: > 0 } or { Network.Count: > 0 })
                    .ToDictionary(item => item.Key, item => new Entry([.. item.Value.Changes], [.. item.Value.Disk], [.. item.Value.Network]), StringComparer.OrdinalIgnoreCase),
                [.. minutes]);
        }

        private void AddHeader(ReadOnlySpan<byte> line)
        {
            Span<long> values = stackalloc long[5];
            if (!ReadNumbers(ref line, values) || values[0] < DateTime.UnixEpoch.Ticks || values[0] > DateTime.MaxValue.Ticks || values[4] is < 1 or > 3600
                || values[1] is < 0 or > MaxCores || values[2] is < 0 or > 1L << 40 || values[3] is < 0 or > 1L << 40)
            {
                return;
            }

            time = new DateTime(values[0], DateTimeKind.Utc);
            header = new(
                ToName(line), (int)values[1], values[2] * JournalWriter.Megabyte, values[3] * JournalWriter.Megabyte,
                TimeSpan.FromSeconds(Math.Max(values[4], header.Computer.Length == 0 ? 1 : header.Interval.TotalSeconds)));
        }

        private void AddName(ReadOnlySpan<byte> line)
        {
            // Los números van seguidos. Si falta uno, los programas siguientes tendrían el nombre de otro.
            Span<long> id = stackalloc long[1];
            if (!ReadNumbers(ref line, id) || id[0] < chunkPrograms.Count || id[0] >= MaxNames)
            {
                return;
            }

            while (chunkPrograms.Count < id[0])
            {
                chunkPrograms.Add(null);
            }

            var name = ToName(line);
            if (!programs.TryGetValue(name, out var list) && programs.Count < MaxNames)
            {
                programs[name] = list = new([], [], []);
            }

            chunkPrograms.Add(list);
        }

        private void AddSensor(ReadOnlySpan<byte> line)
        {
            Span<long> id = stackalloc long[1];
            if (!ReadNumbers(ref line, id) || id[0] < chunkSensors.Count || id[0] >= MaxSensors)
            {
                return;
            }

            while (chunkSensors.Count < id[0])
            {
                chunkSensors.Add(null);
            }

            chunkSensors.Add(ToName(line));
        }

        private void AddSample(ReadOnlySpan<byte> line)
        {
            isKept = false;
            Span<long> values = stackalloc long[Fields];
            if (time is not { } before || !ReadNumbers(ref line, values) || values[0] is < 0 or > 86_400_000 || times.Count >= MaxSamples)
            {
                return;
            }

            var now = before.AddMilliseconds(values[0]);
            time = now;

            // Repetida, si el programa se cerró entre comprimir un trozo y quitar el original. O el reloj se ha atrasado.
            if (times.Count > 0 && now <= times[^1])
            {
                return;
            }

            isKept = true;
            var index = times.Count;
            times.Add(now);
            for (var field = 1; field < Fields; field++)
            {
                var unit = field <= 2 ? 0.1 : field <= 5 ? JournalWriter.Megabyte : field <= 9 ? JournalWriter.Kilobyte : 1;
                metrics[field - 1].Add((float)Math.Clamp(Math.Max(0, values[field]) * unit, 0, field <= 2 ? 100 : 1e15));
            }

            // Un registro anterior no lo trae: no es cero.
            metrics[(int)JournalMetric.PagedIn].Add(hasDetails ? 0 : float.NaN);
            metrics[(int)JournalMetric.PagedOut].Add(hasDetails ? 0 : float.NaN);
            for (var core = 0; core < MaxCores && line.Length > 0; core++)
            {
                if (!Utf8Parser.TryParse(line, out int value, out var used))
                {
                    break;
                }

                if (core == cores.Count)
                {
                    cores.Add([.. new byte[index]]);
                }

                cores[core].Add((byte)Math.Clamp(value, 0, 100));
                line = line[Math.Min(line.Length, used + 1)..];
            }

            foreach (var core in cores)
            {
                if (core.Count == index)
                {
                    core.Add(0);
                }
            }

            if (isRestart)
            {
                // Cada trozo empieza diciendo qué hay abierto: lo que no diga, ya no está.
                isRestart = false;
                foreach (var list in programs.Values.Select(item => item.Changes))
                {
                    if (list.Count > 0 && list[^1].Memory >= 0)
                    {
                        Put(list, new(index, 0, -1));
                    }
                }
            }
        }

        private void AddPrograms(ReadOnlySpan<byte> line)
        {
            var index = times.Count - 1;
            while (line.Length > 0)
            {
                var end = line.IndexOf((byte)'\t');
                var item = end < 0 ? line : line[..end];
                line = end < 0 ? [] : line[(end + 1)..];
                if (!Utf8Parser.TryParse(item, out int id, out var used) || used >= item.Length
                    || !Utf8Parser.TryParse(item[(used + 1)..], out int cpu, out var more) || used + 1 + more >= item.Length
                    || !Utf8Parser.TryParse(item[(used + more + 2)..], out int memory, out _)
                    || id < 0 || id >= chunkPrograms.Count || chunkPrograms[id] is not { Changes: var list } || cpu is < 0 or > 1000 || memory < -1 || changes >= MaxChanges)
                {
                    continue;
                }

                Put(list, new(index, (short)cpu, memory));
            }
        }

        private void AddPaging(ReadOnlySpan<byte> line)
        {
            Span<long> values = stackalloc long[2];
            if (hasDetails && ReadNumbers(ref line, values))
            {
                metrics[(int)JournalMetric.PagedIn][^1] = (float)Math.Clamp(values[0] * JournalWriter.Kilobyte, 0, 1e15);
                metrics[(int)JournalMetric.PagedOut][^1] = (float)Math.Clamp(values[1] * JournalWriter.Kilobyte, 0, 1e15);
            }
        }

        private void AddDisk(ReadOnlySpan<byte> line)
        {
            Span<long> values = stackalloc long[4];
            var index = times.Count - 1;
            while (line.Length > 0)
            {
                if (ReadItem(ref line, values) is { Disk: var list } && uses < MaxUses && (list.Count == 0 || list[^1].Index < index))
                {
                    list.Add(new(index, ToAmount(values[1]), ToAmount(values[2]), ToAmount(values[3])));
                    uses++;
                }
            }
        }

        private void AddNetwork(ReadOnlySpan<byte> line)
        {
            Span<long> length = stackalloc long[1];
            if (!ReadNumbers(ref line, length) || length[0] is < 1 or > 3_600_000 || minutes.Count >= MaxMinutes)
            {
                return;
            }

            // Uno detrás de otro: si se pisaran, se contaría dos veces.
            var (start, end) = (times[^1].AddMilliseconds(-length[0]), times[^1]);
            start = minutes.Count > 0 && start < minutes[^1].End ? minutes[^1].End : start;
            if (start >= end)
            {
                return;
            }

            Span<long> values = stackalloc long[3];
            minutes.Add((start, end));
            while (line.Length > 0)
            {
                if (ReadItem(ref line, values) is { Network: var list } && uses < MaxUses)
                {
                    list.Add(new(minutes.Count - 1, ToAmount(values[1]), ToAmount(values[2])));
                    uses++;
                }
            }
        }

        // «programa número número…», separados por espacios. Deja en line lo que va después del tabulador.
        private Lists? ReadItem(ref ReadOnlySpan<byte> line, scoped Span<long> values)
        {
            var end = line.IndexOf((byte)'\t');
            var item = end < 0 ? line : line[..end];
            line = end < 0 ? [] : line[(end + 1)..];
            for (var index = 0; index < values.Length; index++)
            {
                if (!Utf8Parser.TryParse(item, out long value, out var used) || value < 0 || (used < item.Length && item[used] != (byte)' '))
                {
                    return null;
                }

                values[index] = value;
                item = item[Math.Min(item.Length, used + 1)..];
            }

            return values[0] < chunkPrograms.Count ? chunkPrograms[(int)values[0]] : null;
        }

        private static uint ToAmount(long value) => (uint)Math.Min(value, uint.MaxValue);

        private void AddTemperatures(ReadOnlySpan<byte> line)
        {
            while (line.Length > 0)
            {
                var end = line.IndexOf((byte)'\t');
                var item = end < 0 ? line : line[..end];
                line = end < 0 ? [] : line[(end + 1)..];
                if (Utf8Parser.TryParse(item, out int id, out var used) && used < item.Length && Utf8Parser.TryParse(item[(used + 1)..], out int value, out _)
                    && id >= 0 && id < chunkSensors.Count && chunkSensors[id] is { } name && Temperature.IsPossible(value / 10.0))
                {
                    if (!sensors.TryGetValue(name, out var list))
                    {
                        if (sensors.Count >= MaxSensors)
                        {
                            continue;
                        }

                        sensors[name] = list = [];
                    }

                    list.Add((times.Count - 1, value / 10f));
                }
            }
        }

        private void Put(List<Change> list, Change change)
        {
            if (list.Count > 0 && list[^1].Index == change.Index)
            {
                list.RemoveAt(list.Count - 1);
                changes--;
            }

            if (list.Count == 0 || list[^1].Cpu != change.Cpu || list[^1].Memory != change.Memory)
            {
                list.Add(change);
                changes++;
            }
        }

        private static string ToName(ReadOnlySpan<byte> text) => Temperature.CleanName(Encoding.UTF8.GetString(text[..Math.Min(text.Length, 400)]));

        // Números separados por tabuladores. Deja en line lo que va después.
        private static bool ReadNumbers(ref ReadOnlySpan<byte> line, scoped Span<long> values)
        {
            for (var index = 0; index < values.Length; index++)
            {
                if (!Utf8Parser.TryParse(line, out long value, out var used) || (used < line.Length && line[used] != (byte)'\t'))
                {
                    return false;
                }

                values[index] = value;
                line = line[Math.Min(line.Length, used + 1)..];
            }

            return true;
        }
    }
}
