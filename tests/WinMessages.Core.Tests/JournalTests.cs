using System.Text;

namespace WinMessages.Core.Tests;

public class JournalTests
{
    private const long Gigabyte = 1L << 30;
    private static readonly DateTime Start = new(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly JournalHeader Header = new("EQUIPO", 2, 16 * Gigabyte, 4 * Gigabyte, TimeSpan.FromSeconds(1));

    [Fact]
    public void Tracker_ComparesEachReadingWithThePrevious()
    {
        var tracker = new JournalTracker(TimeSpan.FromSeconds(1));
        Assert.Null(tracker.Add(Reading(0, 0, [new(4, 0, "viejo", 5, 9, 1000, 100)])));
        var sample = tracker.Add(Reading(1, 5_000_000,
        [
            new(4, 0, "viejo", 8, 19, 4_001_000, 300),
            new(9, Start.AddSeconds(0.5).ToFileTimeUtc(), "nuevo", 2, 9, 1_000_000, 50),
            new(10, 1, "estaba", 900, 999, 90_000_000, 70),
        ]))!;
        Assert.Equal(25, sample.User, 3);
        Assert.Equal([50, 0], sample.Cores);
        Assert.Equal(2_000_000, sample.DiskRead, 3);
        Assert.Equal(300, sample.Received, 3);
        Assert.Equal(5, sample.PageReads, 3);
        Assert.Equal([20, 5, 0], sample.Programs.Select(program => Math.Round(program.Cpu, 3)));

        // Suspendido: es un hueco, no una media.
        Assert.Null(tracker.Add(Reading(60, 9_000_000, [])));
    }

    [Fact]
    public void File_KeepsWhatWasWritten()
    {
        var text = Write(0, 5, index => Sample(index, [new("a", index * 10, 200 << 20, 1), .. index is 1 or 2 ? new[] { new ProcessUse("b", 1, 50 << 20, 1) } : []], index == 0 ? [new("Disco", 41.5)] : null));
        var day = JournalFormat.Read([JournalFormat.Compress(text)]);
        Assert.Equal(("EQUIPO", 16 * Gigabyte, 5, 2), (day.Header.Computer, day.Header.TotalMemory, day.Times.Count, day.Cores));
        Assert.Equal(Start.AddSeconds(3), day.Times[3]);
        Assert.Equal(12.5, day.Get(JournalMetric.User, 2), 3);
        Assert.Equal(8 * (double)Gigabyte, day.Get(JournalMetric.MemoryUsed, 0));
        Assert.Equal(90, day.GetCore(1, 4));
        Assert.Equal(41.5f, day.GetTemperature("Disco", 4));

        var rows = day.GetPrograms(0, 5);
        Assert.Equal((20, 40), (rows[0].Cpu, rows[0].MaxCpu));
        Assert.Equal((0.4, 50.0 * (1 << 20)), (Math.Round(rows[1].Cpu, 3), rows[1].Memory));
        Assert.Equal("a", Assert.Single(day.GetPrograms(4, 5)).Name);

        var (cpu, _) = day.ReduceProgram("b", Start, Start.AddSeconds(4), 100);
        Assert.Equal([1, 2], Assert.Single(cpu).Select(point => (point.Time - Start).TotalSeconds));
    }

    [Fact]
    public void Chunks_AreIndependent()
    {
        byte[][] chunks = [.. Enumerable.Range(0, 3).Select(chunk => JournalFormat.Compress(Write(chunk * 10, 10, index => Sample(index, [new($"p{chunk}", 5, 1 << 20, 1)]))))];

        // Los programas del primer trozo que no salen en el segundo están cerrados.
        var day = JournalFormat.Read([[.. chunks[0], .. chunks[1], .. chunks[2]]]);
        Assert.Equal(30, day.Times.Count);
        Assert.Equal(["p1"], day.GetPrograms(10, 20).Select(row => row.Name));

        chunks[1].AsSpan(40).Fill(7);
        day = JournalFormat.Read([[.. chunks[0], .. chunks[1], .. chunks[2]]]);
        Assert.Contains(Start.AddSeconds(25), day.Times);
        Assert.Contains(Start.AddSeconds(5), day.Times);

        // Cortado a la mitad: lo anterior se conserva. Y un trozo repetido no cuenta dos veces.
        Assert.InRange(JournalFormat.Read([[.. chunks[0], .. chunks[2].AsSpan(0, chunks[2].Length / 2)]]).Times.Count, 10, 20);
        Assert.Equal(10, JournalFormat.Read([[.. chunks[0], .. chunks[0]], Write(0, 10, index => Sample(index, []))]).Times.Count);
    }

    [Fact]
    public void Read_SurvivesDamagedFiles()
    {
        var text = Write(0, 60, index => Sample(index, [new("a", index, 200 << 20, 1), new($"p{index}", 1, 1 << 20, 1)], [new("Disco", 40)]) with { Disk = [new("a", 4096, 4096, 1)], PagedIn = 9999, Network = index % 20 == 0 ? new(Start.AddSeconds(index - 20), Start.AddSeconds(index), 0, 0, [new("a", 4096, 4096)]) : null });
        var zip = JournalFormat.Compress(text);
        var random = new Random(7);
        for (var attempt = 0; attempt < 3000; attempt++)
        {
            var data = ((byte[])(attempt % 3 == 0 ? zip : text))[..];
            for (var change = random.Next(1, 8); change > 0; change--)
            {
                data[random.Next(data.Length)] = attempt % 2 == 0 ? (byte)random.Next(256) : (byte)"0123456789\t\n -SPNHTDVXWU"[random.Next(24)];
            }

            try
            {
                var day = JournalFormat.Read([data[..random.Next(data.Length + 1)]]);
                day.GetPrograms(0, day.Times.Count);
                day.ReduceCpu(Start, Start.AddMinutes(1), 50);
                day.ReduceDisk("a", Start, Start.AddMinutes(1), 50);
                day.ReduceNetwork("a", Start, Start.AddMinutes(1), 50);
                foreach (var sensor in day.Sensors)
                {
                    day.ReduceTemperature(sensor, Start, Start.AddMinutes(1), 50);
                }
            }
            catch (InvalidDataException)
            {
                // Es lo único que puede lanzar.
            }
        }

        Assert.Throws<InvalidDataException>(() => JournalFormat.Read([Encoding.UTF8.GetBytes("otra cosa\n")]));
        Assert.Throws<InvalidDataException>(() => JournalFormat.Read([[]]));
    }

    [Fact]
    public void Names_AreExactAndOursIsChecked()
    {
        Assert.Equal("registro-2026-05-04.tsv.gz", JournalFormat.FileName(Start));
        Assert.Equal(new DateTime(2026, 5, 4), JournalFormat.ReadDay("registro-2026-05-04.tsv.gz"));
        Assert.All(["registro-2026-05-04.tsv", "registro-2026-13-04.tsv.gz", "copia registro-2026-05-04.tsv.gz", "registro-2026-05-04 .tsv.gz", "Registro-2026-05-04.tsv.gz"], name => Assert.Null(JournalFormat.ReadDay(name)));

        var zip = JournalFormat.Compress(Write(0, 200, index => Sample(index, [])));
        Assert.True(JournalFormat.IsOurs(zip));
        Assert.True(JournalFormat.IsOurs(zip.AsSpan(0, Math.Min(zip.Length, 512))));
        Assert.False(JournalFormat.IsOurs(JournalFormat.Compress("otra cosa que ocupa sitio"u8)));
        Assert.False(JournalFormat.IsOurs([]));
    }

    [Fact]
    public void Reduce_KeepsPeaksAndCutsAtGaps()
    {
        var text = Write(0, 200, index => Sample(index < 100 ? index : index + 100, [], user: index == 50 ? 80 : 10));
        var day = JournalFormat.Read([text]);
        var parts = day.ReduceCpu(Start, Start.AddSeconds(300), 10);
        Assert.Equal(2, parts.Count);
        Assert.Equal(82.5, parts[0].Max(point => point.Max), 3);
        Assert.True(parts[0].Max(point => point.Average) < 20);
        Assert.True(parts.Sum(part => part.Count) <= 13);

        Assert.All(day.ReduceCore(1, Start, Start.AddSeconds(300), 10).SelectMany(part => part), point => Assert.Equal((90, 90), (point.Average, point.Max)));

        // De cerca salen las muestras de una en una.
        Assert.InRange(Assert.Single(day.ReduceCpu(Start.AddSeconds(10), Start.AddSeconds(20), 1000)).Count, 11, 13);
        Assert.Equal((10, 21), day.Find(Start.AddSeconds(10), Start.AddSeconds(20)));
        Assert.Equal(99, day.FindNearest(Start.AddSeconds(120)));
        Assert.Equal((200, 200), day.Find(Start.AddDays(2), Start.AddDays(3)));
    }

    [Fact]
    public void Chunks_WithoutClosingKeepEachProgramWithItsName()
    {
        // No se pudo comprimir el primero y el segundo se escribió detrás, en el mismo fichero.
        var first = Write(0, 5, index => Sample(index, [new("editor", 10, Gigabyte, 1), new("juego", 40, 2 * Gigabyte, 1)]));
        var second = Write(5, 5, index => Sample(index, [new("copias", 5, Gigabyte, 1), new("editor", 20, Gigabyte, 1)]));
        var day = JournalFormat.Read([[.. first, .. second]]);

        Assert.Equal(10, day.Times.Count);
        Assert.Equal([("editor", 20.0), ("copias", 5.0)], day.GetPrograms(7, 8).Select(row => (row.Name, Math.Round(row.Cpu))));
        Assert.Equal([("juego", 40.0), ("editor", 10.0)], day.GetPrograms(2, 3).Select(row => (row.Name, Math.Round(row.Cpu))));
    }

    [Fact]
    public void File_SaysWhoUsedTheDiskAndTheNetwork()
    {
        var text = Write(0, 121, index => Sample(index, [new("copias", 5, 100 << 20, 1), new("juego", 1, 50 << 20, 1)]) with
        {
            Disk = index == 30 ? [new("copias", 512 * 1024, 90 << 20, 0), new("juego", 0, 1 << 20, 40)] : index % 2 == 0 ? [new("juego", 0, 600, 0)] : [],
            PagedIn = index == 30 ? 3 << 20 : 0,
            PagedOut = index == 31 ? 7 << 20 : 0,
            Network = index is 60 or 120 ? new(Start.AddSeconds(index - 60), Start.AddSeconds(index), 0, 0,
                [new("juego", index << 20, 1 << 20), new(TrafficReport.Unattributed, 1 << 20, 0), new("System (Windows)", 4096, 0)]) : null,
        });
        var day = JournalFormat.Read([JournalFormat.Compress(text)]);
        Assert.True(day.HasDetails && day.HasNetwork);
        Assert.Equal((3 << 20, 0, 7 << 20), (day.Get(JournalMetric.PagedIn, 30), day.Get(JournalMetric.PagedOut, 30), day.Get(JournalMetric.PagedOut, 31)));

        var programs = day.GetPrograms(0, 121);
        var (copies, game) = (programs.Single(row => row.Name == "copias"), programs.Single(row => row.Name == "juego"));
        Assert.Equal((90 << 20, 512 * 1024, Start.AddSeconds(30)), (copies.Written, copies.Read, copies.DiskTime));

        // Lo que escribe a poquitos se suma, aunque cada vez no llegue a un KB.
        Assert.InRange(game.Written, (1 << 20) + (60 * 600) - 1024, (1 << 20) + (60 * 600));
        Assert.Equal((40, 40.0, Start.AddSeconds(30)), (game.PageReads, game.MaxPageReads, game.PageTime));
        Assert.Equal((180 << 20, 2 << 20, Start.AddSeconds(120)), (game.Received, game.Sent, game.NetworkTime));
        Assert.Contains(programs, row => row is { Name: "System", IsOpen: false, Received: 8192 });

        // De la red cuentan los minutos enteros.
        Assert.Equal(60 << 20, day.GetPrograms(10, 20).Single(row => row.Name == "juego").Received);
        Assert.Equal(60 << 20, day.GetPrograms(60, 61).Single(row => row.Name == "juego").Received);

        var (_, written, _) = day.ReduceDisk("copias", Start, Start.AddSeconds(120), 1000);
        Assert.Equal(90 << 20, Assert.Single(written).Max(point => point.Max));
        var (received, _) = day.ReduceNetwork("juego", Start, Start.AddSeconds(120), 1000);
        Assert.Equal([1 << 20, 2 << 20], received.SelectMany(part => part).Select(point => point.Max).Distinct());
    }

    [Fact]
    public void OldFile_DoesNotSayZeroWhereItKnowsNothing()
    {
        var lines = Encoding.UTF8.GetString(Write(0, 20, index => Sample(index, [new("a", 5, 1 << 20, 1)]) with { Disk = [new("a", 4096, 4096, 1)], PagedIn = 4096 }));
        var old = Encoding.UTF8.GetBytes(string.Concat(lines.Split('\n').Where(line => line.Length > 0 && line[..2] is not ("V\t" or "X\t" or "W\t")).Select(line => line + "\n")));
        var day = JournalFormat.Read([old]);
        Assert.False(day.HasDetails || day.HasNetwork);
        Assert.True(float.IsNaN(day.Get(JournalMetric.PagedIn, 3)));
        Assert.Empty(day.ReduceDisk("a", Start, Start.AddSeconds(20), 100).Read);
        Assert.Empty(day.ReduceNetwork("a", Start, Start.AddSeconds(20), 100).Received);
        Assert.Equal(JournalChartKind.Cpu, JournalRows.KindOf(day, JournalChartKind.Disk));
        Assert.Contains("desde la versión 3.46.0", JournalRows.Describe(day, JournalChartKind.Disk));

        // El mismo día, tras actualizar el programa: solo la primera parte está sin saber.
        day = JournalFormat.Read([[.. old, .. Write(20, 20, index => Sample(index, [new("a", 5, 1 << 20, 1)]) with { Disk = [new("a", 4096, 4096, 1)] })]]);
        Assert.True(day.HasDetails);
        Assert.Equal((true, 0), (float.IsNaN(day.Get(JournalMetric.PagedIn, 3)), day.Get(JournalMetric.PagedIn, 30)));
        Assert.Equal(Start.AddSeconds(20), day.ReduceDisk("a", Start, Start.AddSeconds(40), 100).Read[0][0].Time);
    }

    [Fact]
    public void Rows_SayWhoDidWhatAndWhen()
    {
        JournalProgram[] programs =
        [
            new("juego", true) { Cpu = 40, MaxCpu = 90, CpuTime = Start, Memory = 2 * Gigabyte, MaxMemory = 3 * Gigabyte, MemoryChange = -Gigabyte, Received = 9 << 20, NetworkTime = Start },
            new("copias", true) { Cpu = 5, Memory = Gigabyte, Written = Gigabyte, MaxWritten = 80 << 20, DiskTime = Start.AddSeconds(5), PageReads = 7, MaxPageReads = 4, PageTime = Start },
            new(JournalFormat.Rest, false) { Received = 99 << 20, NetworkTime = Start },
        ];
        Assert.Equal(["juego", "copias"], JournalRows.Create(programs, JournalChartKind.Cpu, false).Select(row => row.Name));
        var disk = Assert.Single(JournalRows.Create(programs, JournalChartKind.Disk, false));
        Assert.Equal(("copias", "1.0 GB", 1.0, "80 MB/s"), (disk.Name, disk.First.Text.Replace(',', '.'), disk.First.Share, disk.Third.Text));
        Assert.Equal(Start.AddSeconds(5).ToLocalTime().ToString("HH:mm:ss"), disk.TimeText);
        Assert.Equal("copias", Assert.Single(JournalRows.Create(programs, JournalChartKind.Paging, false)).Name);
        Assert.StartsWith("−", JournalRows.Create(programs, JournalChartKind.Memory, false)[0].Third.Text);
        Assert.Equal([TrafficReport.Unattributed, "juego"], JournalRows.Create(programs, JournalChartKind.Network, false).Select(row => row.Label));

        // El resto de la red no es un programa: no puede ser el que más.
        var leaders = JournalRows.DescribeLeaders(programs);
        Assert.Contains("procesador, juego", leaders);
        Assert.Contains("pide escribir, copias", leaders);
        Assert.Contains("red, juego", leaders);
        Assert.Equal("", JournalRows.DescribeLeaders([]));

        // En un momento no hay totales ni hora: solo sobran columnas vacías.
        foreach (var kind in Enum.GetValues<JournalChartKind>())
        {
            Assert.Equal(["", "", ""], JournalRows.GetColumns(kind, isMoment: true).All.Skip(2));
        }

        var columns = JournalRows.GetColumns(JournalChartKind.Paging, isMoment: false);
        var lines = JournalRows.ToText("Título", columns, JournalRows.Create(programs, JournalChartKind.Paging, false)).Split(Environment.NewLine);
        Assert.Equal(lines[1].Split('\t').Length, lines[2].Split('\t').Length);
    }

    [Fact]
    public void Tracker_TellsWhoAskedForTheDisk()
    {
        var tracker = new JournalTracker(TimeSpan.FromSeconds(1));
        tracker.Add(Reading(0, 0, [new(4, 0, "a", 5, 9, 0, 1, 0, 1000, 2000), new(5, 0, "a", 0, 0, 0, 1, 0, 10, 10)]) with { Pages = (uint.MaxValue - 9, 100) });
        var sample = tracker.Add(Reading(1, 0,
        [
            new(4, 0, "a", 8, 19, 0, 1, 0, 1500, 2700), new(5, 0, "a", 0, 0, 0, 1, 0, 20, 10), new(6, 0, "quieto", 0, 0, 0, 1),
            new(7, 1, "estaba", 9, 9, 0, 1, 0, 1 << 30, 1 << 30),
        ]) with { Pages = (10, 100) })!;
        Assert.Equal([new("a", 510, 700, 3)], sample.Disk);

        // El contador de Windows ha dado la vuelta.
        Assert.Equal((20 * 4096.0, 0.0), (sample.PagedIn, sample.PagedOut));

        // Ha empezado de cero: no son miles de millones de páginas.
        Assert.Equal(0, tracker.Add(Reading(2, 0, []) with { Pages = (0, 0) })!.PagedOut);
    }

    private static byte[] Write(int first, int count, Func<int, JournalSample> create)
    {
        var writer = new JournalWriter(Header);
        return Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(first, count).Select(index => writer.Write(create(index)))));
    }

    private static JournalSample Sample(int second, IReadOnlyList<ProcessUse> programs, IReadOnlyList<Temperature>? temperatures = null, double user = 12.5) => new(
        Start.AddSeconds(second), user, 2.5, [15, 90], 8 * Gigabyte, 3 * Gigabyte, 1 << 20, 2048, 0, 0, 4096, 3, programs, temperatures);

    private static JournalReading Reading(double second, long used, IReadOnlyList<PagingCounter> processes)
    {
        var time = Start.AddSeconds(second);
        return new(
            time, new(time.ToFileTimeUtc(), [new(0, 0, used, 0), new(0, 1, 0, 0)], new(100, 40, 10, 0, 0)), time.Ticks, (long)(second * 2_000_000), 0,
            new(time, (long)(second * 300), 0), processes, null);
    }
}
