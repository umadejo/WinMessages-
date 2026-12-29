using WinMessages.App;

namespace WinMessages.Core.Tests;

public class TemperatureTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Disk_TakesTheFirstSensorAndTheWarningLimit()
    {
        var item = TemperatureParser.ReadDisk("Disco", DiskAnswer(84, 36, 54, short.MinValue, 38))!;
        Assert.Equal((36, 84), (item.Value, item.Limit));
        Assert.Equal([54, 38], item.Others!);
        Assert.Equal(TemperatureKind.Disk, item.Kind);
    }

    [Fact]
    public void Disk_SaysNothingWhenTheSensorDoesNotAnswer()
    {
        Assert.Null(TemperatureParser.ReadDisk("Disco", DiskAnswer(84)));
        Assert.Null(TemperatureParser.ReadDisk("Disco", DiskAnswer(84, short.MinValue, 50)));
        Assert.Null(TemperatureParser.ReadDisk("Disco", DiskAnswer(84, 0)));
        Assert.Null(TemperatureParser.ReadDisk("Disco", []));
        Assert.Null(TemperatureParser.ReadDisk("Disco", DiskAnswer(0, 40))!.Limit);
    }

    [Fact]
    public void Disk_SurvivesDamagedAnswers()
    {
        var random = new Random(1);
        for (var round = 0; round < 5000; round++)
        {
            var data = new byte[random.Next(0, 80)];
            random.NextBytes(data);
            _ = TemperatureParser.ReadDisk("Disco", data);
            _ = TemperatureParser.ReadGpu("Gráfica", data, data);
        }
    }

    [Fact]
    public void Gpu_ReadsTenthsOfADegree()
    {
        var (data, limits) = (new byte[TemperatureParser.GpuSize], new byte[TemperatureParser.GpuLimitsSize]);
        Assert.Null(TemperatureParser.ReadGpu("Gráfica", data, limits));
        BitConverter.TryWriteBytes(data.AsSpan(56), 411);
        BitConverter.TryWriteBytes(limits.AsSpan(32), 830);
        Assert.Equal(new Temperature("Gráfica", 41.1, 83, Kind: TemperatureKind.Gpu), TemperatureParser.ReadGpu("Gráfica", data, limits));
        Assert.Null(TemperatureParser.ReadGpu("Gráfica", data, [])!.Limit);
    }

    [Fact]
    public void Names_AreCleanAndDifferent()
    {
        var items = Temperature.Clean([new("Disco\u001b[31m A|B\t", 1), new("disco x", 2), new("Disco X", 3), new(" ", 4)]);
        Assert.Equal(4, items.Select(item => item.Name.ToUpperInvariant()).Distinct().Count());
        Assert.All(items, item => Assert.DoesNotMatch(@"[|\t\u001b]", item.Name));
        Assert.Equal("Disco X (2)", items[2].Name);
        Assert.Equal("(sin nombre)", items[3].Name);
    }

    [Fact]
    public void History_RoundTrips()
    {
        var sample = Sample(Now, ("Gráfica", 41.1), ("Disco (2)", -3));
        var read = TemperatureHistory.Parse(TemperatureHistory.Format(sample))!;
        Assert.Equal((sample.Time, DateTimeKind.Utc), (read.Time, read.Time.Kind));
        Assert.Equal(sample.Items, read.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-12-28T10:00:00Z")]
    [InlineData("2026-12-28T10:00:00Z\tDisco")]
    [InlineData("2026-12-28T10:00:00Z\tDisco|")]
    [InlineData("2026-12-28T10:00:00Z\tDisco|900")]
    [InlineData("2026-12-28T10:00:00Z\tDisco|NaN")]
    [InlineData("2026-12-28T10:00:00Z\tDisco|40|1")]
    [InlineData("ayer\tDisco|40")]
    public void History_IgnoresDamagedLines(string line) => Assert.Null(TemperatureHistory.Parse(line));

    [Fact]
    public void Store_KeepsBothHistoriesApartAndClearsThemTogether()
    {
        var folder = Directory.CreateTempSubdirectory("WinMessages-test-").FullName;
        try
        {
            var store = new HistoryStore(folder);
            store.Add(Sample(Now.AddDays(-9), ("Disco", 30)));
            store.Add(Sample(Now, ("Disco", 40)));
            store.Add(new ResourceSample(Now, 1, 1, 2, []));
            Assert.Equal(40, Assert.Single(store.LoadTemperatures(Now.AddDays(-20))).Items[0].Value);
            Assert.Single(store.Load(Now.AddDays(-20)));

            File.WriteAllText(Path.Combine(folder, "temperaturas-mias.txt"), "ajeno");
            store.Clear();
            Assert.Equal(["temperaturas-mias.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Recorder_WritesNothingWithoutTemperatures()
    {
        var folder = Directory.CreateTempSubdirectory("WinMessages-test-").FullName;
        try
        {
            var fake = new FakeSystem { Next = Sample(Now) };
            ResourceRecorder.RecordTemperatures(fake, new HistoryStore(folder));
            Assert.Empty(Directory.GetFiles(folder));
            fake.Next = Sample(Now, ("Disco", 40));
            ResourceRecorder.RecordTemperatures(fake, new HistoryStore(folder));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Report_GivesAverageMaximumAndMinimum()
    {
        var now = new TemperatureSample(Now, [new("Disco", 50, 84, [60], TemperatureKind.Disk)]);
        var row = Assert.Single(TemperatureReport.Create([Sample(Now.AddHours(-2), ("Disco", 30)), Sample(Now.AddHours(-1), ("Disco", 70)), now], now));
        Assert.Equal((50, 50, 70, 30, 84), (row.Current!.Value, row.Average, row.Max, row.Min, row.Limit!.Value));
        Assert.Equal(("50 °C", "Por debajo de su límite", "60 °C"), (row.CurrentText, row.StatusText, row.OthersText));
        Assert.Equal("Disco", row.KindText);
    }

    [Fact]
    public void Report_DoesNotLetManyReadingsTogetherWeighMore()
    {
        // Una hora a 30 grados, anotada cada 5 minutos, y después 5 minutos a 60 leídos cada 5 segundos.
        var start = Now.AddHours(-1);
        List<TemperatureSample> samples =
        [
            .. Enumerable.Range(0, 11).Select(index => Sample(start.AddMinutes(5 * index), ("Disco", 30))),
            .. Enumerable.Range(0, 60).Select(index => Sample(start.AddMinutes(55).AddSeconds(5 * index), ("Disco", 60))),
        ];
        Assert.Equal(32.5, TemperatureReport.Create(samples, samples[^1])[0].Average, 3);
    }

    [Fact]
    public void Report_KeepsComponentsThatNoLongerAnswer()
    {
        var now = Sample(Now, ("Gráfica", 41));
        var rows = TemperatureReport.Create([Sample(Now.AddHours(-1), ("Disco", 30)), now], now);
        Assert.Equal(["Gráfica", "Disco"], rows.Select(row => row.Name));
        Assert.Equal(("Sin lectura", "30 °C"), (rows[1].CurrentText, rows[1].MaxText));
    }

    [Theory]
    [InlineData(50, 60, false, "Por debajo de su límite")]
    [InlineData(74, 74, true, "Cerca de su límite")]
    [InlineData(84, 84, true, "Ha llegado a su límite")]
    [InlineData(50, 85, true, "Llegó a su límite en este periodo")]
    public void Report_WarnsNearTheLimit(double current, double max, bool isWarning, string expected)
    {
        var row = new TemperatureRow("Disco", current, 50, max, 30, 84, []);
        Assert.Equal((isWarning, expected), (row.IsWarning, row.StatusText));
        Assert.Equal((false, "", "No lo dice"), (row with { Limit = null }) is var other ? (other.IsWarning, other.StatusText, other.LimitText) : default);
    }

    [Fact]
    public void Scale_DoesNotExaggerateSmallChanges()
    {
        Assert.Equal((40, 60), TemperatureReport.GetScale([new(Now, 41), new(Now, 42)]));
        Assert.Equal((30, 80), TemperatureReport.GetScale([new(Now, 36), new(Now, 71)]));
        Assert.Equal((40, 60), TemperatureReport.GetScale([new(Now, 40)]));
    }

    [Fact]
    public async Task Panel_AccumulatesReadingsWithoutLosingTheSelection()
    {
        var fake = new FakeSystem { Next = Sample(Now, ("Gráfica", 40), ("Disco", 30)) };
        var panel = Panel(fake);
        await panel.SampleAsync();
        Assert.Empty(panel.Items);

        await panel.OpenAsync();
        Assert.Null(panel.Period.Days);
        Assert.Equal("Gráfica", panel.SelectedItem!.Row.Name);
        var item = panel.SelectedItem = panel.Items[1];

        fake.Next = Sample(Now.AddSeconds(5), ("Gráfica", 41), ("Disco", 40));
        await panel.SampleAsync();
        Assert.Same(item, panel.SelectedItem);
        Assert.Equal((40, 35, 40, 30), (item.Row.Current!.Value, item.Row.Average, item.Row.Max, item.Row.Min));
        Assert.Equal([30, 40], panel.Points.Select(point => point.Value));

        // Una lectura que no es más reciente no se cuenta dos veces.
        await panel.SampleAsync();
        Assert.Equal(2, panel.Points.Count);

        // Si falla una, se conserva lo anterior.
        fake.Fails = true;
        await panel.SampleAsync();
        Assert.Equal(40, item.Row.Current);
    }

    [Fact]
    public async Task Panel_StartsWithTheHistoryAndAddsTheReadings()
    {
        var fake = new FakeSystem
        {
            Next = Sample(Now, ("Disco", 40)),
            History = [Sample(Now.AddDays(-3), ("Disco", 80)), Sample(Now.AddHours(-2), ("Disco", 60))],
        };
        var panel = Panel(fake);
        await panel.OpenAsync();
        Assert.Equal(1, panel.Period.Days);
        Assert.Equal((60, 40), (panel.Items[0].Row.Max, panel.Items[0].Row.Min));
        panel.Period = panel.Periods[2];
        Assert.Equal(80, panel.Items[0].Row.Max);
        panel.Period = panel.Periods[0];
        Assert.Equal(40, panel.Items[0].Row.Max);
        Assert.Contains("Guardadas: 2", panel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("procesador", panel.Text);
    }

    [Fact]
    public Task Panel_ReadsOnlyWhileVisible() => OneThread.RunAsync(async () =>
    {
        var fake = new FakeSystem { Moves = true, Next = Sample(Now, ("Disco", 40)) };
        var panel = new TemperaturePanel(fake, fake, fake, isAllowed: true, TimeSpan.FromMilliseconds(5));
        await panel.OpenAsync();
        panel.Watch(true);
        panel.Watch(true);
        for (var wait = 0; wait < 400 && fake.Reads < 4; wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(fake.Reads >= 4);
        panel.Watch(false);
        await Task.Delay(100);
        var reads = fake.Reads;
        await Task.Delay(100);
        Assert.Equal(reads, fake.Reads);
    });

    [Fact]
    public Task Panel_RecordsOnlyAfterConfirmingAndNeverElevated() => OneThread.RunAsync(async () =>
    {
        var fake = new FakeSystem { Next = Sample(Now, ("Disco", 40)) };
        var panel = Panel(fake);
        var changes = 0;
        panel.RecorderChanged += () => changes++;
        await panel.OpenAsync();
        await panel.ToggleRecorderAsync();
        Assert.Equal((0, 0), (fake.Changes, changes));

        var question = "";
        panel.Confirm = (_, text) => (question = text).Length > 0;
        await panel.ToggleRecorderAsync();
        Assert.Equal((1, 1), (fake.Changes, changes));
        Assert.Contains("temperatura", question);
        Assert.StartsWith("Desactivar", panel.RecordLabel);

        var elevated = new TemperaturePanel(fake, fake, fake, isAllowed: false, TimeSpan.FromHours(1)) { Confirm = (_, _) => true };
        await elevated.OpenAsync();
        await elevated.ToggleRecorderAsync();
        Assert.Equal(1, fake.Changes);
        Assert.NotEmpty(elevated.Items);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_AsksThisComputer()
    {
        // Una máquina virtual puede no dar ninguna.
        var sample = new TemperatureReader().Read();
        Assert.All(sample.Items, item => Assert.True(Temperature.IsPossible(item.Value)));
        Assert.Equal(sample.Items.Count, sample.Items.Select(item => item.Name).Distinct().Count());
    }

    private static TemperaturePanel Panel(FakeSystem fake) => new(fake, fake, fake, isAllowed: true, TimeSpan.FromHours(1));

    private static TemperatureSample Sample(DateTime time, params (string Name, double Value)[] items) =>
        new(time, [.. items.Select(item => new Temperature(item.Name, item.Value))]);

    private static byte[] DiskAnswer(short limit, params short[] sensors)
    {
        var data = new byte[24 + (16 * sensors.Length)];
        BitConverter.TryWriteBytes(data.AsSpan(10), limit);
        BitConverter.TryWriteBytes(data.AsSpan(12), (ushort)sensors.Length);
        for (var index = 0; index < sensors.Length; index++)
        {
            BitConverter.TryWriteBytes(data.AsSpan(24 + (index * 16) + 2), sensors[index]);
        }

        return data;
    }

    private sealed class FakeSystem : ITemperatureReader, IHistoryStore, IRecorderTask
    {
        private RecorderState state = RecorderState.Off;

        public required TemperatureSample Next { get; set; }

        public IReadOnlyList<TemperatureSample> History { get; set; } = [];

        public bool Fails { get; set; }

        /// <summary>Cada lectura es más reciente que la anterior.</summary>
        public bool Moves { get; set; }

        public int Reads { get; private set; }

        public int Changes { get; private set; }

        public TemperatureSample Read()
        {
            Reads++;
            return Fails ? throw new IOException("roto") : Moves ? Next with { Time = Now.AddSeconds(Reads) } : Next;
        }

        public IReadOnlyList<ResourceSample> Load(DateTime since) => [];

        public IReadOnlyList<TemperatureSample> LoadTemperatures(DateTime since) => History;

        public void Clear() => Changes++;

        RecorderState IRecorderTask.Read() => state;

        public void TurnOn() => (state, Changes) = (RecorderState.On, Changes + 1);

        public void TurnOff() => (state, Changes) = (RecorderState.Off, Changes + 1);
    }
}
