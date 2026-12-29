using WinMessages.App;

namespace WinMessages.Core.Tests;

public class LoadTests
{
    private const long Second = TimeSpan.TicksPerSecond;
    private const long Gigabyte = 1L << 30;

    private static readonly MemoryLoad Memory = new(32 * Gigabyte, 20 * Gigabyte, 12 * Gigabyte, 8 * Gigabyte, 2 * Gigabyte);

    [Fact]
    public void Tracker_MeasuresEachCoreAndTheAverage()
    {
        var tracker = new LoadTracker();
        Assert.Empty(tracker.Add(Reading(0, (0, 0), (0, 0))));
        var loads = tracker.Add(Reading(2, (1, 0.5), (0, 0)));
        Assert.Equal([("1", 50d, 25d), ("2", 0d, 0d), ("Media", 25d, 12.5)], loads.Select(load => (load.Label, load.User, load.System)));
    }

    [Fact]
    public void Tracker_RemembersThePeakUntilItIsReset()
    {
        var tracker = new LoadTracker();
        tracker.Add(Reading(0, (0, 0)));
        tracker.Add(Reading(1, (0.8, 0.1)));
        Assert.Equal(90, tracker.Add(Reading(2, (0.9, 0.1)))[0].Peak, 6);
        tracker.ForgetPeaks();
        Assert.Equal(20, tracker.Add(Reading(3, (1.1, 0.1)))[0].Peak, 6);
    }

    [Fact]
    public void Tracker_DiscardsReadingsThatAreTooFarApart()
    {
        var tracker = new LoadTracker();
        tracker.Add(Reading(0, (0, 0)));
        Assert.Empty(tracker.Add(Reading(60, (60, 0))));
        Assert.Equal(50, tracker.Add(Reading(62, (61, 0)))[0].User, 6);
        Assert.Empty(tracker.Add(Reading(10, (0, 0))));
    }

    [Fact]
    public void Tracker_KeepsTheEarlierReadingIfTheNextIsTooClose()
    {
        var tracker = new LoadTracker();
        tracker.Add(Reading(0, (0, 0)));
        Assert.Empty(tracker.Add(Reading(0.1, (0.1, 0))));
        Assert.Equal(50, tracker.Add(Reading(2, (1, 0)))[0].User, 6);
    }

    [Fact]
    public void Tracker_NeverGoesPastOneHundredAndSurvivesNewCores()
    {
        var tracker = new LoadTracker();
        tracker.Add(Reading(0, (0, 0)));
        var loads = tracker.Add(Reading(1, (0.9, 0.4), (500, 500)));
        Assert.Equal((60d, 40d), (loads[0].User, Math.Round(loads[0].System, 6)));
        Assert.Equal(0, loads[1].Total);
    }

    [Fact]
    public void Tracker_OrdersCoresByNumberAndNotByText()
    {
        var tracker = new LoadTracker();
        CoreCounter[] before = [new(1, 0, 0, 0), new(0, 10, 0, 0), new(0, 2, 0, 0)];
        tracker.Add(new(0, before, Memory));
        CoreCounter[] after = [new(1, 0, 3 * Second / 10, 0), new(0, 10, 2 * Second / 10, 0), new(0, 2, Second / 10, 0)];
        Assert.Equal([10, 20, 30], tracker.Add(new(Second, after, Memory)).SkipLast(1).Select(load => Math.Round(load.User)));
    }

    [Fact]
    public void Bars_ShareOutTheMemory()
    {
        var bars = LoadReport.ToMemoryBars(Memory, (16 * Gigabyte, 4 * Gigabyte));
        Assert.Equal(
            [
                ("En uso", "12,0 GB · 38 % · Máximo 16,0 GB", 0.375, (double?)0.5),
                ("Caché", "8,0 GB · 25 % · Se libera si hace falta", 0.25, null),
                ("Libre", "12,0 GB · 38 %", 0.375, null),
                ("Paginado en disco", "2,0 GB de 8,0 GB · 25 % · Máximo 4,0 GB", 0.25, 0.5),
            ],
            bars.Select(bar => (bar.Label, bar.Text, bar.First, bar.Peak)));
        var none = LoadReport.ToMemoryBars(Memory with { PageTotal = 0, PageUsed = 0 }, default)[^1];
        Assert.Equal((0, null, "Este equipo no la usa"), (none.First, none.Peak, none.Text));
    }

