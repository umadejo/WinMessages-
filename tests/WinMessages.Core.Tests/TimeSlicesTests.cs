using System.Collections.Concurrent;
using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core.Tests;

public class TimeSlicesTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Split_LeavesNoGapsOrOverlaps()
    {
        var filter = new EventFilter(Now.AddDays(-8)) { Ids = [7], Search = "x" };

        var slices = Split(filter, oldest: Now.AddDays(-90));

        Assert.Equal(TimeSlices.Count, slices.Count);
        Assert.Equal(filter.Since, slices[0].Since);
        Assert.Null(slices[^1].Until);
        Assert.Equal(Now.AddDays(-6), slices[1].Since);
        Assert.All(slices.Zip(slices.Skip(1)), pair => Assert.Equal(pair.Second.Since, pair.First.Until!.Value.AddTicks(1)));
        Assert.All(slices, slice => Assert.Equal(filter, slice with { Since = filter.Since, Until = null }));
    }

    [Fact]
    public void Split_CutsAtWholeMilliseconds()
    {
        var slices = Split(new EventFilter(Now.AddDays(-7).AddTicks(-1234567)), oldest: Now.AddDays(-90));

        Assert.All(slices.Skip(1), slice => Assert.Equal(0, slice.Since.Ticks % TimeSpan.TicksPerMillisecond));
    }

    [Fact]
    public void Split_StartsAtTheOldestEventButKeepsTheOriginalLimits()
    {
        var filter = new EventFilter(DateTime.MinValue) { Until = Now.AddDays(-2) };

        var slices = Split(filter, oldest: Now.AddDays(-10));

        Assert.Equal(DateTime.MinValue, slices[0].Since);
        Assert.Equal(Now.AddDays(-8), slices[1].Since);
        Assert.Equal(filter.Until, slices[^1].Until);
    }

    [Theory]
    [InlineData(2, 90)] // Rango corto.
    [InlineData(30, 1)] // Registro con pocos días.
    [InlineData(30, -5)] // Fecha futura.
    [InlineData(30, null)] // Vacío o archivo de texto.
    public void Split_KeepsShortRangesWhole(int days, int? oldestDays)
    {
        var filter = new EventFilter(Now.AddDays(-days));

        Assert.Same(filter, Assert.Single(Split(filter, oldestDays is { } value ? Now.AddDays(-value) : null)));
    }

    [Fact]
    public void Split_DoesNotDependOnTheClockChange()
    {
        // Rango que cruza el cambio de hora de octubre en Europa.
        var since = new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Local);
        var slices = Split(new EventFilter(since) { Until = since.AddDays(4) }, oldest: since.AddDays(-30));

        Assert.Equal(TimeSlices.Count, slices.Count);
        Assert.All(slices.Skip(1), slice => Assert.Equal(DateTimeKind.Utc, slice.Since.Kind));
        Assert.All(slices.Zip(slices.Skip(1)), pair => Assert.Equal(pair.Second.Since, pair.First.Until!.Value.AddTicks(1)));
    }

    [Fact]
    public void Load_JoinsSlicesWithEventsAtTheCuts()
    {
        var since = DateTime.UtcNow.Date.AddDays(-9);
        var filter = new EventFilter(since) { Until = since.AddDays(8) };

        // Uno en cada corte, uno un instante antes y los dos extremos.
        var times = new[] { 0, 2, 4, 6, 8 }.SelectMany(day => new[] { since.AddDays(day), since.AddDays(day).AddTicks(-1) }).ToList();
        var source = new SlicedSource(since, slice => times
            .Select((time, i) => Entry(time, i))
            .Where(e => e.TimeCreated >= slice.Since && e.TimeCreated <= slice.Until));

        var events = Timeline.Load(source, ["System"], filter).Events;

        Assert.Equal(TimeSlices.Count, source.Reads.Count);
        Assert.Equal(times.Where(time => time >= since).Order(), events.Select(e => e.TimeCreated));
    }

    [Fact]
    public void Load_ReportsAChannelOnceAndKeepsTheOtherSlices()
    {
        var since = DateTime.UtcNow.AddDays(-8);
        var source = new SlicedSource(since, slice =>
            slice.Since == since || slice.Until is null ? [Entry(slice.Since, 1)] : throw new EventLogException("fallo"));

        var timeline = Timeline.Load(source, ["System"], new EventFilter(since));

        Assert.Equal(2, timeline.Events.Count);
        Assert.Equal("System", Assert.Single(timeline.Failures).Channel);
    }

    [Fact]
    public void Load_ReportsWhenTheOldestEventCannotBeRead()
    {
        var source = new SlicedSource(null, _ => throw new UnauthorizedAccessException());

        Assert.True(Assert.Single(Timeline.Load(source, ["Security"], new EventFilter(DateTime.UtcNow.AddDays(-8))).Failures).IsAccessDenied);
        Assert.Single(source.Reads);
    }

    [Fact]
    public void Load_CancelsEverySlice()
    {
        using var stop = new CancellationTokenSource();
        var since = DateTime.UtcNow.AddDays(-8);
        var read = 0;
        IEnumerable<EventEntry> Endless(EventFilter slice)
        {
            for (var i = 0; i < 1_000_000; i++)
            {
                if (Interlocked.Increment(ref read) == 100)
                {
                    stop.Cancel();
                }

                yield return Entry(slice.Since, i);
            }
        }

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Timeline.Load(new SlicedSource(since, Endless), ["System"], new EventFilter(since), stop.Token));
        Assert.True(read < 1_000_000);
    }

    private static IReadOnlyList<EventFilter> Split(EventFilter filter, DateTime? oldest) =>
        TimeSlices.Split(new OldestSource(oldest), "System", filter, Now);

    private static EventEntry Entry(DateTime time, long id) => new(time, "System", id, "EQUIPO", "Prueba", 1, 4, "mensaje");

    private sealed class OldestSource(DateTime? oldest) : IEventSource
    {
        public IEnumerable<EventEntry> Read(string channel, EventFilter filter) => [];

        public DateTime? GetOldest(string channel) => oldest;
    }

    private sealed class SlicedSource(DateTime? oldest, Func<EventFilter, IEnumerable<EventEntry>> read) : IEventSource
    {
        public ConcurrentQueue<EventFilter> Reads { get; } = [];

        public IEnumerable<EventEntry> Read(string channel, EventFilter filter)
        {
            Reads.Enqueue(filter);
            return read(filter);
        }

        // Sin fecha, el canal no se deja leer.
        public DateTime? GetOldest(string channel) => oldest ?? throw new UnauthorizedAccessException();
    }
}
