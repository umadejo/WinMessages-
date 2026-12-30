using WinMessages.App;

namespace WinMessages.Core.Tests;

public class DiskActivityTests
{
    private const long Megabyte = 1 << 20;
    private static readonly DateTime Origin = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Tracker_JoinsProcessesAndSeparatesTheDisk()
    {
        var tracker = new DiskActivityTracker();
        Assert.Null(tracker.Add(At(0, 1000, 2000, Program(1, "copia", 0, 500), Program(2, "Copia", 0, 100), Program(3, "quieto", 7, 7))));
        var slice = tracker.Add(At(2, 1010, 2500, Program(1, "copia", 4, 1500), Program(2, "Copia", 0, 300), Program(3, "quieto", 7, 7)))!;
        Assert.Equal((10, 500, 2), (slice.Received, slice.Sent, slice.Seconds));
        Assert.Equal(new ProgramTraffic("copia", 4, 1200), Assert.Single(slice.Programs));
        Assert.Equal(new ProgramTraffic("copia", 4, 1200), Assert.Single(tracker.Totals.Values));
    }

    [Fact]
    public void Tracker_DoesNotInventWrites()
    {
        var tracker = new DiskActivityTracker();
        tracker.Add(At(0, 900, 900, Program(1, "viejo", 0, 1000)));

        // El número 1 es ahora otro programa, uno es nuevo y otro ya existía y faltaba. Un disco se ha quitado.
        var slice = tracker.Add(At(1, 100, 100, Program(1, "otro", 0, 60, 0.5), Program(2, "nuevo", 0, 40, 0.7), Program(3, "faltaba", 0, 9000, -50)))!;
        Assert.Equal((0, 0), (slice.Received, slice.Sent));
        Assert.Equal([("otro", 60d), ("nuevo", 40d)], slice.Programs.Select(item => (item.Name, item.Sent)));

        // Tras un rato sin mirar no hay «por segundo», pero el total sigue. Si el reloj retrocede, se empieza de nuevo.
        Assert.Null(tracker.Add(At(500, 100, 100, Program(1, "otro", 0, 100, 0.5))));
        Assert.Equal(100, tracker.Totals["otro"].Sent);
        Assert.Null(tracker.Add(At(100, 100, 100, Program(1, "otro", 0, 900, 0.5))));
        Assert.Equal(100, tracker.Totals["otro"].Sent);
    }

