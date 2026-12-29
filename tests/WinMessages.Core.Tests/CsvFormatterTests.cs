namespace WinMessages.Core.Tests;

public class CsvFormatterTests
{
    private static readonly EventEntry Sample = new(
        new DateTime(2026, 12, 27, 10, 15, 2), "System", 7, "EQUIPO", "Disk", 153, 3, "operación, reintentada");

    [Fact]
    public void Format_MatchesHeaderColumns()
    {
        Assert.Equal("Fecha;Equipo;Canal;Proveedor;ID;Severidad;Mensaje;Registro", CsvFormatter.Header(';'));
        Assert.Equal(
            "2026-12-27 10:15:02;EQUIPO;System;Disk;153;WARN;operación, reintentada;7",
            CsvFormatter.Format(Sample, ';'));
    }

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("dice \"hola\"", "\"dice \"\"hola\"\"\"")]
    [InlineData("uno\r\ndos", "uno dos")]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData(" \t=1", "'=1")]
    [InlineData("\u001b[31m=1", "'=1")]
    [InlineData("=A1,\"x\"", "\"'=A1,\"\"x\"\"\"")]
    [InlineData("a=1", "a=1")]
    public void Format_EscapesMessage(string message, string expected)
    {
        Assert.Contains($",WARN,{expected},7", CsvFormatter.Format(Sample with { Message = message }, ','));
    }

    [Fact]
    public void Format_NeutralizesEveryTextColumn()
    {
        var entry = Sample with { Computer = "=1", Channel = "=2", Provider = "=3", Message = null, Level = 0 };

        Assert.Equal("2026-12-27 10:15:02;'=1;'=2;'=3;153;INFO;(sin mensaje);7", CsvFormatter.Format(entry, ';'));
    }

    [Fact]
    public void ParseSeparator_AcceptsOneSignOrTab()
    {
        Assert.Equal(';', FilterParser.ParseSeparator(";"));
        Assert.Equal('\t', FilterParser.ParseSeparator("TAB"));
        Assert.All(["", ";;", "a", "1", "\"", " ", "\n"], text =>
            Assert.Throws<FormatException>(() => FilterParser.ParseSeparator(text)));
    }
}
