namespace WinMessages.Core.Tests;

public class EventGroupTests
{
    private static readonly DateTime Start = new(2026, 12, 26, 8, 1, 10);

    [Fact]
    public void From_CountsRepeatedEventsAndKeepsLatestMessage()
    {
        var group = Assert.Single(EventGroup.From([Entry(0, message: "a"), Entry(5, message: "b"), Entry(9, message: "c")]));

        Assert.Equal(3, group.Count);
        Assert.Equal(Start, group.First);
        Assert.Equal(Start.AddMinutes(9), group.Latest.TimeCreated);
        Assert.Equal("c", group.Latest.Message);
    }

    [Fact]
    public void From_SeparatesByChannelProviderIdAndSeverity()
    {
        var groups = EventGroup.From(
        [
            Entry(0), Entry(1) with { Channel = "Application" }, Entry(2) with { Provider = "Otro" },
            Entry(3) with { EventId = 2 }, Entry(4) with { Level = 2 },
        ]);

        Assert.All(groups, group => Assert.Equal(1, group.Count));
        Assert.Equal(5, groups.Count);
    }

    [Fact]
    public void From_JoinsLevelsShownAsInfo()
    {
        Assert.Equal(2, Assert.Single(EventGroup.From([Entry(0) with { Level = 0 }, Entry(1) with { Level = 4 }])).Count);
    }

    [Fact]
    public void From_SeparatesAuditFailuresFromSuccesses()
    {
        var success = Entry(0) with { Channel = "Security", Level = 0 };
        var failure = success with { IsAuditFailure = true };

        var groups = EventGroup.From([success, failure, failure]);

        Assert.Equal([(1, Severity.Info), (2, Severity.Warn)], groups.Select(group => (group.Count, group.Latest.Severity)));
        Assert.Contains("  WARN  ", LineFormatter.Format(groups[1]));
        Assert.Contains(";WARN;", CsvFormatter.Format(groups[1], ';'));
        Assert.Contains(";WARN;", CsvFormatter.Format(failure, ';'));
        Assert.Contains("  WARN  ", LineFormatter.Format(failure));
    }

    [Fact]
    public void From_OrdersByLastAppearanceEvenWithEqualTimes()
    {
        var groups = EventGroup.From(
            [Entry(0) with { EventId = 1 }, Entry(1) with { EventId = 2 }, Entry(1) with { EventId = 1 }, Entry(1) with { EventId = 3 }]);

        Assert.Equal([2, 1, 3], groups.Select(group => group.Latest.EventId));
    }

    [Fact]
    public void From_AcceptsEmptyList() => Assert.Empty(EventGroup.From([]));

    [Fact]
    public void Format_ShowsGroupAsLineAndCsv()
    {
        var group = new EventGroup(12, Start, Entry(60, message: "=1\r\n+2"));

        Assert.Equal(
            "    12x  dic 26 08:01:10 → dic 26 09:01:10  EQUIPO  System  Disk[153]  WARN  =1 +2",
            LineFormatter.Format(group));
        Assert.Equal("Veces;Primera;Última;Equipo;Canal;Proveedor;ID;Severidad;Mensaje", CsvFormatter.GroupHeader(';'));
        Assert.Equal(
            "12;2026-12-26 08:01:10;2026-12-26 09:01:10;EQUIPO;System;Disk;153;WARN;'=1 +2",
            CsvFormatter.Format(group, ';'));
    }

    [Fact]
    public void Format_ShowsPropertiesWithoutMessage()
    {
        var latest = Entry(0, message: null) with { Properties = ["disco 0"] };

        Assert.EndsWith("WARN  (sin mensaje) disco 0", LineFormatter.Format(new EventGroup(1, Start, latest)));
    }

    private static EventEntry Entry(int minutes, string? message = "mensaje") =>
        new(Start.AddMinutes(minutes), "System", minutes, "EQUIPO", "Disk", 153, 3, message);
}
