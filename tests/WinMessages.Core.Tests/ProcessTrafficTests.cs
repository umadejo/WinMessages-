using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ProcessTrafficTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Frame_SurvivesTheTrip()
    {
        var frame = new TrafficFrame(1000, [new(4, 10, 20), new(1234, 5_000_000_000, 0)]);
        Assert.Equal("1000 4:10:20 1234:5000000000:0", frame.ToString());
        var read = TrafficFrame.Parse(frame.ToString())!;
        Assert.Equal(frame.Milliseconds, read.Milliseconds);
        Assert.Equal(frame.Processes, read.Processes);
        Assert.Empty(TrafficFrame.Parse("1000")!.Processes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("60001")]
    [InlineData("-1000")]
    [InlineData("1000 ")]
    [InlineData("1000 4:10")]
    [InlineData("1000 4:10:20:30")]
    [InlineData("1000 4:-10:20")]
    [InlineData("1000 4:10:99999999999999999999")]
    [InlineData("1000 juego:10:20")]
    public void Frame_RejectsAnythingElse(string line) => Assert.Null(TrafficFrame.Parse(line));

    [Fact]
    public void Frame_AddsWhatNobodyClaims()
    {
        var frame = new TrafficFrame(1000, [new(1, 100, 10), new(2, 50, 0), new(3, 5, 500)]);
        var slice = frame.ToSlice(new(Now, Now.AddSeconds(1), 200, 300, []), id => id < 3 ? "juego" : "otro");

        // El total no puede ser menor que sus partes.
        Assert.Equal((200, 510), (slice.Received, slice.Sent));
        Assert.Equal([new("juego", 150, 10), new("otro", 5, 500), new(TrafficReport.Unattributed, 45, 0)], slice.Programs);
    }

    [Theory]
    [InlineData(10, "192.0.2.1", "198.51.100.7", 0, 1500)]
    [InlineData(11, "192.0.2.1", "198.51.100.7", 1500, 0)]
    [InlineData(42, "192.0.2.1", "198.51.100.7", 0, 1500)]
    [InlineData(43, "192.0.2.1", "198.51.100.7", 1500, 0)]
    [InlineData(26, "2001:db8::1", "2001:db8::2", 0, 1500)]
    [InlineData(27, "2001:db8::1", "2001:db8::2", 1500, 0)]
    [InlineData(58, "2001:db8::1", "2001:db8::2", 0, 1500)]
    [InlineData(59, "2001:db8::1", "2001:db8::2", 1500, 0)]
    // Lo que no sale del equipo no es uso de la red.
    [InlineData(10, "127.0.0.1", "127.0.0.2", 0, 0)]
    [InlineData(10, "192.0.2.1", "192.0.2.1", 0, 0)]
    [InlineData(27, "::1", "2001:db8::2", 0, 0)]
    [InlineData(27, "2001:db8::1", "::ffff:127.0.0.1", 0, 0)]
    // Avisos de otra cosa, como una reconexión.
    [InlineData(12, "192.0.2.1", "198.51.100.7", 0, 0)]
    public void Tally_CountsOnlyWhatLeavesTheComputer(int eventId, string first, string second, long received, long sent)
    {
        var tally = new ProcessTally();
        tally.Add(eventId, Event(7, 1000, first, second));
        tally.Add(eventId, Event(7, 500, first, second));
        Assert.Equal(received + sent == 0 ? [] : [new ProcessBytes(7, received, sent)], tally.Take());
        Assert.Empty(tally.Take());
    }

    [Fact]
    public void Tally_IgnoresShortOrStrangeData()
    {
        var tally = new ProcessTally();
        var data = Event(7, 1000, "192.0.2.1", "198.51.100.7");
        for (var length = 0; length < data.Length; length++)
        {
            tally.Add(10, data.AsSpan(0, length));
        }

        tally.Add(26, data);
        tally.Add(10, Event(-1, 1000, "192.0.2.1", "198.51.100.7"));
        Assert.Empty(tally.Take());
    }

    [Fact]
    public void Command_AcceptsOnlyItsExactForm()
    {
        Assert.Equal($"WinMessages-{Id}", TrafficCommand.Parse(TrafficCommand.Create(Id)));
        foreach (var arguments in (string[][])[[], ["--traffic"], ["--traffic", ""], ["--traffic", Id.ToUpperInvariant()], ["--traffic", Id[1..] + "\\"], ["--traffic", Id, "x"], ["--otro", Id]])
        {
            Assert.Null(TrafficCommand.Parse(arguments));
        }
    }

    [Fact]
    public void Helper_DoesNothingWithoutPermission()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.Equal(TrafficResult.NotElevated, NetworkTrace.Run(TrafficCommand.Create(Id)));
        }
    }

    [Fact]
    public void Results_AreExplained()
    {
        Assert.Equal("", TrafficResult.Describe(TrafficResult.Done));
        Assert.Contains("una vez por minuto", TrafficResult.Describe(null));
        Assert.Contains("-87", TrafficResult.Describe(-87));
    }

    [Fact]
    public void Now_ShowsTheAverageAndKeepsTheRecentOnes()
    {
        var slices = Enumerable.Range(0, 20).Select(second => TrafficSlice.Create(
            Now.AddSeconds(second), Now.AddSeconds(second + 1), second < 10 ? [new("antes", 5e6, 0)] : [new("juego", 300, 0), new("navegador", 0, 100)])).ToList();
        var rows = TrafficReport.CreateNow(slices, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(1));
        Assert.Equal([new("juego", 900, 0, 75, 3), new("navegador", 0, 300, 25, 3), new("antes", 0, 0, 0, 3)], rows);
        Assert.Equal(["juego", "navegador"], TrafficReport.CreateNow(slices, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)).Select(row => row.Name));
        Assert.Empty(TrafficReport.CreateNow([], TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(1)));
    }

    [Theory]
    [InlineData("600", 600)]
    [InlineData(" 1000 ", 1000)]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("100001", null)]
    [InlineData("60,5", null)]
    public void Speed_IsAWholeNumberOfMegabits(string text, int? expected) => Assert.Equal(expected, TrafficReport.ParseSpeed(text));

    [Fact]
    public async Task Live_MeasuresUntilStop()
    {
        var live = new LiveProcesses(new FakeProcesses(), new TrafficTests.FakeCounters());
        Assert.False(live.StopCommand.CanExecute(null));
        var run = live.RunAsync();
        Assert.True(live.IsRunning);
        Assert.False(live.StartCommand.CanExecute(null));
        await TrafficTests.WaitAsync(() => live.Slices.Count > 3);
        Assert.True(live.IsMeasuring);
        Assert.Equal("", live.Message);
        Assert.Equal(["juego", TrafficReport.Unattributed], live.Slices.Last().Programs.Select(item => item.Name));

        live.StopCommand.Execute(null);
        await run;
        Assert.False(live.IsRunning || live.IsMeasuring);
        Assert.Equal("", live.Message);
        Assert.True(live.StartCommand.CanExecute(null));
    }

    [Fact]
    public void Frames_ThatArriveTogetherAreAdded()
    {
        var merged = TrafficFrame.Merge([new(1000, [new(1, 10, 1), new(2, 5, 0)]), new(900, [new(1, 20, 2)])]);
        Assert.Equal(1900, merged.Milliseconds);
        Assert.Equal([new ProcessBytes(1, 30, 3), new ProcessBytes(2, 5, 0)], merged.Processes);
    }

    [Fact]
    public Task Live_LosesNothingWhenTheAdapterCannotBeRead() => OneThread.RunAsync(async () =>
    {
        // Una medida por lectura: si se juntaran, lo perdido dependería de la velocidad del equipo.
        var counters = new TrafficTests.FakeCounters { FailsEvery = 3 };
        var source = new FakeProcesses { Count = 40, Reads = () => counters.Reads };
        var live = new LiveProcesses(source, counters);
        await live.RunAsync();
        Assert.Equal("", live.Message);

        // La primera medida solo sirve para empezar a contar.
        var received = live.Slices.SelectMany(slice => slice.Programs).Where(item => item.Name == "juego").Sum(item => item.Received);
        Assert.Equal(39 * source.Bytes, received);
    });

    [Fact]
    public Task Live_SaysWhenThePermissionIsDenied() => OneThread.RunAsync(async () =>
    {
        var live = new LiveProcesses(new FakeProcesses { Result = null, Denies = true }, new TrafficTests.FakeCounters());
        await live.RunAsync();
        Assert.False(live.IsRunning);
        Assert.Contains("Sin el permiso", live.Message);
    });

    [Fact]
    public Task Usage_ShowsThePercentOfEachProcessAndHoldsTheRowsUnderTheMouse() => OneThread.RunAsync(async () =>
    {
        var source = new FakeProcesses();
        var counters = new TrafficTests.FakeCounters();
        var live = new LiveProcesses(source, counters);
        var panel = new UsagePanel(new TrafficTests.FakeUsage(), counters, live, TimeSpan.FromMilliseconds(5));
        panel.Watch(true);
        var run = live.RunAsync();
        await TrafficTests.WaitAsync(() => live.IsMeasuring && panel.Items.Count == 2 && panel.Slices.Count > 2);
        Assert.InRange(panel.Items.Sum(item => item.Row.Percent), 99.9, 100.1);
        Assert.Contains("Ahora mismo", panel.Title);

        // El orden solo se conserva mientras el ratón está encima.
        panel.Items.HoldsOrder = true;
        var first = panel.Items[0].Row.Name;
        source.Bytes = first == "juego" ? 1 : 10_000_000_000;
        await Task.Delay(100);
        Assert.Equal(first, panel.Items[0].Row.Name);

        live.StopCommand.Execute(null);
        await run;
        panel.Watch(false);
    });

    [Fact]
    public async Task Client_ReadsWhatTheHelperSendsAndEndsIt()
    {
        var admin = new FakeHelper();
        var frames = new System.Collections.Concurrent.ConcurrentQueue<TrafficFrame>();
        using var stop = new CancellationTokenSource();
        var run = new ProcessTrafficClient(admin).RunAsync(frames.Enqueue, stop.Token);
        await TrafficTests.WaitAsync(() => frames.Count > 2);

        // La línea dañada se ignora.
        Assert.All(frames, frame => Assert.Equal([new ProcessBytes(7, 100, 5)], frame.Processes));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(TrafficResult.Done, await admin.Ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Client_StopsWaitingIfThePermissionIsDenied()
    {
        var admin = new FakeHelper { Denies = true };
        Assert.Null(await new ProcessTrafficClient(admin).RunAsync(_ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Names_CoverThisProcess() => Assert.True(new ProcessTrafficClient(new FakeHelper()).ReadNames()[Environment.ProcessId].Length > 0);

    private static byte[] Event(int process, int size, string first, string second)
    {
        var addresses = IPAddress.Parse(first).GetAddressBytes().Concat(IPAddress.Parse(second).GetAddressBytes());
        var data = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(data, process);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), size);
        return [.. data, .. addresses];
    }

    /// <summary>Hace de copia auxiliar, por el mismo canal y sin medir nada.</summary>
    private sealed class FakeHelper : IAdminTask
    {
        public bool Denies { get; init; }

        public TaskCompletionSource<int?> Ended { get; } = new();

        public async Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            await Task.Yield();
            if (Denies)
            {
                return null;
            }

            using var pipe = new NamedPipeClientStream(".", TrafficCommand.Parse(arguments)!, PipeDirection.Out);
            await pipe.ConnectAsync(5000);
            try
            {
                using var writer = new StreamWriter(pipe) { AutoFlush = true };
                await writer.WriteLineAsync("esto no es una medida");
                while (true)
                {
                    await writer.WriteLineAsync(new TrafficFrame(5, [new(7, 100, 5)]).ToString());
                    await Task.Delay(5);
                }
            }
            catch (IOException)
            {
                Ended.SetResult(TrafficResult.Done);
                return TrafficResult.Done;
            }
        }
    }
}

/// <summary>Mide un proceso inventado cada pocos milisegundos.</summary>
internal sealed class FakeProcesses : IProcessTraffic
{
    private long bytes = 1000;

    public bool Denies { get; init; }

    public int? Result { get; init; } = TrafficResult.Done;

    /// <summary>Cuántas medidas da antes de terminar.</summary>
    public int Count { get; init; } = int.MaxValue;

    /// <summary>Lecturas del adaptador. Si se indica, cada medida espera a que se haya leído la anterior.</summary>
    public Func<int>? Reads { get; init; }

    public long Bytes
    {
        get => Interlocked.Read(ref bytes);
        set => Interlocked.Exchange(ref bytes, value);
    }

    public async Task<int?> RunAsync(Action<TrafficFrame> add, CancellationToken cancellation)
    {
        for (var index = 0; !Denies && index < Count; index++)
        {
            await Task.Delay(5, cancellation);
            add(new(5, [new(7, Bytes, 0)]));
            while (Reads is not null && Reads() <= index)
            {
                await Task.Delay(1, cancellation);
            }
        }

        return Result;
    }

    public IReadOnlyDictionary<int, string> ReadNames() => new Dictionary<int, string> { [7] = "juego" };
}
