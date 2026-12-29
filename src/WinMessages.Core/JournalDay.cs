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
    private readonly Dictionary<string, Change[]> programs;

    private JournalDay(JournalHeader header, DateTime[] times, float[][] metrics, byte[][] cores, Dictionary<string, float[]> sensors, Dictionary<string, Change[]> programs)
    {
        (Header, this.times, this.metrics, this.cores, this.sensors, this.programs) = (header, times, metrics, cores, sensors, programs);
        MaxGap = JournalTracker.MaxGap(header.Interval);
    }

    private readonly record struct Change(int Index, short Cpu, int Memory);

    public JournalHeader Header { get; }

    /// <summary>Con más separación entre dos muestras, la línea se corta.</summary>
    public TimeSpan MaxGap { get; }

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
        if (!programs.TryGetValue(name, out var changes))
        {
            return ([], []);
        }

        var (from, to) = FindWithEdges(start, end);
        var (cpu, memory) = (new float[Math.Max(0, to - from)], new float[Math.Max(0, to - from)]);
        foreach (var (first, last, change) in Walk(changes, from, to))
        {
            cpu.AsSpan(first - from, last - first).Fill(change.Memory < 0 ? float.NaN : change.Cpu / 10f);
            memory.AsSpan(first - from, last - first).Fill(change.Memory < 0 ? float.NaN : change.Memory * (float)JournalWriter.Megabyte);
        }

        return (Reduce(index => cpu[index - from], start, end, points), Reduce(index => memory[index - from], start, end, points));
    }

    /// <summary>Programas de un rato. La CPU se reparte entre todas las muestras; la memoria, entre aquellas en las que estaba abierto.</summary>
    public IReadOnlyList<ResourceRow> GetPrograms(int from, int to, CancellationToken cancellation = default)
    {
        var samples = Math.Max(1, to - from);
        var rows = new List<(string Name, double Cpu, double Memory, double? MaxCpu, double? MaxMemory, int Count)>();
        foreach (var (name, changes) in programs)
        {
            cancellation.ThrowIfCancellationRequested();
            var (cpu, memory, maxCpu, maxMemory, open) = (0L, 0L, 0, 0, 0);
            foreach (var (first, last, change) in Walk(changes, from, to))
            {
                if (change.Memory >= 0)
                {
                    var length = last - first;
                    open += length;
                    cpu += (long)change.Cpu * length;
                    memory += (long)change.Memory * length;
                    (maxCpu, maxMemory) = (Math.Max(maxCpu, change.Cpu), Math.Max(maxMemory, change.Memory));
                }
            }

            if (open > 0)
            {
                var isMoment = samples == 1;
                rows.Add((
                    name, cpu / 10.0 / samples, (double)memory / open * JournalWriter.Megabyte,
                    isMoment ? null : maxCpu / 10.0, isMoment ? null : (double)maxMemory * JournalWriter.Megabyte, 1));
            }
        }

        return ResourceReport.Build(rows);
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
        private const int Fields = 11;

        private readonly List<DateTime> times = [];
        private readonly List<float>[] metrics = [.. Enumerable.Range(0, Enum.GetValues<JournalMetric>().Length).Select(_ => new List<float>())];
        private readonly List<List<byte>> cores = [];
        private readonly Dictionary<string, List<(int Index, float Value)>> sensors = [];
        private readonly Dictionary<string, List<Change>> programs = new(StringComparer.OrdinalIgnoreCase);
        private List<List<Change>?> chunkPrograms = [];
        private List<string?> chunkSensors = [];
        private JournalHeader header = JournalHeader.Empty;
        private DateTime? time;
        private bool isOurs;
        private bool isNew;
        private bool isRestart;
        private bool isKept;
        private bool wasOurs;
        private int changes;

        public void StartChunk()
        {
            (time, isOurs, isNew, isRestart, isKept) = (null, false, true, true, false);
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
                case (byte)'N': AddName(rest); break;
                case (byte)'D': AddSensor(rest); break;
                case (byte)'S': AddSample(rest); break;
                case (byte)'P' when isKept: AddPrograms(rest); break;
                case (byte)'T' when isKept: AddTemperatures(rest); break;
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
                programs.Where(item => item.Value.Count > 0).ToDictionary(item => item.Key, item => item.Value.ToArray(), StringComparer.OrdinalIgnoreCase));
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
                programs[name] = list = [];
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
                foreach (var list in programs.Values)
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
                    || id < 0 || id >= chunkPrograms.Count || chunkPrograms[id] is not { } list || cpu is < 0 or > 1000 || memory < -1 || changes >= MaxChanges)
                {
                    continue;
                }

                Put(list, new(index, (short)cpu, memory));
            }
        }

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
