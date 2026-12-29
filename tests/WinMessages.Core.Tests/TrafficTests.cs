using WinMessages.App;

namespace WinMessages.Core.Tests;

public class TrafficTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(@"\device\harddiskvolume3\program files\navegador\navegador.exe", "navegador")]
    [InlineData(@"\device\harddiskvolume3\juegos\Juego.EXE", "Juego")]
    [InlineData("Empresa.Programa_8wekyb3d8bbwe", "Empresa.Programa")]
    [InlineData("con_guion", "con_guion")]
    [InlineData("System", "System (Windows)")]
    [InlineData("", "(sin identificar)")]
    [InlineData(null, "(sin identificar)")]
    [InlineData(@"\device\x\.exe", "(sin identificar)")]
    public void Name_IsShort(string? id, string expected) => Assert.Equal(expected, TrafficReport.NameOf(id));

    [Fact]
    public void Name_IsCleanBecauseAnyProgramChoosesIt()
    {
        Assert.DoesNotMatch(@"[\u001b\n]", TrafficReport.NameOf("\\device\\a\u001b[31mb\nc.exe"));
        Assert.Equal(100, TrafficReport.NameOf(new string('a', 500)).Length);
    }

    [Fact]
    public void Tracker_GivesTheChangeAndTheUnattributedRest()
    {
        var tracker = new ProgramTracker();
        Assert.Null(tracker.Add(At(0, 0, 0), [new("juego", 50e6, 1e6)]));
        Assert.Null(tracker.Add(At(20, 5e6, 1e6), [new("juego", 50e6, 1e6)]));

        var slice = tracker.Add(At(60, 30e6, 3e6), [new("juego", 60e6, 2e6), new("navegador", 8e6, 1e6)])!;
        Assert.Equal((Now, Now.AddSeconds(60)), (slice.Start, slice.End));
        Assert.Equal((30e6, 3e6), (slice.Received, slice.Sent));
        Assert.Equal([new("juego", 10e6, 1e6), new("navegador", 8e6, 1e6), new(TrafficReport.Unattributed, 12e6, 1e6)], slice.Programs);
    }

    [Fact]
    public void Tracker_BlamesNobodyWhenWindowsJumps()
    {
        // Comprobado en un equipo real: al juntar los minutos en una hora, el total subió 142 MB con 20 MB por el adaptador.
        var tracker = new ProgramTracker();
        tracker.Add(At(0, 0, 0), [new("juego", 10e6, 0)]);
        var slice = tracker.Add(At(60, 20e6, 0), [new("juego", 152e6, 0)])!;
        Assert.Equal([new(TrafficReport.Unattributed, 20e6, 0)], slice.Programs);

        // El siguiente minuto parte del total nuevo.
        Assert.Equal(new("juego", 5e6, 0), tracker.Add(At(120, 25e6, 0), [new("juego", 157e6, 0)])!.Programs[0]);
    }

    [Fact]
    public void Tracker_IgnoresTotalsThatGoDown()
    {
        var tracker = new ProgramTracker();
        tracker.Add(At(0, 0, 0), [new("a", 90e6, 0), new("b", 5e6, 0)]);
        var slice = tracker.Add(At(60, 4e6, 0), [new("a", 80e6, 0), new("b", 7e6, 0)])!;
        Assert.Equal([new("b", 2e6, 0), new(TrafficReport.Unattributed, 2e6, 0)], slice.Programs);
    }

    [Fact]
    public void Counters_NeverGiveNegativeTraffic()
    {
        Assert.Equal((0, 5), Pair(TrafficSlice.Create(At(0, 100, 100), At(1, 20, 105))!));
        Assert.Null(TrafficSlice.Create(At(1, 0, 0), At(1, 5, 5)));

        static (double, double) Pair(TrafficSlice slice) => (slice.Received, slice.Sent);
    }

    [Fact]
    public void Counters_IgnoreWhatAnAdapterBringsWhenItComesBack()
    {
        // Un wifi que se cae y vuelve trae todos los bytes desde que se encendió: no han pasado en ese segundo.
        var wifi = Adapters(0, ("wifi", 50_000_000_000), ("cable", 100));
        var without = Adapters(1, ("cable", 150));
        var back = Adapters(2, ("wifi", 50_000_002_000), ("cable", 150));
        var after = Adapters(3, ("wifi", 50_000_003_000), ("cable", 160));
        Assert.Equal(50, TrafficSlice.Create(wifi, without)!.Received);
        Assert.Equal(0, TrafficSlice.Create(without, back)!.Received);
        Assert.Equal(1010, TrafficSlice.Create(back, after)!.Received);

        static TrafficCounters Adapters(int second, params (string Id, long Received)[] items) =>
            new(Now.AddSeconds(second), items.Sum(item => item.Received), 0) { Adapters = items.ToDictionary(item => item.Id, item => (item.Received, 0L)) };
    }

    [Fact]
    public Task Panel_DoesNotWaitForWindowsToDrawTheChart() => OneThread.RunAsync(async () =>
    {
        using var answer = new ManualResetEventSlim();
        var panel = CreatePanel(new SlowUsage(answer), new FakeCounters());
        panel.Watch(true);
        await WaitAsync(() => panel.Slices.Count > 3);
        Assert.Empty(panel.Items);
        panel.Watch(false);
        answer.Set();
    });

    [Fact]
    public Task Panel_KeepsTheChartAndTheReasonWhenProgramsFail() => OneThread.RunAsync(async () =>
    {
        var panel = CreatePanel(new BrokenUsage(), new FakeCounters());
        panel.Watch(true);
        await WaitAsync(() => panel.Slices.Count > 3 && panel.Empty.Contains("sin conexión"));
        await Task.Delay(30);
        Assert.Contains("sin conexión", panel.Empty);
        panel.Watch(false);
    });

    [Fact]
    public void Split_UsesWholeHoursWithoutGaps()
    {
        var end = new DateTime(2026, 12, 28, 19, 40, 0, DateTimeKind.Local);
        foreach (var (hours, count) in new[] { (1, 24), (6, 28) })
        {
            var parts = TrafficReport.Split(end, hours, count);
            Assert.Equal(count, parts.Count);
            Assert.Equal(end.ToUniversalTime(), parts[^1].End);
            Assert.All(parts, part => Assert.Equal((0, 0), (part.Start.ToLocalTime().Hour % hours, part.Start.Minute % 15)));
            Assert.All(parts.Zip(parts.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
        }

        Assert.Equal(23, TrafficReport.Split(end.Date.AddHours(19), 1, 24).Count);
    }

    [Fact]
    public void Rows_AddUpAndSortByTotal()
    {
        var rows = TrafficReport.Create([Slice(0, new("a", 10, 1), new("B", 5, 5)), Slice(1, new("b", 20, 0), new("cero", 0, 0))]);
        Assert.Equal([new("B", 25, 5, 100 * 30 / 41.0), new("a", 10, 1, 100 * 11 / 41.0)], rows);
        Assert.Empty(TrafficReport.Create([]));
    }

    [Fact]
    public void Texts_UseTheUsualUnits()
    {
        Assert.Equal("80 Mb/s", TrafficReport.Rate(10_000_000));
        Assert.Equal("1,5 Mb/s", TrafficReport.Rate(187_500));
        Assert.Equal("< 0,1 Mb/s", TrafficReport.Rate(10));
        Assert.Equal(["0", "1 KB", "2 MB", "1,5 GB"], new[] { 0, 3, 2 << 20, 1.5 * (1 << 30) }.Select(TrafficReport.Size));
        Assert.Equal([1, 1, 2, 5, 10, 300 > 200 ? 500 : 0], new[] { 0, 1, 1.5, 3, 7, 300 }.Select(TrafficReport.RoundUp));
    }

    [Fact]
    public Task Panel_ReadsThePeriodChosenWhileReading() => OneThread.RunAsync(async () =>
    {
        var reader = new FakeUsage();
        var panel = CreatePanel(reader, new FakeCounters());
        await panel.OpenAsync();
        Assert.True(panel.IsLive);

        panel.Period = panel.Periods[1];
        await WaitAsync(() => panel.Slices.Count == 24 && !panel.IsReading);
        Assert.Equal("juego", panel.Items[0].Row.Name);

        panel.Period = panel.Periods[2];
        await WaitAsync(() => panel.Slices.Count == 28 && !panel.IsReading);

        panel.SelectedItem = panel.Items[0];
        panel.Moment = panel.Details[3];
        Assert.Equal("juego", panel.Program);
        Assert.Contains(" a ", panel.Title);
        Assert.Same(panel.Items[0], panel.SelectedItem);
        panel.ShowAllCommand.Execute(null);
        Assert.Null(panel.Moment);
        Assert.Null(panel.Program);
    });

    [Fact]
    public Task Panel_MeasuresLiveOnlyWhileVisible() => OneThread.RunAsync(async () =>
    {
        var counters = new FakeCounters();
        var panel = CreatePanel(new FakeUsage(), counters);
        panel.Period = panel.Periods[1];
        panel.Watch(true);
        await Task.Delay(40);
        Assert.Equal(0, counters.Reads);

        panel.Period = panel.Periods[0];
        await WaitAsync(() => panel.Slices.Count > 12 && panel.Items.Count > 0);
        Assert.True(panel.IsLive);

        panel.Watch(false);
        await Task.Delay(60);
        var reads = counters.Reads;
        await Task.Delay(60);
        Assert.Equal(reads, counters.Reads);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Readers_AnswerOnThisComputer()
    {
        var counters = new NetworkReader().ReadTraffic();
        Assert.True(counters.Received >= 0 && counters.Sent >= 0);
        try
        {
            var slices = new UsageReader().Read(TrafficReport.Split(DateTime.Now, 6, 2), CancellationToken.None);
            Assert.All(slices.SelectMany(slice => slice.Programs), item => Assert.True(item.Name.Length > 0 && item.Received >= 0 && item.Sent >= 0));
        }
        catch (InvalidOperationException)
        {
            // Sin conexión a internet.
        }
    }

    private static UsagePanel CreatePanel(IUsageReader reader, ITrafficReader counters) =>
        new(reader, counters, new LiveProcesses(new FakeProcesses(), counters), TimeSpan.FromMilliseconds(5));

    internal static async Task WaitAsync(Func<bool> condition)
    {
        for (var tries = 0; tries < 400 && !condition(); tries++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private static TrafficCounters At(double seconds, double received, double sent) => new(Now.AddSeconds(seconds), (long)received, (long)sent);

    private static TrafficSlice Slice(int hour, params ProgramTraffic[] programs) => TrafficSlice.Create(Now.AddHours(hour), Now.AddHours(hour + 1), programs);

    internal sealed class FakeUsage : IUsageReader
    {
        private int reads;

        public IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation)
        {
            var total = Interlocked.Increment(ref reads) * 1e5;
            return [.. parts.Select(part => TrafficSlice.Create(part.Start, part.End, [new("juego", total, 1000), new("navegador", 500, 10)]))];
        }
    }

    private sealed class SlowUsage(ManualResetEventSlim answer) : IUsageReader
    {
        public IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation)
        {
            answer.Wait(cancellation);
            return [.. parts.Select(part => TrafficSlice.Create(part.Start, part.End, []))];
        }
    }

    private sealed class BrokenUsage : IUsageReader
    {
        public IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation) =>
            throw new InvalidOperationException("sin conexión");
    }

    internal sealed class FakeCounters : ITrafficReader
    {
        private int reads;

        public int Reads => reads;

        /// <summary>Falla una de cada tantas lecturas, o nunca si es 0.</summary>
        public int FailsEvery { get; init; }

        public TrafficCounters ReadTraffic()
        {
            var count = Interlocked.Increment(ref reads);
            if (FailsEvery > 0 && count % FailsEvery == 0)
            {
                throw new InvalidOperationException("El adaptador ya no está.");
            }

            return new(DateTime.UtcNow, count * 1_000_000L, count * 50_000L);
        }
    }
}
