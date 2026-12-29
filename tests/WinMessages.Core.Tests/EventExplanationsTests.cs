namespace WinMessages.Core.Tests;

public class EventExplanationsTests
{
    [Fact]
    public void All_AreCompleteAndUnique()
    {
        Assert.Equal(
            EventExplanations.All.Count,
            EventExplanations.All.DistinctBy(item => (item.Provider.ToUpperInvariant(), item.EventId)).Count());
        Assert.All(EventExplanations.All, item =>
        {
            Assert.EndsWith(".", item.Meaning);
            Assert.StartsWith("https://learn.microsoft.com/", item.Source);
            Assert.All(item.Checks, check => Assert.False(string.IsNullOrWhiteSpace(check)));

            // Lo normal no pide nada; el resto siempre dice qué mirar.
            Assert.Equal(item.Attention == Attention.Normal, item.Checks.Count == 0);
        });
    }

    [Fact]
    public void All_NeverSuggestChanges()
    {
        // "sc" sin .exe es Set-Content en PowerShell y crearía un archivo.
        Assert.All(EventExplanations.All, item => Assert.DoesNotMatch(
            @"(?i)chkdsk|regedit|HKLM|HKEY|\bsfc\b|\bdism\b|\bsc (?!\.exe)|sc\.exe (?!query)|fsutil (?!dirty query)",
            string.Join('\n', item.Checks.Append(item.Meaning))));
    }

    [Fact]
    public void Find_MatchesProviderAndIdOnly()
    {
        Assert.Equal(153, EventExplanations.Find(Entry("Disk", 153))?.EventId);
        Assert.Null(EventExplanations.Find(Entry("Otro", 153)));
        Assert.Null(EventExplanations.Find(Entry("disk", 9999)));
        Assert.Null(EventExplanations.Find(Entry("disk", null)));
    }

    [Fact]
    public void CreateLines_ExplainsEachKindOnceAndCountsTheRest()
    {
        var lines = EventExplanations.CreateLines(
            [Entry("disk", 153), Entry("Raro\u001b[31m", 1), Entry("Disk", 153), Entry("disk", 7)]).ToList();

        Assert.Equal(["disk[153]", "disk[7]"], lines.Where(line => line.StartsWith("disk[", StringComparison.Ordinal)));
        Assert.Contains("Tipos de evento sin explicación: 1 de 3.", lines);
        Assert.Equal("Raro[1]  https://www.google.com/search?hl=es&q=qu%C3%A9%20significa%20el%20evento%201%20de%20%22Raro%22%20en%20Windows", lines[^1]);
        Assert.Single(lines, line => line.Contains("https://www.google.com/"));
        Assert.DoesNotContain(
            EventExplanations.CreateLines([Entry("disk", 7)]), line => line.Contains("sin explicación"));
    }

    [Fact]
    public void CreateLines_OmitsSearchesForTextLogs()
    {
        var lines = EventExplanations.CreateLines([Entry("CSI", null)]).ToList();

        Assert.Equal("Tipos de evento sin explicación: 1 de 1.", lines[^1]);
    }

    private static EventEntry Entry(string provider, int? id) =>
        new(new DateTime(2026, 12, 27), "System", 1, "EQUIPO", provider, id, 3, "mensaje");
}
