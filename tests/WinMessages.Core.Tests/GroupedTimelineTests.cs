using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core.Tests;

public class GroupedTimelineTests
{
    private static readonly DateTime Start = new(2026, 12, 26, 8, 0, 0);
    private static readonly string[] Both = ["System", "Application"];

    [Fact]
    public void Load_MatchesGroupingEverything()
    {
        // Datos inventados siempre iguales: desordenados, con empates y con todas las diferencias que separan grupos.
        var random = new Random(7);
        var events = Enumerable.Range(0, 2000).Select(i => Entry(random.Next(300), i) with
        {
            Channel = Both[random.Next(2)],
            Provider = random.Next(3) switch { 0 => "disk", 1 => "Disk", _ => "Inventado" },
            EventId = random.Next(3) is 0 ? null : random.Next(3) * 153,
            Level = (byte)random.Next(6),
            IsAuditFailure = random.Next(4) == 0,
            Message = random.Next(5) == 0 ? null : $"mensaje {i}",
        }).ToList();
        var source = new HeaderSource(events);
        var filter = new EventFilter(Start);

        var expected = Timeline.Load(source, Both, filter).Events;
        var actual = GroupedTimeline.Load(source, Both, filter);

        foreach (var csv in new[] { false, true })
        {
            Assert.Equal(EventLines.Create(expected, grouped: true, csv, ';'), EventLines.Create(actual, csv, ';'));
        }

        Assert.Equal(
            EventLines.Create(expected, grouped: true, csv: false, ';', explained: true),
            EventLines.Create(actual, csv: false, ';', explained: true));
        Assert.Equal(2000, actual.EventCount);
        Assert.Empty(actual.Failures);
    }

    [Fact]
    public void Load_GeneratesOnlyTheMessagesItShows()
    {
        var source = new HeaderSource([Entry(9, 4), Entry(5, 3), Entry(5, 2) with { EventId = 7 }, Entry(1, 1)]);

        var timeline = GroupedTimeline.Load(source, ["System"], new EventFilter(Start));

        Assert.Equal(2, source.MessagesRead);
        Assert.Equal([(1, "m2"), (3, "m4")], timeline.Groups.Select(group => (group.Count, group.Latest.Message)));
        Assert.Equal(Start.AddMinutes(1), timeline.Groups[1].First);
    }

    [Fact]
    public void Load_ReadsAgainWhenALaterEventAppears()
    {
        var source = new HeaderSource([Entry(5, 9), Entry(8, 1), Entry(6, 2)]);

        var group = Assert.Single(GroupedTimeline.Load(source, ["System"], new EventFilter(Start)).Groups);

        Assert.Equal((3, "m1", Start.AddMinutes(5)), (group.Count, group.Latest.Message, group.First));
    }

    [Fact]
    public void Load_SearchesInEveryMessage()
    {
        var source = new HeaderSource([Entry(9, 3), Entry(5, 2) with { Message = "disco lleno" }, Entry(1, 1)]);

        var timeline = GroupedTimeline.Load(source, ["System"], new EventFilter(Start) { Search = "DISCO" });

        Assert.Equal((1, "disco lleno"), (timeline.EventCount, Assert.Single(timeline.Groups).Latest.Message));
    }

    [Fact]
    public void Load_KeepsWhatWasReadBeforeAFailure()
    {
        var source = new HeaderSource([Entry(9, 2), Entry(5, 1)]) { Error = new EventLogException() };

        var timeline = GroupedTimeline.Load(source, ["System"], new EventFilter(Start));

        Assert.Equal(2, timeline.EventCount);
        Assert.Equal("System", Assert.Single(timeline.Failures).Channel);
    }

    [Fact]
    public void Load_AcceptsNoEvents()
    {
        var timeline = GroupedTimeline.Load(new HeaderSource([]), Both, new EventFilter(Start));

        Assert.Equal(0, timeline.EventCount);
        Assert.Empty(EventLines.Create(timeline, csv: false, ';', explained: true));
        Assert.Throws<ArgumentException>(() => EventLines.Create(timeline, csv: true, ';', explained: true));
    }

    // Usa bool para que un fallo no imprima datos reales del equipo.
    [Fact]
    [Trait("Category", "Integration")]
    public void Load_MatchesGroupingEverythingWithRealEvents()
    {
        var now = DateTime.Now;
        var all = new EventFilter(now.AddDays(-7)) { Until = now.AddHours(-1) };
        var source = new LocalSource();
        foreach (var filter in new[] { all, all with { Levels = [Severity.Info] }, all with { Hidden = [new(null, 10016)] } })
        {
            var expected = EventLines.Create(Timeline.Load(source, Both, filter).Events, grouped: true, csv: false, ';', explained: true);
            var actual = EventLines.Create(GroupedTimeline.Load(source, Both, filter), csv: false, ';', explained: true);
            Assert.True(expected.SequenceEqual(actual));
        }
    }

    private static EventEntry Entry(int minutes, long recordId) =>
        new(Start.AddMinutes(minutes), "System", recordId, "EQUIPO", "Disk", 153, 3, $"m{recordId}");

    /// <summary>Como el origen real: el evento completo solo se puede pedir mientras es el actual.</summary>
    private sealed class HeaderSource(IReadOnlyList<EventEntry> events) : IEventSource
    {
        public int MessagesRead { get; private set; }

        public Exception? Error { get; init; }

        public IEnumerable<EventEntry> Read(string channel, EventFilter filter) => events.Where(e => e.Channel == channel);

        public IEnumerable<EventHeader> ReadHeaders(string channel, EventFilter filter)
        {
            foreach (var entry in Read(channel, filter))
            {
                var isCurrent = true;
                yield return EventHeader.From(entry) with
                {
                    ReadEntry = () =>
                    {
                        Assert.True(isCurrent);
                        MessagesRead++;
                        return entry;
                    },
                };
                isCurrent = false;
            }

            if (Error is not null)
            {
                throw Error;
            }
        }
    }
}