    [Fact]
    public void Tracker_RemembersTheMostMemoryUsed()
    {
        var tracker = new LoadTracker();
        tracker.Add(Reading(0, (0, 0)) with { Memory = Memory with { Available = 2 * Gigabyte, PageUsed = 3 * Gigabyte } });
        tracker.Add(Reading(1, (0, 0)));
        Assert.Equal((30 * Gigabyte, 3 * Gigabyte), tracker.MemoryPeak);
        tracker.ForgetPeaks();
        Assert.Equal((12 * Gigabyte, 2 * Gigabyte), tracker.MemoryPeak);
    }

    [Fact]
    public Task Panel_ShowsBarsAndResetsThePeaks() => OneThread.RunAsync(async () =>
    {
        var reader = new FakeReader(Reading(0, (0, 0)), Reading(1, (0.8, 0)), Reading(2, (0.9, 0.1)));
        var panel = new LoadPanel(reader, TimeSpan.FromHours(1));
        Assert.Equal("", panel.Text);
        await panel.SampleAsync();
        Assert.Empty(panel.Cores);
        Assert.False(panel.ForgetPeaksCommand.CanExecute(null));

        await panel.SampleAsync();
        await panel.SampleAsync();
        Assert.Equal(0.8, Assert.Single(panel.Cores).Peak!.Value, 6);
        Assert.Equal("Media", Assert.Single(panel.Average).Label);
        Assert.Equal(4, panel.Memory.Count);
        Assert.Contains("Memoria RAM\t32,0 GB en total", panel.Text);
        Assert.Contains("1\t10 %\t10 %\t80 %", panel.Text);

        panel.ForgetPeaksCommand.Execute(null);
        Assert.Equal(0.2, panel.Cores[0].Peak!.Value, 6);

        // Sin más lecturas, el lector falla: se avisa y se conserva lo último.
        await panel.SampleAsync();
        Assert.StartsWith("No se puede leer", panel.Status);
        Assert.Single(panel.Cores);
    });

    [Fact]
    public Task Panel_OnlyReadsWhileItIsVisible() => OneThread.RunAsync(async () =>
    {
        var reader = new CountingReader();
        var panel = new LoadPanel(reader, TimeSpan.FromMilliseconds(20));
        panel.Watch(true);
        for (var wait = 0; reader.Reads < 3 && wait < 500; wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(reader.Reads >= 3);
        panel.Watch(false);
        await Task.Delay(100);
        var reads = reader.Reads;
        await Task.Delay(150);
        Assert.Equal(reads, reader.Reads);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_MeasuresThisComputer()
    {
        var reader = new LoadReader();
        var tracker = new LoadTracker();
        tracker.Add(reader.Read());
        Thread.Sleep(500);
        var next = reader.Read();
        var loads = tracker.Add(next);
        Assert.Equal(Environment.ProcessorCount + 1, loads.Count);
        Assert.All(loads, load => Assert.InRange(load.Total, 0, 100));
        Assert.InRange(next.Memory.Used, 1, next.Memory.Total);
        Assert.InRange(next.Memory.Free, 1, next.Memory.Available);
        Assert.InRange(next.Memory.PageUsed, 0, next.Memory.PageTotal);
    }

    private static LoadReading Reading(double seconds, params (double User, double System)[] cores) => new(
        (long)(seconds * Second), [.. cores.Select((core, index) => new CoreCounter(0, index, (long)(core.User * Second), (long)(core.System * Second)))], Memory);

    private sealed class FakeReader(params LoadReading[] readings) : ILoadReader
    {
        private int next;

        public LoadReading Read() => readings[next++];
    }

    private sealed class CountingReader : ILoadReader
    {
        private int reads;

        public int Reads => Volatile.Read(ref reads);

        public LoadReading Read() => Reading(Interlocked.Increment(ref reads), (0, 0));
    }
}
