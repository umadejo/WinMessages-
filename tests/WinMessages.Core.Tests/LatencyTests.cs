using WinMessages.App;

namespace WinMessages.Core.Tests;

public class LatencyTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private static readonly LatencyTarget Router = new(LatencyRole.Router, new("192.0.2.1", "192.0.2.1", true));
    private static readonly LatencyTarget Internet = new(LatencyRole.Internet, new("1.1.1.1", "1.1.1.1", true));
    private static readonly LatencyTarget Game = new(LatencyRole.Game, new("198.51.100.7", "198.51.100.7", true));

    [Fact]
    public void Clean_ClearsTheConnection()
    {
        var report = Analyze(second => new(1, 15, null));
        Assert.Empty(report.Incidents);
        Assert.False(report.IsWarning);
        Assert.StartsWith("Tu conexión no parece la causa", report.Verdict);
    }

    [Fact]
    public void Router_ThatFailsWithInternetPointsHome()
    {
        var report = Analyze(second => second % 60 is 30 or 31 ? new(120, 180, null) : new(1, 15, null));
        Assert.Equal(5, report.Incidents.Count);
        Assert.All(report.Incidents, item => Assert.Equal((LatencyPlace.Local, 2, "180 ms"), (item.Place, item.Seconds, item.WorstText)));
        Assert.True(report.IsWarning);
        Assert.Contains("en tu red", report.Verdict);
    }

    [Fact]
    public void Internet_AloneThatFailsPointsOutside()
    {
        var report = Analyze(second => second % 60 == 30 ? new(1, null, null) : new(1, 15, null));
        Assert.All(report.Incidents, item => Assert.Equal((LatencyPlace.Outside, "1 sin respuesta", false), (item.Place, item.WorstText, item.IsLoaded)));
        Assert.Contains("proveedor", report.Verdict);
        Assert.Contains("No coinciden con mucho tráfico", report.Verdict);
    }

    [Fact]
    public void Traffic_IsBlamedWithItsPrograms()
    {
        TrafficSlice[] slices = [TrafficSlice.Create(Now, Now.AddSeconds(60), [new("descargas", 60 * 10e6, 0), new("juego", 1000, 0)])];
        var report = Analyze(second => second is 30 or 35 or 40 ? new(1, 200, null) { Received = 10e6 } : new(1, 15, null) { Received = 1000 }, slices: slices);
        Assert.Equal(3, report.Incidents.Count);
        Assert.All(report.Incidents, item => Assert.True(item.IsLoaded));
        Assert.Equal("descargas (80 Mb/s)", report.Incidents[0].Programs);
        Assert.Contains("3 de 3 coinciden con mucho tráfico", report.Verdict);
        Assert.Equal("Windows aún no lo ha dado", Analyze(second => second == 100 ? new(1, null, null) : new(1, 15, null), slices: slices).Incidents[0].Programs);
    }

    [Fact]
    public void Router_AloneThatAnswersLateDoesNotCount()
    {
        var report = Analyze(second => second % 20 == 0 ? new(200, 15, null) : new(1, 15, null));
        Assert.Empty(report.Incidents);
        Assert.False(report.IsWarning);
        Assert.Contains("15 veces sin que internet lo notara", report.Verdict);
    }

    [Fact]
    public void Game_AloneThatFailsIsNotYourConnection()
    {
        var report = Analyze(second => second % 30 == 10 ? new(1, 15, 400) : new(1, 15, 40), Router, Internet, Game);
        Assert.All(report.Incidents, item => Assert.Equal(LatencyPlace.Game, item.Place));
        Assert.False(report.IsWarning);
        Assert.Contains("Tu conexión no parece la causa", report.Verdict);

        // Aunque el router no conteste nunca: internet iba bien.
        Assert.All(Analyze(second => second % 30 == 10 ? new(null, 15, 400) : new(null, 15, 40), Router, Internet, Game).Incidents, item => Assert.Equal(LatencyPlace.Game, item.Place));
    }

    [Fact]
    public void Silence_IsNotTakenForAFailure()
    {
        var game = Analyze(_ => new(1, 15, null), Router, Internet, Game);
        Assert.Empty(game.Incidents);
        Assert.Contains("El servidor del juego no contesta", game.Verdict);

        var internet = Analyze(_ => new(1, null, null));
        Assert.True(internet.IsWarning);
        Assert.StartsWith("No se puede sacar una conclusión", internet.Verdict);

        var router = Analyze(second => second % 60 == 30 ? new(null, null, null) : new(null, 15, null));
        Assert.All(router.Incidents, item => Assert.Equal(LatencyPlace.Unknown, item.Place));
        Assert.Contains("no se puede saber si es tu red o tu proveedor", router.Verdict);
    }

    [Fact]
    public void One_LostPacketDoesNotBlameTheConnection()
    {
        var report = Analyze(second => second == 100 ? new(1, null, null) : new(1, 15, null));
        Assert.Single(report.Incidents);
        Assert.False(report.IsWarning);
        Assert.Contains("muy pocos", report.Verdict);
    }

    [Fact]
    public void Short_MeasuresGiveNoVerdict()
    {
        Assert.StartsWith("Midiendo", Analyze(_ => new(1, null, null), count: 20).Verdict);
        Assert.Empty(LatencyReport.Create([Router, Internet], [], []).Incidents);
    }

    [Fact]
    public void Slow_ButSteadyIsNormal()
    {
        // Una conexión por satélite tarda siempre: no son tirones.
        Assert.Empty(Analyze(second => new(1, 600 + (second % 5 * 20), null)).Incidents);
        Assert.Contains("600 ms", LatencyReport.ToText("Medida", Analyze(_ => new(1, 600, null))));
    }

    [Fact]
    public async Task Monitor_SendsOnePacketPerTargetInOrder()
    {
        var probe = new SlowProbe();
        var counters = new TrafficTests.FakeCounters();
        var samples = new List<LatencySample>();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LatencyMonitor(probe, counters.ReadTraffic, TimeSpan.FromMilliseconds(10)).RunAsync([Router, Internet], sample =>
        {
            samples.Add(sample);
            if (samples.Count == 10)
            {
                stop.Cancel();
            }
        }, stop.Token));
        Assert.Equal(samples.Select(sample => sample.Time).Order(), samples.Select(sample => sample.Time));
        Assert.All(samples, sample => Assert.Null(sample.Game));
        Assert.Contains(samples, sample => sample.Received > 0);
        Assert.Equal([32], probe.Sizes.Distinct());
        Assert.InRange(probe.Sizes.Count, 20, 60);
    }

    [Fact]
    public async Task Monitor_KeepsMeasuringWhenTheAdapterDisappears()
    {
        var counters = new TrafficTests.FakeCounters { FailsEvery = 2 };
        var samples = new List<LatencySample>();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LatencyMonitor(new SlowProbe(), counters.ReadTraffic, TimeSpan.FromMilliseconds(5)).RunAsync([Internet], sample =>
        {
            samples.Add(sample);
            if (samples.Count == 8)
            {
                stop.Cancel();
            }
        }, stop.Token));
        Assert.All(samples, sample => Assert.NotNull(sample.Internet));
        Assert.Contains(samples, sample => sample.Received > 0);
    }

    [Fact]
    public async Task Monitor_RejectsMoreTargets()
    {
        var monitor = new LatencyMonitor(new SlowProbe(), () => default);
        await Assert.ThrowsAsync<ArgumentException>(() => monitor.RunAsync([], _ => { }, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => monitor.RunAsync([Router, Internet, Game, Game], _ => { }, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => monitor.RunAsync([Game, Game], _ => { }, CancellationToken.None));
    }

    [Fact]
    public Task Panel_SendsNothingUntilStartAndStops() => OneThread.RunAsync(async () =>
    {
        var probe = new SlowProbe();
        var panel = Create(probe);
        panel.Watch(true);
        await Task.Delay(30);
        Assert.Empty(probe.Sizes);

        var run = panel.RunAsync();
        await TrafficTests.WaitAsync(() => panel.Samples.Count > 5);
        Assert.Equal(["192.168.50.1", "1.1.1.1"], panel.Stats.Select(stat => stat.Address));
        Assert.False(panel.CanEdit);
        panel.StopCommand.Execute(null);
        await run;
        var sent = probe.Sizes.Count;
        await Task.Delay(50);
        Assert.Equal(sent, probe.Sizes.Count);
        Assert.StartsWith("Medido de", panel.Title);
        Assert.Contains("Programas entonces", panel.Text);
        panel.Close();
    });

    [Fact]
    public Task Panel_KeepsMeasuringWithoutDrawingWhenHidden() => OneThread.RunAsync(async () =>
    {
        var panel = Create(new SlowProbe());
        panel.Watch(true);
        var run = panel.RunAsync();
        await TrafficTests.WaitAsync(() => panel.Samples.Count > 2);
        panel.Watch(false);
        await Task.Delay(30);
        var drawn = panel.Samples.Count;
        var end = panel.End;
        await TrafficTests.WaitAsync(() => panel.End > end);
        Assert.Equal(drawn, panel.Samples.Count);
        panel.Watch(true);
        Assert.True(panel.Samples.Count > drawn);
        panel.StopCommand.Execute(null);
        await run;
        panel.Close();
    });

    [Fact]
    public async Task Panel_RefusesAsAdministratorAndBadNames()
    {
        var probe = new SlowProbe();
        var elevated = Create(probe, isAllowed: false);
        await elevated.RunAsync();
        Assert.False(elevated.StartCommand.CanExecute(null));
        Assert.Contains("administrador", elevated.Status);

        var panel = Create(probe);
        panel.GameText = "010.0.0.1";
        await panel.RunAsync();
        Assert.Contains("no es válida", panel.Status);
        Assert.Empty(probe.Sizes);
        Assert.False(panel.HasResult);
    }

    [Fact]
    public void Jolt_NamesWhoUsedTheNetworkThatSecond()
    {
        var slices = Enumerable.Range(0, 300).Select(second => TrafficSlice.Create(
            Now.AddSeconds(second), Now.AddSeconds(second + 1), [new("otro", 2e4, 0), new("descargas", second is 30 or 31 ? 2e7 : 0, 0)])).ToArray();
        var incident = Assert.Single(Analyze(second => second is 30 or 31 ? new(1, 300, null) : new(1, 15, null), slices: slices).Incidents);
        Assert.StartsWith("descargas", incident.Programs);
    }

    [Fact]
    public void Jolt_UsesTheMinuteOnlyWithoutMeasuresPerSecond()
    {
        // Se midió por segundos al principio y al final: en medio solo se sabe lo de ese minuto.
        TrafficSlice[] slices =
        [
            TrafficSlice.Create(Now, Now.AddSeconds(60), [new("minuto", 6e8, 0)]), Use(10, 1, "segundo"), Use(11, 1, "segundo"), Use(12, 1, "segundo"),
            TrafficSlice.Create(Now.AddSeconds(60), Now.AddSeconds(120), [new("minuto", 6e8, 0)]), Use(200, 1, "segundo"),
        ];
        var report = Analyze(second => second is 11 or 90 ? new(1, 300, null) : new(1, 15, null), slices: slices);
        Assert.Equal(["segundo", "minuto"], report.Incidents.Select(item => item.Programs.Split(' ')[0]));

        static TrafficSlice Use(int second, int length, string name) => TrafficSlice.Create(Now.AddSeconds(second), Now.AddSeconds(second + length), [new(name, 5e6, 0)]);
    }

    private static LatencyPanel Create(SlowProbe probe, bool isAllowed = true) => new(
        probe, new FakeNetworks(), new TrafficTests.FakeUsage(), new TrafficTests.FakeCounters(),
        new LiveProcesses(new FakeProcesses(), new TrafficTests.FakeCounters()), isAllowed, TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(10));

    private static LatencyReport Analyze(Func<int, Answer> answer, LatencyTarget[]? targets = null, TrafficSlice[]? slices = null, int count = 300) => LatencyReport.Create(
        targets ?? [Router, Internet],
        [.. Enumerable.Range(0, count).Select(second => answer(second) is var item ? new LatencySample(Now.AddSeconds(second), item.Router, item.Internet, item.Game, item.Received) : null!)],
        slices ?? []);

    private static LatencyReport Analyze(Func<int, Answer> answer, params LatencyTarget[] targets) => Analyze(answer, targets, null);

    private sealed record Answer(double? Router, double? Internet, double? Game)
    {
        public double Received { get; init; }
    }

    private sealed class FakeNetworks : ILanReader
    {
        public IReadOnlyList<LanNetwork> ReadNetworks() => [new("Ethernet", "Cable", 1, "192.168.50.2", "255.255.255.0", "192.168.50.1")];

        public IReadOnlyList<Neighbor> ReadNeighbors(int index) => [];
    }

    private sealed class SlowProbe : INetworkProbe
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<int> sizes = new();

        public IReadOnlyList<int> Sizes => [.. sizes];

        public Task<ProbeTarget> FindAsync(string host, CancellationToken cancellation) => Task.FromResult(new ProbeTarget(host, host, true));

        public async Task<PingResult> PingAsync(ProbeTarget target, int size, bool allowsFragments, CancellationToken cancellation)
        {
            sizes.Enqueue(size);

            // Unas tardan más que las siguientes.
            await Task.Delay(sizes.Count % 3 == 0 ? 25 : 1, cancellation);
            return new(PingOutcome.Reply, 5);
        }

        public Task<HopResult> SendHopAsync(ProbeTarget target, int hops, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<string> FindNameAsync(string address, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<PortResult> ConnectAsync(ProbeTarget target, int port, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<PortResult> SendUdpAsync(ProbeTarget target, int port, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<ConnectionDetail> InspectAsync(ProbeTarget target, int port, CancellationToken cancellation) => throw new NotSupportedException();
    }
}
