using System.Collections.Concurrent;
using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core.Tests;

[Trait("Category", "Integration")]
public class WindowsEventSourceTests
{
    // Las comprobaciones usan bool para que un fallo no imprima datos reales del equipo.
    [Fact]
    public void Load_ReadsRealChannelsInOrder()
    {
        var since = DateTime.Now.AddHours(-24);

        var timeline = Timeline.Load(new WindowsEventSource(), ["System", "Application"], new EventFilter(since));

        Assert.Empty(timeline.Failures);
        Assert.True(timeline.Events.All(e => e.TimeCreated >= since));
        Assert.True(timeline.Events.Zip(timeline.Events.Skip(1))
            .All(pair => pair.First.TimeCreated.ToUniversalTime() <= pair.Second.TimeCreated.ToUniversalTime()));
    }

    [Fact]
    public void Load_AppliesEveryFilterToRealEvents()
    {
        var now = DateTime.Now;
        var filter = new EventFilter(now.AddDays(-7))
        {
            Until = now.AddHours(-1),
            Levels = [Severity.Error, Severity.Info],
            Providers = ["service control manager", "O'Brien"],
            Ids = [.. Enumerable.Range(7030, EventQuery.MaxValues)],
        };

        var timeline = Timeline.Load(new WindowsEventSource(), ["System"], filter);

        Assert.Empty(timeline.Failures);
        Assert.True(timeline.Events.All(e =>
            e.TimeCreated >= filter.Since && e.TimeCreated <= filter.Until
            && filter.Levels.Contains(e.Severity)
            && filter.Providers.Contains(e.Provider, StringComparer.OrdinalIgnoreCase)
            && filter.Ids.Contains(e.EventId ?? -1)));
    }

    [Fact]
    public void Load_FindsEveryEventUnderItsOwnSeverityOnly()
    {
        var now = DateTime.Now;
        var filter = new EventFilter(now.AddDays(-7)) { Until = now.AddHours(-1) };
        var all = Load(filter);

        foreach (var severity in Enum.GetValues<Severity>())
        {
            var expected = all.Where(e => e.Severity == severity).Select(e => (e.Channel, e.RecordId));
            var actual = Load(filter with { Levels = [severity] }).Select(e => (e.Channel, e.RecordId));
            Assert.True(expected.SequenceEqual(actual));
        }

        static IReadOnlyList<EventEntry> Load(EventFilter filter) =>
            Timeline.Load(new WindowsEventSource(), ["System", "Application"], filter).Events;
    }

    [Fact]
    public void Load_HidesExactlyTheRequestedEvents()
    {
        var now = DateTime.Now;
        var filter = new EventFilter(now.AddDays(-7)) { Until = now.AddHours(-1) };
        var all = Load(filter);
        if (all.Count == 0)
        {
            return;
        }

        // Muchos a la vez, porque pasarlos a la consulta de Windows bloqueaba su servicio de eventos.
        var others = Enumerable.Range(1, 30).Select(i => new HiddenEvent($"Inventado{i}", i));
        var sample = all[^1];
        foreach (var hidden in new HiddenEvent[] { new(sample.Provider.ToUpperInvariant(), null), new(null, sample.EventId), new(sample.Provider, sample.EventId) })
        {
            var expected = all.Where(e => !hidden.Matches(e.Provider, e.EventId)).Select(e => (e.Channel, e.RecordId));
            var actual = Load(filter with { Hidden = [hidden, .. others] }).Select(e => (e.Channel, e.RecordId));
            Assert.True(expected.SequenceEqual(actual));
        }

        static IReadOnlyList<EventEntry> Load(EventFilter filter) =>
            Timeline.Load(new WindowsEventSource(), ["System", "Application"], filter).Events;
    }

    // Sigue desde un punto anterior: Windows entrega eventos que ya existen y no hace falta escribir ninguno.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Follow_DeliversEverythingAfterPosition(bool onlyInfo)
    {
        var source = new WindowsEventSource();
        var (position, first, last) = FindOlderPosition("System", 200);
        var filter = new EventFilter(DateTime.MinValue) { Levels = onlyInfo ? [Severity.Info] : [] };
        var delivered = new ConcurrentQueue<long>();
        var errors = new ConcurrentQueue<Exception>();

        // Los pendientes llegan antes de que Follow vuelva.
        using (source.Follow("System", filter, position, entry => delivered.Enqueue(entry.RecordId), errors.Enqueue))
        {
        }

        // Se descartan los escritos mientras corre la prueba.
        Assert.Empty(errors);
        Assert.True(ReadIds("System", filter, first, last).SequenceEqual(delivered.Where(id => id <= last)));
    }

