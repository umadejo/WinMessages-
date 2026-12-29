namespace WinMessages.Core.Tests;

public class FilterParserTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Local);

    [Theory]
    [InlineData("30m", "2026-12-27 11:30:00")]
    [InlineData("24h", "2026-12-26 12:00:00")]
    [InlineData("7D", "2026-12-20 12:00:00")]
    [InlineData("2026-12-25", "2026-12-25 00:00:00")]
    [InlineData("2026-12-25 10:15", "2026-12-25 10:15:00")]
    [InlineData("2026-12-25T10:15:30", "2026-12-25 10:15:30")]
    public void ParseTime_AcceptsDurationsAndDates(string text, string expected)
    {
        Assert.Equal(expected, FilterParser.ParseTime(text, Now).ToString("yyyy-MM-dd HH:mm:ss"));
    }

    // Recorre un año entero: incluye los cambios de hora de la zona de este equipo, si los tiene.
    [Theory]
    [InlineData("30m", 0.5)]
    [InlineData("1h", 1)]
    [InlineData("24h", 24)]
    public void ParseTime_CountsRealHoursAcrossClockChanges(string text, double hours)
    {
        var start = new DateTime(2026, 6, 1, 0, 30, 0, DateTimeKind.Utc);
        var wrong = Enumerable.Range(0, 366 * 24).Select(hour => start.AddHours(hour))
            .Where(now => now - FilterParser.ParseTime(text, now.ToLocalTime()).ToUniversalTime() != TimeSpan.FromHours(hours));

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("")]
    [InlineData("d")]
    [InlineData("7")]
    [InlineData("-7d")]
    [InlineData("7x")]
    [InlineData("ayer")]
    [InlineData("27/12/2026")]
    [InlineData("2026-13-01")]
    [InlineData("999999999d")]
    [InlineData("99999999999d")]
    public void ParseTime_RejectsInvalidText(string text)
    {
        Assert.Throws<FormatException>(() => FilterParser.ParseTime(text, Now));
    }

    [Fact]
    public void ParseLevels_IgnoresCaseSpacesAndDuplicates()
    {
        Assert.Equal([Severity.Error, Severity.Warn], FilterParser.ParseLevels("error, WARN,Error"));
    }

    [Theory]
    [InlineData("grave")]
    [InlineData("3")]
    [InlineData("error,")]
    [InlineData("")]
    public void ParseLevels_RejectsInvalidText(string text)
    {
        Assert.Throws<FormatException>(() => FilterParser.ParseLevels(text));
    }

    [Fact]
    public void ParseIds_AcceptsList() => Assert.Equal([0, 153, 65535], FilterParser.ParseIds("0,153,65535,153"));

    [Fact]
    public void ParseHidden_AcceptsIdProviderAndBoth()
    {
        Assert.Equal(
            [new(null, 10016), new("Disk", null), new("Service Control Manager", 7036), new("O'Brien \"x\"", null)],
            FilterParser.ParseHidden("10016, Disk,Service Control Manager[7036], O'Brien \"x\""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Disk,")]
    [InlineData("70000")]
    [InlineData("[7036]")]
    [InlineData("Disk[abc]")]
    [InlineData("Disk[]")]
    [InlineData("Disk[70000]")]
    public void ParseHidden_RejectsInvalidText(string text)
    {
        Assert.Throws<FormatException>(() => FilterParser.ParseHidden(text));
    }

    [Theory]
    [InlineData("153", true)]
    [InlineData("DISK", true)]
    [InlineData("disk[153]", true)]
    [InlineData("disk[7]", false)]
    [InlineData("Otro[153]", false)]
    [InlineData("Dis", false)]
    public void ParseHidden_MatchesOnlyWhatItSays(string text, bool hidden)
    {
        var filter = new EventFilter(Now) { Hidden = FilterParser.ParseHidden(text) };

        Assert.Equal(hidden, filter.IsHidden("Disk", 153));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("1 or 1=1")]
    public void ParseIds_RejectsInvalidText(string text)
    {
        Assert.Throws<FormatException>(() => FilterParser.ParseIds(text));
    }

    [Fact]
    public void ParseIds_RejectsMoreValuesThanWindowsAccepts()
    {
        Assert.Equal(20, FilterParser.ParseIds(string.Join(',', Enumerable.Range(1, 20))).Count);
        Assert.Throws<FormatException>(() => FilterParser.ParseIds(string.Join(',', Enumerable.Range(1, 21))));
    }

    [Fact]
    public void ParseProviders_RejectsMixedQuotes()
    {
        Assert.Equal(["O'Brien"], FilterParser.ParseProviders("O'Brien"));
        Assert.Throws<FormatException>(() => FilterParser.ParseProviders("a'b\"c"));
    }
}
