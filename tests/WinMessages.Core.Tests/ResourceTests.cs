using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ResourceTests
{
    private const long Second = TimeSpan.TicksPerSecond;
    private const long Gigabyte = 1L << 30;

    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    private static readonly long New = Now.AddSeconds(1).ToFileTimeUtc();

    [Fact]
    public void Sample_MeasuresTheWholeProcessorAndJoinsProcesses()
    {
        var before = Reading(Now, 0, new(1, 5, "chrome", 100 * Second, 10), new(2, 5, "chrome", 0, 20));
        var after = Reading(Now.AddSeconds(10), 20 * Second, new(1, 5, "chrome", 104 * Second, 10), new(2, 5, "Chrome", 6 * Second, 20), new(3, Now.AddSeconds(5).ToFileTimeUtc(), "nuevo", 2 * Second, 5));
        var sample = ResourceSample.Create(before, after);

        // 4 núcleos durante 10 segundos: 40 segundos disponibles.
        Assert.Equal(50, sample.Cpu, 6);
        Assert.Equal(("chrome", 25d, 30L, 2), sample.Processes.Select(use => (use.Name, use.Cpu, use.Memory, use.Count)).First());
        Assert.Equal(5, sample.Processes.Single(use => use.Name == "nuevo").Cpu, 6);
    }

    [Fact]
    public void Sample_DoesNotMixProcessesThatReuseTheNumber()
    {
        var sample = ResourceSample.Create(Reading(Now, 0, new ProcessCounter(1, 5, "viejo", 900 * Second, 1)), Reading(Now.AddSeconds(10), 0, new ProcessCounter(1, Now.AddSeconds(2).ToFileTimeUtc(), "nuevo", 4 * Second, 1)));
        Assert.Equal(10, Assert.Single(sample.Processes).Cpu, 6);
    }

    [Fact]
    public void Sample_DoesNotInventAPeakIfThePreviousReadingIsIncomplete()
    {
        // Lleva horas abierto, pero falta en la lectura anterior.
        var old = new ProcessCounter(1, Now.AddHours(-5).ToFileTimeUtc(), "chrome", 9000 * Second, 1);
        Assert.Equal(0, Assert.Single(ResourceSample.Create(Reading(Now, 0), Reading(Now.AddSeconds(10), 0, old)).Processes).Cpu);
    }

    [Theory]
    [InlineData(0, 4, false)]
    [InlineData(300, 4, true)]
    [InlineData(300, 8, false)]
    [InlineData(3600, 4, false)]
    [InlineData(-300, 4, false)]
    public void Sample_OnlyComparesNearbyReadings(int seconds, int cores, bool expected) =>
        Assert.Equal(expected, ResourceSample.CanCompare(Reading(Now, 0), Reading(Now.AddSeconds(seconds), 0) with { Cores = cores }));

    [Fact]
    public void Sample_KeepsTheTopOfBothLists()
    {
        var before = Reading(Now, 0);
        ProcessCounter[] processes = [new(1, New, "a", 9 * Second, 1), new(2, New, "b", 1 * Second, 900), new(3, New, "c", 2 * Second, 2)];
        Assert.Equal(["a", "b"], ResourceSample.Create(before, Reading(Now.AddSeconds(10), 0, processes), 1).Processes.Select(use => use.Name).Order());
    }

    [Fact]
    public void History_RoundTrips()
    {
        var sample = Sample(Now, ("chrome", 12.34, 5 * Gigabyte), ("dwm", 0, 3));
        var read = ResourceHistory.Parse(ResourceHistory.Format(sample))!;
        Assert.Equal((sample.Time, DateTimeKind.Utc, sample.Cpu, sample.UsedMemory, sample.TotalMemory), (read.Time, read.Time.Kind, read.Cpu, read.UsedMemory, read.TotalMemory));
        Assert.Equal(sample.Processes, read.Processes);
    }

    [Fact]
    public void History_CleansNamesThatWouldBreakTheFile()
    {
        var read = ResourceHistory.Parse(ResourceHistory.Format(Sample(Now, ("a|b\tc\nd\u001b[31m", 1, 2))))!;
        var name = Assert.Single(read.Processes).Name;
        Assert.DoesNotContain(name, character => character == '|' || char.IsControl(character));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hola")]
    [InlineData("2026-12-28T10:00:00Z\t5\t1")]
    [InlineData("2026-12-28T10:00:00Z\tNaN\t1\t2")]
    [InlineData("2026-12-28T10:00:00Z\t101\t1\t2")]
    [InlineData("2026-12-28T10:00:00Z\t5\t3\t2")]
    [InlineData("2026-12-28T10:00:00Z\t5\t0\t0")]
    [InlineData("2026-12-28T10:00:00Z\t5\t-1\t2")]
    [InlineData("2026-12-28T10:00:00Z\t5\t1\t2\tchrome|1|2")]
    [InlineData("2026-12-28T10:00:00Z\t5\t1\t2\tchrome|1|2|99999999999")]
    [InlineData("2026-13-28T10:00:00Z\t5\t1\t2")]
    public void History_IgnoresDamagedLines(string line) => Assert.Null(ResourceHistory.Parse(line));

    [Theory]
    [InlineData("recursos-2026-12-28.txt", true)]
    [InlineData("recursos-2026-13-28.txt", false)]
    [InlineData("recursos-2026-12-28.txt.bak", false)]
    [InlineData("mis-recursos-2026-12-28.txt", false)]
    [InlineData("notas.txt", false)]
    public void History_RecognizesOnlyItsFiles(string name, bool expected) => Assert.Equal(expected, ResourceHistory.ReadDay(name) is not null);

    [Fact]
    public void Store_KeepsSevenDaysAndLeavesOtherFilesAlone() => InFolder(folder =>
    {
        var store = new HistoryStore(folder);
        Assert.Empty(store.Load(Now.AddDays(-7)));
        for (var day = 12; day >= 0; day--)
        {
            store.Add(Sample(Now.AddDays(-day), ("chrome", 1, 1)));
        }

        File.WriteAllText(Path.Combine(folder, "notas.txt"), "mío");
        Assert.Equal(8, store.Load(Now.AddDays(-7)).Count);
        Assert.Equal(8, Directory.GetFiles(folder, "recursos-*").Length);

        store.SaveState(Reading(Now, 1));
        store.Clear();
        Assert.Equal(["notas.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
        store.Clear();
    });

    [Fact]
    public void Store_SurvivesAHalfWrittenLine() => InFolder(folder =>
    {
        var store = new HistoryStore(folder);
        store.Add(Sample(Now, ("chrome", 1, 1)));
        File.AppendAllText(Path.Combine(folder, ResourceHistory.FileName(Now)), "\n2026-12-28T10:0");
        store.Add(Sample(Now.AddMinutes(5), ("chrome", 1, 1)));
        Assert.Equal(2, store.Load(Now.AddDays(-1)).Count);
    });

    [Fact]
    public void Recorder_ComparesWithThePreviousRun() => InFolder(folder =>
    {
        var store = new HistoryStore(folder);
        var reader = new FakeReader(
            Reading(Now, 0, new ProcessCounter(1, 5, "chrome", 0, 7)),
            Reading(Now.AddSeconds(1), 0, new ProcessCounter(1, 5, "chrome", 0, 7)),
            Reading(Now.AddSeconds(301), 600 * Second, new ProcessCounter(1, 5, "chrome", 120 * Second, 7)));
        ResourceRecorder.Record(reader, store, TimeSpan.Zero);
        ResourceRecorder.Record(reader, store, TimeSpan.Zero);

        var last = store.Load(Now.AddDays(-1))[^1];
        Assert.Equal((50, 10), (last.Cpu, Assert.Single(last.Processes).Cpu));
        Assert.Equal(0, reader.Left);
    });

    [Theory]
    [InlineData("")]
    [InlineData("a\tb\tc")]
    [InlineData("99999999999999999999\t1\t1")]
    [InlineData("9223372036854775807\t1\t1")]
    public void Store_IgnoresADamagedState(string text) => InFolder(folder =>
    {
        File.WriteAllText(Path.Combine(folder, "ultima-lectura.txt"), text);
        Assert.Null(new HistoryStore(folder).LoadState());
    });

    [Fact]
    public void Report_AveragesOverThePeriod()
    {
        var rows = ResourceReport.Create([Sample(Now, ("a", 10, 100), ("b", 2, 900)), Sample(Now.AddMinutes(5), ("b", 4, 500))]);
        Assert.Equal([("a", 5d, 100d, 10d, 1d), ("b", 3d, 700d, 4d, 0.6)], rows.Select(row => (row.Name, row.Cpu, row.Memory, row.MaxCpu!.Value, Math.Round(row.CpuShare, 6))));
        Assert.Empty(ResourceReport.Create([]));
    }

    [Theory]
    [InlineData(0, "0,0 %")]
    [InlineData(0.04, "< 0,1 %")]
    [InlineData(7.25, "7,3 %")]
    [InlineData(55.4, "55 %")]
    public void Report_FormatsPercentages(double value, string expected) => Assert.Equal(expected, ResourceReport.Percent(value));

    [Fact]
    public void Series_BreakWhereThereIsNoData()
    {
        ResourceSample[] samples =
        [
            Sample(Now, ("a", 1, 1)), Sample(Now.AddMinutes(5), ("a", 2, 1)), Sample(Now.AddMinutes(10), ("b", 1, 1)),
            Sample(Now.AddMinutes(15), ("a", 3, 1)), Sample(Now.AddMinutes(60), ("a", 4, 1)),
        ];
        Assert.Equal([2, 1, 1], ResourceSeries.Create(samples, sample => ResourceSeries.Find(sample, "A")?.Cpu).Select(part => part.Count));
        Assert.Equal([4, 1], ResourceSeries.Create(samples, sample => sample.Cpu).Select(part => part.Count));
        Assert.Equal([2, 1], ResourceSeries.Create(samples, sample => sample.Cpu, TimeSpan.FromMinutes(10)).Select(part => part.Count));
        Assert.Empty(ResourceSeries.Create([], sample => sample.Cpu));
    }

    [Theory]
    [InlineData(-100, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(500, 2)]
    public void Series_FindTheNearestSample(int minutes, int expected)
    {
        ResourceSample[] samples = [Sample(Now), Sample(Now.AddMinutes(5)), Sample(Now.AddMinutes(10))];
        Assert.Equal(expected, ResourceSeries.FindNearest(samples, Now.AddMinutes(minutes)));
        Assert.Equal(-1, ResourceSeries.FindNearest((ResourceSample[])[], Now));
    }

    [Fact]
    public async Task Panel_ShowsNowWithoutHistoryAndOffersToRecord()
    {
        var fake = new FakeSystem();
        var panel = Panel(fake);
        var refreshed = 0;
        panel.RecordCommand.CanExecuteChanged += (_, _) => refreshed = panel.RecordCommand.CanExecute(null) ? refreshed + 1 : refreshed;
        await panel.OpenAsync();
        Assert.Null(panel.Period.Days);
        Assert.Equal("chrome", panel.Rows[0].Name);
        Assert.False(panel.ShowsChart);
        Assert.StartsWith("Activar", panel.RecordLabel);
        Assert.True(refreshed > 0);
        Assert.False(panel.ClearCommand.CanExecute(null));

        panel.Period = panel.Periods[2];
        Assert.Empty(panel.Rows);
        Assert.Contains("Activar registro", panel.Empty);
    }

    [Fact]
    public async Task Panel_KeepsTheProgramWhileChoosingMoments()
    {
        var fake = new FakeSystem { History = [Sample(Now.AddDays(-3), ("viejo", 50, 1)), Sample(Now.AddHours(-2), ("a", 5, 1), ("b", 1, 1)), Sample(Now.AddHours(-1), ("b", 9, 1))] };
        var panel = Panel(fake);
        await panel.OpenAsync();

        // Se abre en directo aunque haya historial.
        Assert.True(panel.ShowsLive);
        panel.Period = panel.Periods[1];
        Assert.False(panel.ShowsLive);
        Assert.Equal(["b", "a"], panel.Rows.Select(row => row.Name));
        Assert.True(panel.ShowsPeriod);

        panel.SelectedRow = panel.Rows[1];
        panel.Moment = panel.Samples[1];
        Assert.Equal(["b"], panel.Rows.Select(row => row.Name));
        Assert.Equal(("a", null, false), (panel.Program, panel.SelectedRow, panel.ShowsPeriod));

        // Al actualizar siguen el momento y el programa, aunque las muestras sean otras.
        fake.History = [.. fake.History.Select(sample => sample with { })];
        await panel.RefreshAsync();
        Assert.Same(panel.Samples[1], panel.Moment);

        panel.ShowAllCommand.Execute(null);
        Assert.Equal((null, null, 2), (panel.Program, panel.Moment, panel.Rows.Count));
        panel.Period = panel.Periods[2];
        Assert.Equal("viejo", panel.Rows[0].Name);
    }

    [Fact]
    public async Task Panel_OnlyChangesAfterConfirming()
    {
        var fake = new FakeSystem { History = [Sample(Now.AddHours(-1), ("a", 1, 1))] };
        var panel = Panel(fake);
        await panel.OpenAsync();
        await panel.ToggleRecorderAsync();
        await panel.ClearAsync();
        Assert.Empty(fake.Changes);

        var questions = new List<string>();
        panel.Confirm = (_, text) =>
        {
            questions.Add(text);
            return true;
        };
        await panel.ToggleRecorderAsync();
        Assert.StartsWith("Desactivar", panel.RecordLabel);
        await panel.ToggleRecorderAsync();
        await panel.ClearAsync();
        Assert.Equal(["on", "off", "clear"], fake.Changes);
        Assert.Contains("sin ventana", questions[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("guardadas: 1", questions[2]);
        Assert.Equal("Historial borrado.", panel.Message);
    }

    [Fact]
    public async Task Panel_NeverChangesAnythingElevated()
    {
        var fake = new FakeSystem { History = [Sample(Now.AddHours(-1), ("a", 1, 1))] };
        var panel = Panel(fake, isAllowed: false);
        panel.Confirm = (_, _) => true;
        await panel.OpenAsync();
        Assert.False(panel.RecordCommand.CanExecute(null) || panel.ClearCommand.CanExecute(null));
        await panel.ToggleRecorderAsync();
        await panel.ClearAsync();
        Assert.Empty(fake.Changes);
        Assert.Contains("administrador", panel.Message);
    }

    [Fact]
    public async Task Panel_ShowsNowEvenIfTheRestFails()
    {
        var panel = Panel(new FakeSystem { Fails = true });
        panel.Confirm = (_, _) => true;
        await panel.OpenAsync();
        Assert.NotEmpty(panel.Rows);
        Assert.Contains("roto", panel.Message);
        Assert.False(panel.RecordCommand.CanExecute(null));
    }

    [Fact]
    public async Task Panel_ExplainsAFailedChange()
    {
        var fake = new FakeSystem();
        var panel = Panel(fake);
        panel.Confirm = (_, _) => true;
        await panel.OpenAsync();
        fake.Fails = true;
        await panel.ToggleRecorderAsync();
        Assert.Contains("roto", panel.Message);
        Assert.True(panel.RecordCommand.CanExecute(null));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_MeasuresThisComputer()
    {
        var reader = new ResourceReader();
        var first = reader.Read();
        Thread.Sleep(600);
        var sample = ResourceSample.Create(first, reader.Read());
        Assert.InRange(sample.Cpu, 0, 100);
        Assert.InRange(sample.UsedMemory, 1, sample.TotalMemory);
        Assert.Contains(sample.Processes, use => use.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase) && use.Count > 1);
        Assert.InRange(Math.Abs((DateTime.UtcNow - sample.Time).TotalMinutes), 0, 1);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Task_CanBeReadWithoutChangingIt() => Assert.True(Enum.IsDefined(RecorderTask.ForJournal().Read()));

    [Fact]
    public async Task Panel_StopsTheLiveBarsInOtherPeriods()
    {
        var reader = new CountingLoad();
        var fake = new FakeSystem();
        var panel = new ResourcePanel(fake, fake, fake, new LoadPanel(reader, TimeSpan.FromMilliseconds(10)), new CachePanel(new CacheClient(new Elevation())), true, TimeSpan.Zero);
        panel.Watch(true);
        await WaitAsync(1);
        panel.Period = panel.Periods[1];
        await Task.Delay(100);
        var reads = reader.Reads;
        await Task.Delay(100);
        Assert.Equal(reads, reader.Reads);

        panel.Period = panel.Periods[0];
        await WaitAsync(reads + 1);
        panel.Watch(false);

        async Task WaitAsync(int count)
        {
            for (var wait = 0; reader.Reads < count && wait < 500; wait++)
            {
                await Task.Delay(10);
            }

            Assert.True(reader.Reads >= count);
        }
    }

    private static ResourcePanel Panel(FakeSystem fake, bool isAllowed = true) =>
        new(fake, fake, fake, new LoadPanel(new CountingLoad(), TimeSpan.FromHours(1)), new CachePanel(new CacheClient(new Elevation())), isAllowed, TimeSpan.Zero);

    private static ProcessReading Reading(DateTime time, long idle, params ProcessCounter[] processes) => new(time, 4, 8 * Gigabyte, 16 * Gigabyte, idle, processes);

    private static ResourceSample Sample(DateTime time, params (string Name, double Cpu, long Memory)[] uses) =>
        new(time, 20, 8 * Gigabyte, 16 * Gigabyte, [.. uses.Select(use => new ProcessUse(use.Name, use.Cpu, use.Memory, 1))]);

    private static void InFolder(Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("WinMessages-test-").FullName;
        try
        {
            test(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    internal static async Task AskEverythingAsync(Func<string, string, bool> confirm)
    {
        var panel = Panel(new FakeSystem { History = [Sample(Now.AddHours(-1), ("a", 1, 1))] });
        panel.Confirm = confirm;
        await panel.OpenAsync();
        await panel.ToggleRecorderAsync();
        await panel.ClearAsync();
        panel.Confirm = (_, _) => true;
        await panel.ToggleRecorderAsync();
        panel.Confirm = confirm;
        await panel.ToggleRecorderAsync();
    }

    private sealed class CountingLoad : ILoadReader
    {
        private int reads;

        public int Reads => Volatile.Read(ref reads);

        public LoadReading Read() => new(Interlocked.Increment(ref reads) * Second, [new(0, 0, 0, 0)], new(1, 1, 1, 0, 0));
    }

    private sealed class FakeReader(params ProcessReading[] readings) : IResourceReader
    {
        private int next;

        public int Left => readings.Length - next;

        public ProcessReading Read() => readings[next++];
    }

    private sealed class FakeSystem : IResourceReader, IHistoryStore, IRecorderTask
    {
        private RecorderState state = RecorderState.Off;
        private bool isSecond;

        public IReadOnlyList<ResourceSample> History { get; set; } = [];

        public bool Fails { get; set; }

        public List<string> Changes { get; } = [];

        public ProcessReading Read()
        {
            var reading = Reading(isSecond ? Now : Now.AddSeconds(-1), 0, new(1, 1, "chrome", isSecond ? Second : 0, 5), new(2, 1, "dwm", 0, 9));
            isSecond = !isSecond;
            return reading;
        }

        public IReadOnlyList<ResourceSample> Load(DateTime since) => Fails ? throw new IOException("roto") : History;

        public IReadOnlyList<TemperatureSample> LoadTemperatures(DateTime since) => [];

        public void Clear()
        {
            Changes.Add("clear");
            History = [];
        }

        RecorderState IRecorderTask.Read() => Fails ? throw new IOException("roto") : state;

        public void TurnOn() => Change("on", RecorderState.On);

        public void TurnOff() => Change("off", RecorderState.Off);

        private void Change(string name, RecorderState next)
        {
            if (Fails)
            {
                throw new IOException("roto");
            }

            Changes.Add(name);
            state = next;
        }
    }
}
