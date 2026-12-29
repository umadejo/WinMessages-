using System.Text;

namespace WinMessages.Core.Tests;

/// <summary>Usa archivos inventados en una carpeta temporal propia, que se borra al terminar.</summary>
public sealed class TextLogSourceTests : IDisposable
{
    private const string Sample =
        "2026-12-27 10:00:00, Info                  CBS    Inicio inventado\r\n"
        + "2026-12-27 10:00:01, Warning               CSI    00000001 Aviso inventado\r\n"
        + "  continúa aquí\r\n"
        + "\r\n"
        + "2026-12-27 10:00:02, Info                         Línea sin componente\r\n"
        + "2026-12-27 10:00:03, Error                 CBS    Fallo inventado [HRESULT = 0x80070002]\r\n";

    private static readonly EventFilter All = new(new DateTime(2026, 12, 27));

    private readonly string folder = Directory.CreateTempSubdirectory("winmessages-tests-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Read_ParsesColumnsAndContinuations()
    {
        var events = Read(Sample, All);

        Assert.Equal(["CBS", "CSI", "CBS", "CBS"], events.Select(e => e.Provider));
        Assert.Equal(
            [Severity.Info, Severity.Warn, Severity.Info, Severity.Error], events.Select(e => e.Severity));
        Assert.Equal([1L, 2, 5, 6], events.Select(e => e.RecordId));
        Assert.Equal("00000001 Aviso inventado\n  continúa aquí\n", events[1].Message);
        Assert.Equal("Línea sin componente", events[2].Message);
        Assert.All(events, e => Assert.Null(e.EventId));
        Assert.All(events, e => Assert.Equal("CBS", e.Channel));
        Assert.Equal(new DateTime(2026, 12, 27, 10, 0, 1), events[1].TimeCreated);
    }

    [Fact]
    public void Read_AppliesFilters()
    {
        var second = new DateTime(2026, 12, 27, 10, 0, 1);

        Assert.Equal([2L, 5], Ids(All with { Since = second, Until = second.AddSeconds(1) }));
        Assert.Equal([2L, 6], Ids(All with { Levels = [Severity.Warn, Severity.Error] }));
        Assert.Equal([2L], Ids(All with { Providers = ["csi"] }));
        Assert.Empty(Ids(All with { Ids = [1] }));
        Assert.Equal([1L, 5, 6], Ids(All with { Hidden = [new("csi", null)] }));
        Assert.Equal([1L, 2, 5, 6], Ids(All with { Hidden = [new(null, 1), new("CSI", 1)] }));

        IEnumerable<long> Ids(EventFilter filter) => Read(Sample, filter).Select(e => e.RecordId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sin fecha\r\nninguna\r\n")]
    [InlineData("2026-13-45 10:00:00, Info                  CBS    fecha imposible")]
    [InlineData("2026-12-27 10:00:00")]
    public void Read_IgnoresTextWithoutDate(string text) => Assert.Empty(Read(text, All));

    [Theory]
    [InlineData("2026-12-27 10:00:00, Info", "")]
    [InlineData("2026-12-27 10:00:00, Info corto", "corto")]
    public void Read_AcceptsShortLines(string text, string message)
    {
        Assert.Equal(message, Assert.Single(Read(text, All)).Message);
    }

    [Fact]
    public void Read_LimitsEndlessMessage()
    {
        var text = new StringBuilder(Sample);
        for (var i = 0; i < 5000; i++)
        {
            text.Append('x', 100).AppendLine();
        }

        Assert.True(Read(text.ToString(), All)[^1].Message!.Length <= 100_000);
    }

    [Fact]
    public void Read_WorksWhileWindowsWrites()
    {
        var path = Path.Combine(folder, "abierto.log");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer.Write(Encoding.UTF8.GetBytes(Sample));
        writer.Flush();

        Assert.Equal(4, Source(path).Read("cbs", All).Count());
    }

    [Fact]
    public void Load_ReportsMissingFile()
    {
        var timeline = Timeline.Load(Source(Path.Combine(folder, "nada.log")), ["CBS"], All);

        Assert.Equal(new ChannelFailure("CBS", "no existe"), Assert.Single(timeline.Failures));
    }

    [Fact]
    public void Format_OmitsMissingEventId()
    {
        var entry = Read(Sample, All)[3] with { Computer = "EQUIPO" };

        Assert.Equal("dic 27 10:00:03  EQUIPO  CBS  ERROR  Fallo inventado [HRESULT = 0x80070002]", LineFormatter.Format(entry));
        Assert.Contains(";CBS;CBS;;ERROR;", CsvFormatter.Format(entry, ';'));
    }

    [Fact]
    public void Group_JoinsByComponentAndSeverity()
    {
        Assert.Equal([1, 2, 1], EventGroup.From(Read(Sample, All)).Select(group => group.Count));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Read_RealFilesWithoutLosingLines()
    {
        foreach (var channel in TextLogSource.Channels)
        {
            var timeline = Timeline.Load(new LocalSource(), [channel], new EventFilter(DateTime.MinValue));
            Assert.True(timeline.Events.Count > 0 || timeline.Failures.Count > 0);
        }
    }

    private List<EventEntry> Read(string text, EventFilter filter)
    {
        var path = Path.Combine(folder, "prueba.log");
        File.WriteAllText(path, text, new UTF8Encoding(true));
        return [.. Source(path).Read("CBS", filter)];
    }

    private static TextLogSource Source(string path) => new(new Dictionary<string, string> { ["CBS"] = path });
}