    [Fact]
    public void Follow_SkipsHiddenEvents()
    {
        var source = new WindowsEventSource();
        var (position, _, _) = FindOlderPosition("System", 200);
        var all = Follow([]);
        if (all.Count == 0)
        {
            return;
        }

        var hidden = new HiddenEvent(all[^1].Provider, all[^1].EventId);
        var expected = all.Where(e => !hidden.Matches(e.Provider, e.EventId)).Select(e => e.RecordId).ToHashSet();
        Assert.True(expected.IsSubsetOf(Follow([hidden]).Select(e => e.RecordId)));
        Assert.DoesNotContain(Follow([hidden]).Select(e => hidden.Matches(e.Provider, e.EventId)), found => found);

        List<EventEntry> Follow(HiddenEvent[] hide)
        {
            var delivered = new ConcurrentQueue<EventEntry>();
            using (source.Follow("System", new EventFilter(DateTime.MinValue) { Hidden = hide }, position, delivered.Enqueue, _ => { }))
            {
            }

            return [.. delivered];
        }
    }

    private static (EventBookmark? Position, long First, long Last) FindOlderPosition(string channel, int back)
    {
        using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName) { ReverseDirection = true });
        (EventBookmark? Position, long First, long Last) result = (null, 0, 0);
        for (var i = 0; i < back && reader.ReadEvent() is { } record; i++)
        {
            using (record)
            {
                var id = record.RecordId ?? 0;
                result = (record.Bookmark, id, i == 0 ? id : result.Last);
            }
        }

        return result;
    }

    private static List<long> ReadIds(string channel, EventFilter filter, long after, long last)
    {
        var ids = new List<long>();
        using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName, EventQuery.Build(filter)));
        while (reader.ReadEvent() is { } record)
        {
            using (record)
            {
                if (record.RecordId > after && record.RecordId <= last)
                {
                    ids.Add(record.RecordId.Value);
                }
            }
        }

        return ids;
    }

    [Fact]
    public void Load_ReturnsTheSameWithAndWithoutSlices()
    {
        var now = DateTime.Now;
        var filter = new EventFilter(now.AddDays(-7)) { Until = now.AddHours(-1) };
        var source = new WindowsEventSource();

        var whole = new[] { "System", "Application" }.SelectMany(channel => source.Read(channel, filter)).Select(Describe);
        var sliced = Timeline.Load(source, ["System", "Application"], filter).Events.Select(Describe).ToList();

        Assert.Equal(sliced.Count, sliced.Distinct().Count());
        Assert.True(whole.ToHashSet().SetEquals(sliced));

        static (string, long, DateTime, string?) Describe(EventEntry e) => (e.Channel, e.RecordId, e.TimeCreated, e.Message);
    }

    // Un corte en el milisegundo de un evento real no debe perderlo ni repetirlo. Windows no distingue nada menor.
    [Fact]
    public void Read_SplitsExactlyAtAnEvent()
    {
        var now = DateTime.Now;
        var filter = new EventFilter(now.AddDays(-7)) { Until = now.AddHours(-1) };
        var source = new WindowsEventSource();
        var all = source.Read("System", filter).ToList();
        if (all.Count == 0)
        {
            return;
        }

        var time = all[all.Count / 2].TimeCreated.ToUniversalTime();
        var cut = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMillisecond));
        var before = source.Read("System", filter with { Until = cut.AddTicks(-1) }).Select(e => e.RecordId);
        var after = source.Read("System", filter with { Since = cut }).Select(e => e.RecordId).ToList();

        Assert.True(after.Count(id => id == all[all.Count / 2].RecordId) == 1);
        Assert.True(all.Select(e => e.RecordId).Order().SequenceEqual(before.Concat(after).Order()));
    }

    [Fact]
    public void ReadXml_FindsExactEvent()
    {
        var source = new WindowsEventSource();
        if (Timeline.Load(source, ["System"], new EventFilter(DateTime.Now.AddDays(-7))).Events.LastOrDefault() is not { } entry)
        {
            return;
        }

        Assert.True(source.ReadXml(entry)?.Contains($"<EventRecordID>{entry.RecordId}</EventRecordID>"));
        Assert.True(source.ReadXml(entry with { TimeCreated = entry.TimeCreated.AddSeconds(1) }) is null);
    }

    [Fact]
    public void Load_ReportsMissingChannel()
    {
        var timeline = Timeline.Load(new WindowsEventSource(), ["WinMessages-NoExiste"], new EventFilter(DateTime.Now));

        Assert.Equal("no existe", Assert.Single(timeline.Failures).Reason);
    }
}
