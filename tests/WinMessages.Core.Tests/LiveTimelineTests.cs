using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core.Tests;

public class LiveTimelineTests
{
    private static readonly DateTime Noon = new(2026, 12, 27, 12, 0, 0);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly FakeSource source = new();
    private readonly List<long> existing = [];
    private readonly List<long> added = [];
    private readonly List<ChannelFailure> failures = [];

    [Fact]
    public void Run_SkipsEventsAlreadyShownWhileLoading()
    {
        source.Existing["System"] = [Entry("System", 1), Entry("System", 2)];
        source.OnFollow["System"] = (onEvent, _) =>
        {
            onEvent(Entry("System", 2));
            onEvent(Entry("System", 3));
        };

        Assert.True(Run(["System"], stopAfter: 1));

        Assert.Equal([1, 2], existing);
        Assert.Equal([3], added);
    }

    [Fact]
    public void Run_ShowsReusedRecordIdAfterLogIsCleared()
    {
        source.Existing["System"] = [Entry("System", 1)];
        source.OnFollow["System"] = (onEvent, _) => onEvent(Entry("System", 1) with { TimeCreated = Noon.AddHours(1) });

        Assert.True(Run(["System"], stopAfter: 1));

        Assert.Equal([1], added);
    }

    [Fact]
    public void Run_TakesPositionBeforeLoading()
    {
        source.Existing["System"] = [];
        source.OnFollow["System"] = (onEvent, _) => onEvent(Entry("System", 1));

        Run(["System"], stopAfter: 1);

        Assert.Equal(["posición System", "lectura System", "seguimiento System"], source.Calls);
    }

    [Fact]
    public void Run_AppliesSearchToNewEvents()
    {
        source.Existing["System"] = [];
        source.OnFollow["System"] = (onEvent, _) =>
        {
            onEvent(Entry("System", 1));
            onEvent(Entry("System", 2) with { Message = "el DISCO falla" });
        };

        Run(["System"], stopAfter: 1, search: "disco");

        Assert.Equal([2], added);
    }

    [Fact]
    public void Run_MergesEventsFromOtherThreads()
    {
        foreach (var channel in new[] { "System", "Application" })
        {
            source.Existing[channel] = [];
            source.OnFollow[channel] = (onEvent, _) => Task.Run(() =>
            {
                for (var i = 1; i <= 100; i++)
                {
                    onEvent(Entry(channel, i));
                }
            });
        }

        Assert.True(Run(["System", "Application"], stopAfter: 200));

        Assert.Equal(200, added.Count);
        Assert.Equal(2, source.Released);
    }

    [Fact]
    public void Run_KeepsFollowingOtherChannelsWhenOneFails()
    {
        source.Existing["Application"] = [];
        source.Existing["Setup"] = [];
        source.OnFollow["Application"] = (_, onError) => onError(new UnauthorizedAccessException());
        source.OnFollow["Setup"] = (onEvent, _) => onEvent(Entry("Setup", 1));

        // "System" falla desde el principio, y solo debe avisarse una vez.
        Assert.True(Run(["System", "Application", "Setup"], stopAfter: 1));

        Assert.Equal([new("System", "no existe"), new("Application", "sin permiso")], failures);
        Assert.Equal([1], added);
        Assert.Equal(2, source.Released);
    }

    [Fact]
    public void Run_EndsWhenNoChannelIsLeft()
    {
        source.Existing["Application"] = [];
        source.OnFollow["Application"] = (_, onError) => onError(new UnauthorizedAccessException());

        Assert.False(Run(["System", "Application"], stopAfter: 1));

        Assert.Equal(2, failures.Count);
    }

    private bool Run(string[] channels, int stopAfter, string? search = null)
    {
        // El límite de tiempo evita que un fallo deje la prueba esperando para siempre.
        using var stop = new CancellationTokenSource(Limit);
        return LiveTimeline.Run(
            source,
            channels,
            new EventFilter(Noon) { Search = search },
            timeline =>
            {
                existing.AddRange(timeline.Events.Select(entry => entry.RecordId));
                failures.AddRange(timeline.Failures);
            },
            entry =>
            {
                added.Add(entry.RecordId);
                if (added.Count == stopAfter)
                {
                    stop.Cancel();
                }
            },
            failures.Add,
            stop.Token);
    }

    private static EventEntry Entry(string channel, long recordId) =>
        new(Noon, channel, recordId, "EQUIPO", "Prueba", 1, 4, "mensaje");

    private sealed class FakeSource : ILiveEventSource
    {
        public Dictionary<string, EventEntry[]> Existing { get; } = [];

        public Dictionary<string, Action<Action<EventEntry>, Action<Exception>>> OnFollow { get; } = [];

        public List<string> Calls { get; } = [];

        public int Released { get; private set; }

        public EventBookmark? GetPosition(string channel)
        {
            Calls.Add($"posición {channel}");
            return Existing.ContainsKey(channel) ? null : throw new EventLogNotFoundException("x");
        }

        public IEnumerable<EventEntry> Read(string channel, EventFilter filter)
        {
            lock (Calls)
            {
                Calls.Add($"lectura {channel}");
            }

            return Existing.TryGetValue(channel, out var events) ? events : throw new EventLogNotFoundException("x");
        }

        public IDisposable Follow(
            string channel, EventFilter filter, EventBookmark? position, Action<EventEntry> onEvent, Action<Exception> onError)
        {
            Calls.Add($"seguimiento {channel}");
            OnFollow[channel](onEvent, onError);
            return new Release(() => Released++);
        }

        private sealed class Release(Action action) : IDisposable
        {
            public void Dispose() => action();
        }
    }
}
