using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core.Tests;

public class TimelineTests
{
    private static readonly DateTime Noon = new(2026, 12, 27, 12, 0, 0);

    [Fact]
    public void Load_MergesChannelsWithNewestLast()
    {
        var source = new FakeSource
        {
            ["System"] = () => [Entry("System", 1, 5), Entry("System", 2, 1)],
            ["Application"] = () => [Entry("Application", 9, 3)],
        };

        var timeline = Load(source);

        Assert.Equal([2, 9, 1], timeline.Events.Select(e => e.RecordId));
        Assert.Empty(timeline.Failures);
    }

    [Fact]
    public void Load_BreaksTiesByChannelThenRecordId()
    {
        var source = new FakeSource
        {
            ["System"] = () => [Entry("System", 2, 0), Entry("System", 1, 0)],
            ["Application"] = () => [Entry("Application", 7, 0)],
        };

        Assert.Equal(
            [("Application", 7L), ("System", 1L), ("System", 2L)],
            Load(source).Events.Select(e => (e.Channel, e.RecordId)));
    }

    [Fact]
    public void Load_StoresRepeatedTextsOnce()
    {
        // Cada evento llega con su propia copia de los textos.
        static EventEntry Copy(int id, string? message) => Entry("System", id, id) with
        {
            Provider = new string("Disk".AsSpan()),
            Message = message is null ? null : new string(message.AsSpan()),
            Properties = [new string("dato".AsSpan()), ""],
        };
        var source = new FakeSource { ["System"] = () => [Copy(1, "texto"), Copy(2, "texto"), Copy(3, null)], ["Application"] = () => [] };

        var events = Load(source).Events;

        Assert.Same(events[0].Message, events[1].Message);
        Assert.Same(events[0].Provider, events[2].Provider);
        Assert.Same(events[0].Properties[0], events[2].Properties[0]);
        Assert.Equal(["texto", "texto", null], events.Select(entry => entry.Message));
        Assert.All(events, entry => Assert.Equal(["dato", ""], entry.Properties));
    }

    // Windows decide el texto de esta excepción, y depende del idioma.
    private static readonly EventLogException ReadError = new();

    public static TheoryData<Exception, string> ReadErrors => new()
    {
        { new UnauthorizedAccessException(), "sin permiso" },
        { new EventLogNotFoundException("x"), "no existe" },
        { ReadError, $"error de lectura: {ReadError.Message}" },
    };

    [Theory]
    [MemberData(nameof(ReadErrors))]
    public void Load_KeepsOtherChannelsWhenOneFails(Exception error, string reason)
    {
        var source = new FakeSource
        {
            ["System"] = () => throw error,
            ["Application"] = () => [Entry("Application", 1, 0)],
        };

        var timeline = Load(source);

        Assert.Single(timeline.Events);
        Assert.Equal(new ChannelFailure("System", reason), Assert.Single(timeline.Failures));
    }

    [Fact]
    public void Load_KeepsEventsReadBeforeFailure()
    {
        static IEnumerable<EventEntry> FailHalfway()
        {
            yield return Entry("System", 1, 0);
            throw new EventLogException("fallo");
        }

        var timeline = Load(new FakeSource { ["System"] = FailHalfway, ["Application"] = () => [] });

        Assert.Single(timeline.Events);
        Assert.Single(timeline.Failures);
    }

    [Fact]
    public void Load_ReadsChannelsAtTheSameTime()
    {
        // Cada canal espera al otro: leídos de uno en uno, la espera se agotaría.
        using var bothReading = new Barrier(2);
        IEnumerable<EventEntry> Meet(string channel)
        {
            Assert.True(bothReading.SignalAndWait(TimeSpan.FromSeconds(10)));
            yield return Entry(channel, 1, 0);
        }

        var timeline = Load(new FakeSource
        {
            ["System"] = () => Meet("System"),
            ["Application"] = () => Meet("Application"),
        });

        Assert.Equal(["Application", "System"], timeline.Events.Select(e => e.Channel));
    }

    [Fact]
    public void Load_ReportsFailuresInRequestedOrder()
    {
        using var applicationFailed = new ManualResetEventSlim();
        var source = new FakeSource
        {
            ["System"] = () =>
            {
                Assert.True(applicationFailed.Wait(TimeSpan.FromSeconds(10)));
                throw new UnauthorizedAccessException();
            },
            ["Application"] = () =>
            {
                applicationFailed.Set();
                throw new EventLogNotFoundException("x");
            },
        };

        Assert.Equal(["System", "Application"], Load(source).Failures.Select(f => f.Channel));
    }

    [Fact]
    public void Load_KeepsEventsWithoutLevelMessageOrDate()
    {
        var bare = Entry("System", 1, 0) with { Level = 0, Message = null, TimeCreated = DateTime.MinValue };

        var timeline = Load(new FakeSource { ["System"] = () => [bare], ["Application"] = () => [] });

        Assert.Equal(bare, Assert.Single(timeline.Events));
    }

    [Theory]
    [InlineData("OPERACIÓN", new long[] { 1 })]
    [InlineData("disco 0", new long[] { 2 })]
    [InlineData("nada", new long[0])]
    public void Load_SearchesShownTextIgnoringCase(string search, long[] expected)
    {
        var source = new FakeSource
        {
            ["System"] = () =>
            [
                Entry("System", 1, 0) with { Message = "Se reintentó la operación" },
                Entry("System", 2, 1) with { Message = null, Properties = ["disco 0"] },
            ],
            ["Application"] = () => [],
        };

        Assert.Equal(expected, Load(source, search).Events.Select(e => e.RecordId));
    }

    private static Timeline Load(IEventSource source, string? search = null) =>
        Timeline.Load(source, ["System", "Application"], new EventFilter(Noon) { Search = search });

    private static EventEntry Entry(string channel, long recordId, int minutes) =>
        new(Noon.AddMinutes(minutes), channel, recordId, "EQUIPO", "Prueba", 1, 4, "mensaje");

    [Fact]
    public void Load_StopsWhenCancelledEvenIfNothingMatches()
    {
        using var stop = new CancellationTokenSource();
        var read = 0;
        IEnumerable<EventEntry> Endless()
        {
            while (read < 1000)
            {
                if (++read == 5)
                {
                    stop.Cancel();
                }

                yield return new(DateTime.Now, "System", read, "EQUIPO", "Prueba", 1, 4, "mensaje");
            }
        }

        Assert.ThrowsAny<OperationCanceledException>(() => Timeline.Load(
            new FakeSource { ["System"] = Endless }, ["System"], new EventFilter(DateTime.MinValue) { Search = "nada" }, stop.Token));
        Assert.Equal(5, read);
    }

    private sealed class FakeSource : Dictionary<string, Func<IEnumerable<EventEntry>>>, IEventSource
    {
        public IEnumerable<EventEntry> Read(string channel, EventFilter filter) => this[channel]();
    }
}
