using System.Buffers.Binary;
using System.Text;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class PagingTests
{
    private const long Second = TimeSpan.TicksPerSecond;
    private const long Address = 0x7000_0000;

    // En los programas de 32 bits, las direcciones ocupan la mitad y pueden pasar de 2 GB.
    [Theory]
    [InlineData(8, Address)]
    [InlineData(4, Address)]
    [InlineData(4, 0xF000_0000L)]
    public void Parser_ReadsTheCounters(int pointerSize, long address)
    {
        var data = Build(pointerSize, address, (0, 0, "", 0, 0), (4, 5, "System", 7, 90), (812, 9, "Juego.EXE", 3_000_000_000, 4_000_000_000), (813, 9, "a\nb.exe", 1, 2));
        var counters = PagingParser.Parse(data, address, pointerSize);
        Assert.Equal(new PagingCounter(4, 5, "System", 7, 90, Read: 40, Written: 40_000_000_000), counters[0]);
        Assert.Equal(new PagingCounter(812, 9, "Juego", 3_000_000_000, 4_000_000_000, Read: 8120, Written: 8_120_000_000_000), counters[1]);
        Assert.DoesNotContain('\n', counters[2].Name);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(4)]
    public void Parser_SurvivesDamagedLists(int pointerSize)
    {
        var good = Build(pointerSize, Address, (4, 5, "System", 7, 90), (812, 9, "juego.exe", 3, 4));
        var random = new Random(7);
        for (var attempt = 0; attempt < 5000; attempt++)
        {
            var data = good[..random.Next(good.Length + 1)];
            for (var change = random.Next(6); change > 0 && data.Length > 0; change--)
            {
                data[random.Next(data.Length)] = (byte)random.Next(256);
            }

            try
            {
                PagingParser.Parse(data, Address, pointerSize);
            }
            catch (InvalidDataException)
            {
                // Es lo único que puede lanzar.
            }
        }
    }

    [Fact]
    public void Plausible_OnlyIfWhatIsKnownMatches()
    {
        PagingCounter[] good = [new(10, 77, "propio", 1, 5), new(11, 1, "otro", 0, 9)];
        Assert.True(PagingParser.IsPlausible(good, 10, 77));
        Assert.False(PagingParser.IsPlausible(good, 10, 78));
        Assert.False(PagingParser.IsPlausible(good, 12, 77));
        Assert.False(PagingParser.IsPlausible([good[0], good[1] with { DiskReads = 10 }], 10, 77));
        Assert.False(PagingParser.IsPlausible([], 10, 77));
    }

    [Fact]
    public void Tracker_JoinsProcessesAndRemembersTheTotal()
    {
        var tracker = new PagingTracker();
        var chrome = tracker.GetTotal("chrome");
        Assert.Equal("—", chrome.Text);
        Assert.Null(tracker.Add(100 * Second, [new(1, 1, "chrome", 50, 0), new(2, 1, "Chrome", 10, 0), new(3, 1, "quieto", 900, 0)]));
        Assert.Equal(0, chrome.Value);

        var rates = tracker.Add(102 * Second, [new(1, 1, "chrome", 60, 0), new(2, 1, "Chrome", 40, 0), new(3, 1, "quieto", 900, 0)])!;
        Assert.Equal(new PagingRate("chrome", 20), Assert.Single(rates));
        Assert.Empty(tracker.Add(104 * Second, [new(1, 1, "chrome", 60, 0)])!);
        Assert.Equal((40, "40"), (chrome.Value, chrome.Text));
        Assert.Same(chrome, tracker.GetTotal("CHROME"));
        Assert.Equal(0, tracker.GetTotal("otro").Value);
    }

    [Fact]
    public void Tracker_DoesNotInventReads()
    {
        var tracker = new PagingTracker();
        tracker.Add(100 * Second, [new(1, 1, "viejo", uint.MaxValue - 1, 0)]);

        // El contador da la vuelta, un número se reutiliza, uno es nuevo y otro ya existía y faltaba.
        var rates = tracker.Add(101 * Second, [new(1, 1, "viejo", 3, 0), new(2, 101 * Second, "nuevo", 6, 0), new(3, 50 * Second, "faltaba", 9000, 0)])!;
        Assert.Equal([("nuevo", 6d), ("viejo", 5d)], rates.Select(rate => (rate.Name, rate.Rate)));

        // Tras un rato sin mirar no hay «por segundo», pero el total sigue.
        Assert.Null(tracker.Add(500 * Second, [new(1, 1, "viejo", 13, 0)]));
        Assert.Equal(15, tracker.GetTotal("viejo").Value);
    }

    [Fact]
    public void Tracker_FindsNamesChangedByTheCounters()
    {
        var tracker = new PagingTracker();
        tracker.Add(0, []);
        tracker.Add(Second, [new(1, 0, "app (32) #2", 4, 0)]);
        Assert.Equal(4, tracker.GetTotal("app [32] _2").Value);
    }

    [Fact]
    public void Report_ShowsTheTopFiveOnAStableScale()
    {
        var tracker = new PagingTracker();
        tracker.Add(0, []);
        var rates = tracker.Add(Second, [.. Enumerable.Range(1, 8).Select(id => new PagingCounter(id, 0, $"p{id}", (uint)id, 0))])!;
        Assert.Equal(["p8", "p7", "p6", "p5", "p4"], rates.Select(rate => rate.Name));
        Assert.Equal((20, 100, 500_000), (PagingReport.GetScale(rates), PagingReport.GetScale([new("a", 21)]), PagingReport.GetScale([new("a", 500_000)])));
        Assert.Equal((0.4, "8 por segundo"), (PagingReport.ToBars(rates)[0].First, PagingReport.ToBars(rates)[0].Text));
        Assert.Empty(PagingReport.ToBars([]));
    }

    [Fact]
    public void Report_ExplainsWhatIsStoredButNotUsed() =>
        Assert.Contains("625 MB paginados están guardados en el disco, pero nadie los está pidiendo", PagingReport.DescribeQuiet(625L << 20));

    [Fact]
    public async Task Panel_SaysWhoPagesNobodyOrUnavailable()
    {
        var reader = new FakeReader();
        var panel = new LoadPanel(reader, TimeSpan.FromHours(1));
        await panel.SampleAsync();
        reader.Reads = 30;
        await panel.SampleAsync();
        Assert.Equal("juego", Assert.Single(panel.Paging).Label);
        Assert.Equal("", panel.PagingEmpty);
        Assert.Contains("juego\t30 por segundo", panel.Text);

        await panel.SampleAsync();
        Assert.Empty(panel.Paging);
        Assert.Equal("Ningún programa está leyendo del disco ahora.", panel.PagingEmpty);
        Assert.Equal(30, panel.GetPagingTotal("juego").Value);

        reader.IsAvailable = false;
        await panel.SampleAsync();
        Assert.Contains("No disponible", panel.PagingEmpty);
        Assert.NotEmpty(panel.Cores);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_MatchesThisComputer()
    {
        var reader = new PagingReader();
        var counters = reader.Read();
        Assert.NotNull(counters);
        Assert.Contains(counters, counter => counter.Id == 4 && counter.Name == "System");
        Assert.NotNull(reader.Read());
    }

    private static byte[] Build(int pointerSize, long address, params (int Id, long Start, string Name, uint DiskReads, uint Faults)[] items)
    {
        var (nameAt, idAt, faultsAt, readAt, writtenAt) = pointerSize == 8 ? (0x40, 0x50, 0x80, 0xE8, 0xF0) : (0x3C, 0x44, 0x60, 0xA0, 0xA8);
        void WritePointer(byte[] item, int offset, long value)
        {
            if (pointerSize == 8)
            {
                BinaryPrimitives.WriteInt64LittleEndian(item.AsSpan(offset), value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(item.AsSpan(offset), (uint)value);
            }
        }

        var data = new List<byte>();
        for (var index = 0; index < items.Length; index++)
        {
            var (id, start, name, reads, faults) = items[index];
            var text = Encoding.Unicode.GetBytes(name);
            var item = new byte[0x100 + text.Length];
            BinaryPrimitives.WriteInt32LittleEndian(item, index == items.Length - 1 ? 0 : item.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(item.AsSpan(0x10), reads);
            BinaryPrimitives.WriteInt64LittleEndian(item.AsSpan(0x20), start);
            BinaryPrimitives.WriteUInt16LittleEndian(item.AsSpan(0x38), (ushort)text.Length);
            WritePointer(item, nameAt, text.Length == 0 ? 0 : address + data.Count + 0x100);
            WritePointer(item, idAt, id);
            BinaryPrimitives.WriteUInt32LittleEndian(item.AsSpan(faultsAt), faults);
            BinaryPrimitives.WriteInt64LittleEndian(item.AsSpan(readAt), id * 10L);
            BinaryPrimitives.WriteInt64LittleEndian(item.AsSpan(writtenAt), id * 10_000_000_000L);
            text.CopyTo(item, 0x100);
            data.AddRange(item);
        }

        return [.. data];
    }

    private sealed class FakeReader : ILoadReader
    {
        private long time;

        public uint Reads { get; set; }

        public bool IsAvailable { get; set; } = true;

        public LoadReading Read() => new(++time * Second, [new(0, 0, 0, 0)], new(1, 1, 1, 0, 0), IsAvailable ? [new(1, 0, "juego", Reads, 100)] : null);
    }
}
