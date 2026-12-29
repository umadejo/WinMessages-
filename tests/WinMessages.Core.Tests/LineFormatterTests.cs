namespace WinMessages.Core.Tests;

public class LineFormatterTests
{
    private static readonly EventEntry Sample = new(
        new DateTime(2026, 12, 27, 10, 15, 2), "System", 1, "EQUIPO", "Disk", 153, 3, "mensaje de prueba");

    [Fact]
    public void Format_ProducesReferenceLine()
    {
        Assert.Equal(
            "dic 27 10:15:02  EQUIPO  Disk[153]  WARN  mensaje de prueba",
            LineFormatter.Format(Sample));
    }

    [Fact]
    public void Format_PadsSingleDigitDay()
    {
        var entry = Sample with { TimeCreated = new DateTime(2026, 1, 5, 3, 4, 5) };

        Assert.StartsWith("ene  5 03:04:05  ", LineFormatter.Format(entry));
    }

    [Theory]
    [InlineData(0, "INFO")]
    [InlineData(1, "CRIT")]
    [InlineData(2, "ERROR")]
    [InlineData(3, "WARN")]
    [InlineData(4, "INFO")]
    [InlineData(5, "DEBUG")]
    public void Format_ShowsLevelAsText(byte level, string expected)
    {
        Assert.Contains($"]  {expected}  ", LineFormatter.Format(Sample with { Level = level }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n ")]
    public void Format_KeepsEventWithoutMessage(string? message)
    {
        Assert.EndsWith("Disk[153]  WARN  (sin mensaje)", LineFormatter.Format(Sample with { Message = message }));
    }

    [Fact]
    public void Format_ShowsCleanPropertiesOnlyWithoutMessage()
    {
        var entry = Sample with { Properties = ["uno\r\ndos", "", "\u001b[31mtres"] };

        Assert.EndsWith("WARN  mensaje de prueba", LineFormatter.Format(entry));
        Assert.EndsWith("WARN  (sin mensaje) uno dos | tres", LineFormatter.Format(entry with { Message = null }));
    }

    [Theory]
    [InlineData("uno\r\n\tdos", "uno dos")]
    [InlineData("\u001b[31mrojo\u001b[0m", "rojo")]
    [InlineData("a\u0007b", "a b")]
    [InlineData("a\u202Eb", "ab")]
    public void Format_NeutralizesUntrustedText(string message, string expected)
    {
        Assert.EndsWith($"WARN  {expected}", LineFormatter.Format(Sample with { Message = message }));
    }
}
