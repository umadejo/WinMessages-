namespace WinMessages.Core.Tests;

public class EventLinesTests
{
    private static readonly EventEntry[] Events = [Entry("disk", 153), Entry("Inventado", 1), Entry("disk", 153)];

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public void Create_AddsExplanationsAfterTheEvents(bool grouped, int rows)
    {
        var plain = EventLines.Create(Events, grouped, csv: false, ';').ToList();
        var explained = EventLines.Create(Events, grouped, csv: false, ';', explained: true).ToList();

        Assert.Equal(rows, plain.Count);
        Assert.Equal(plain, explained.Take(rows));
        Assert.Equal(EventExplanations.CreateLines(Events), explained.Skip(rows));
        Assert.Single(explained, "disk[153]");
        Assert.Contains("Tipos de evento sin explicación: 1 de 2.", explained);
    }

    [Fact]
    public void Create_AddsNothingWithoutEvents() =>
        Assert.Empty(EventLines.Create([], grouped: false, csv: false, ';', explained: true));

    [Fact]
    public void Create_RejectsExplanationsInCsv() =>
        Assert.Throws<ArgumentException>(() => EventLines.Create(Events, grouped: false, csv: true, ';', explained: true));

    private static EventEntry Entry(string provider, int id) =>
        new(new DateTime(2026, 12, 27), "System", 1, "EQUIPO", provider, id, 3, "mensaje");
}