    [Fact]
    public void Report_OrdersByWhoWritesNowAndKeepsTheOthers()
    {
        Dictionary<string, ProgramTraffic> totals = new() { ["a"] = new("a", 0, 900 * Megabyte), ["b"] = new("b", 0, 30 * Megabyte), ["c"] = new("c", 5 * Megabyte, 0) };
        TrafficSlice[] slices = [new(Origin, Origin.AddSeconds(1), 0, 0, [new("a", 0, 900 * Megabyte)]), new(Origin.AddSeconds(4), Origin.AddSeconds(5), 0, 0, [new("b", 0, 30 * Megabyte), new("c", 5 * Megabyte, 0)])];
        var rows = DiskActivityReport.CreateNow(slices, totals, TimeSpan.FromSeconds(3));
        Assert.Equal(["b", "a", "c"], rows.Select(row => row.Name));
        Assert.Equal(("30 MB/s", 100d, "30 MB"), (rows[0].WrittenText, rows[0].Percent, rows[0].TotalWrittenText));
        Assert.Equal(("0", 0d, "900 MB"), (rows[1].WrittenText, rows[1].Percent, rows[1].TotalWrittenText));
        Assert.Equal("5 MB/s", rows[2].ReadText);

        Assert.Equal(("a", "900 MB/s"), (Assert.Single(DiskActivityReport.CreateAt(slices[0], totals)).Name, DiskActivityReport.CreateAt(slices[0], totals)[0].WrittenText));
        Assert.Empty(DiskActivityReport.CreateNow([], new Dictionary<string, ProgramTraffic>(), TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task Panel_ShowsNowAChosenSecondAndTheTotals()
    {
        var reader = new FakeReader();
        var panel = new DiskActivityPanel(reader, new FileWritePanel(new FakeFiles()), TimeSpan.FromHours(1));
        Assert.Equal("Midiendo…", panel.Empty);
        await panel.SampleAsync();
        await panel.SampleAsync();
        await panel.SampleAsync();
        Assert.Equal(2, panel.Slices.Count);
        Assert.StartsWith("Ahora mismo · El disco escribe 1 MB/s", panel.Title);
        var copy = panel.Items[0];
        Assert.Equal(("copia", "3 MB/s", "6 MB"), (copy.Row.Name, copy.Row.WrittenText, copy.Row.TotalWrittenText));

        panel.SelectedItem = copy;
        await panel.SampleAsync();
        Assert.Same(copy, panel.SelectedItem);
        panel.Moment = panel.Slices[0];
        Assert.Contains("El disco escribía 1 MB/s", panel.Title);
        Assert.Contains("copia\t3 MB/s", panel.Text);

        panel.ShowAllCommand.Execute(null);
        Assert.Equal((null, null, null), (panel.Moment, panel.Program, panel.SelectedItem));
        panel.ForgetCommand.Execute(null);
        Assert.Empty(panel.Items);
        await panel.SampleAsync();
        Assert.Equal("3 MB", panel.Items[0].Row.TotalWrittenText);
    }

    [Fact]
    public async Task Panel_SaysWhatIsMissing()
    {
        var reader = new FakeReader { Programs = false };
        var panel = new DiskActivityPanel(reader, new FileWritePanel(new FakeFiles()), TimeSpan.FromHours(1));
        await panel.SampleAsync();
        Assert.Contains("No se sabe qué programa escribe", panel.Notice);
        (reader.Programs, reader.Disk) = (true, false);
        await panel.SampleAsync();
        Assert.Contains("no dice cuánto escribe el disco", panel.Notice);
        reader.Fails = true;
        await panel.SampleAsync();
        Assert.Contains("roto", panel.Notice);
        (reader.Fails, reader.Disk) = (false, true);
        await panel.SampleAsync();
        Assert.Equal("", panel.Notice);
    }

    [Fact]
    public Task Panel_OnlyMeasuresWhileItIsSeen() => OneThread.RunAsync(async () =>
    {
        var reader = new FakeReader();
        var panel = new DiskActivityPanel(reader, new FileWritePanel(new FakeFiles()), TimeSpan.FromMilliseconds(10));
        Assert.Equal(0, reader.Count);
        panel.Watch(true);
        while (reader.Count < 3)
        {
            await Task.Delay(5);
        }

        panel.Watch(false);
        await Task.Delay(50);
        var seen = reader.Count;
        await Task.Delay(100);
        Assert.Equal(seen, reader.Count);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_CountsWhatThisProgramWrites()
    {
        var reader = new DiskActivityReader();
        long Own(DiskReading reading) => reading.Programs!.Single(item => item.Id == Environment.ProcessId).Written;
        var path = Path.Combine(Path.GetTempPath(), $"WinMessages-{Guid.NewGuid():N}.tmp");
        try
        {
            var before = reader.Read();
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
            {
                var block = new byte[Megabyte];
                for (var index = 0; index < 20; index++)
                {
                    file.Write(block);
                }

                file.Flush(flushToDisk: true);
            }

            var after = reader.Read();

            // Otras pruebas pueden escribir algo a la vez.
            Assert.InRange(Own(after) - Own(before), 20 * Megabyte, 60 * Megabyte);
            Assert.True(after.Disk!.Value.Written - before.Disk!.Value.Written >= 20 * Megabyte);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static DiskReading At(double seconds, long read, long written, params PagingCounter[] programs) => new(Origin.AddSeconds(seconds), (read, written), programs);

    private static PagingCounter Program(int id, string name, long read, long written, double start = -100) =>
        new(id, Origin.AddSeconds(start).ToFileTimeUtc(), name, 0, 0, Read: read, Written: written);

    /// <summary>Cada segundo, un programa pide escribir 3 MB y el disco escribe 1.</summary>
    private sealed class FakeReader : IDiskActivityReader
    {
        private readonly DateTime start = DateTime.UtcNow.AddMinutes(-1);

        public int Count { get; private set; }

        public bool Programs { get; set; } = true;

        public bool Disk { get; set; } = true;

        public bool Fails { get; set; }

        public DiskReading Read()
        {
            Count++;
            return Fails ? throw new InvalidOperationException("roto")
                : new(start.AddSeconds(Count), Disk ? (0, Count * Megabyte) : null, Programs ? [new(5, 0, "copia", 0, 0, Written: Count * 3 * Megabyte)] : null);
        }
    }
}
