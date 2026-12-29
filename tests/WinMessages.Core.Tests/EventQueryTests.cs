namespace WinMessages.Core.Tests;

public class EventQueryTests
{
    private const string Time = "TimeCreated[@SystemTime >= '2026-12-27T10:00:00.0000000Z']";

    private static readonly EventFilter Filter = new(new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Build_FiltersOnlyByTimeByDefault() => Assert.Equal($"*[System[{Time}]]", EventQuery.Build(Filter));

    [Fact]
    public void Build_AddsEndOfRange()
    {
        Assert.Equal(
            "*[System[TimeCreated[@SystemTime >= '2026-12-27T10:00:00.0000000Z' and @SystemTime <= '2026-12-27T11:00:00.0000000Z']]]",
            EventQuery.Build(Filter with { Until = Filter.Since.AddHours(1) }));
    }

    [Fact]
    public void Build_CombinesAllCriteria()
    {
        var filter = Filter with { Levels = [Severity.Error, Severity.Warn], Providers = ["Disk", "Ntfs"], Ids = [7, 153] };

        Assert.Equal(
            $"*[System[{Time} and (Level=2 or Level=3 or band(Keywords,4503599627370496)) and Provider[(@Name='Disk' or @Name='Ntfs')] and (EventID=7 or EventID=153)]]",
            EventQuery.Build(filter));
    }

    [Fact]
    public void Build_TreatsLevelZeroAsInfo()
    {
        Assert.Equal(
            $"*[System[{Time} and (Level=0 or Level=4 or Level>5)]]",
            EventQuery.Build(Filter with { Levels = [Severity.Info] }));
        Assert.Equal(Severity.Info, ((byte)0).ToSeverity());
    }

    [Theory]
    [InlineData(0, Severity.Info, Severity.Warn)]
    [InlineData(1, Severity.Crit, Severity.Crit)]
    [InlineData(2, Severity.Error, Severity.Error)]
    [InlineData(3, Severity.Warn, Severity.Warn)]
    [InlineData(4, Severity.Info, Severity.Warn)]
    [InlineData(5, Severity.Debug, Severity.Warn)]
    [InlineData(9, Severity.Info, Severity.Warn)]
    public void Severity_RaisesAuditFailuresToWarnWithoutLoweringOthers(byte level, Severity normal, Severity failed)
    {
        var entry = new EventEntry(Filter.Since, "Security", 1, "EQUIPO", "Inventado", 4625, level, null);

        Assert.Equal(normal, entry.Severity);
        Assert.Equal(failed, (entry with { IsAuditFailure = true }).Severity);
    }

    [Fact]
    public void MatchesLevel_AcceptsEverythingWithoutLevels()
    {
        Assert.True(Filter.MatchesLevel(Severity.Debug));
        Assert.True((Filter with { Levels = [Severity.Warn] }).MatchesLevel(Severity.Warn));
        Assert.False((Filter with { Levels = [Severity.Info] }).MatchesLevel(Severity.Warn));
    }

    [Fact]
    public void Build_KeepsQuotesInsideTheValue()
    {
        Assert.Contains("@Name=\"x' or @Name='y\"", EventQuery.Build(Filter with { Providers = ["x' or @Name='y"] }));
        Assert.Contains("@Name='x\"y'", EventQuery.Build(Filter with { Providers = ["x\"y"] }));
        Assert.Throws<ArgumentException>(() => EventQuery.Build(Filter with { Providers = ["x'\"y"] }));
    }
}
