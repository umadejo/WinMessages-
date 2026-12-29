using System.Text;

namespace WinMessages.Core.Tests;

public class PipeEncodingTests
{
    [Fact]
    public void From_KeepsAccentsInOldConsoles()
    {
        var encoding = PipeEncoding.From(CodePage(850));

        Assert.Equal(850, encoding.CodePage);
        Assert.Equal("instalación ñ ¿?", RoundTrip("instalación ñ ¿?", encoding));
        Assert.Equal("a -> b... \"c\"", RoundTrip("a → b… “c”", encoding));
    }

    [Fact]
    public void From_NeverProducesControlCharacters()
    {
        var encoding = PipeEncoding.From(CodePage(850));
        var symbols = new string([.. Enumerable.Range(0xA0, 0xD800 - 0xA0).Select(code => (char)code)]);

        Assert.DoesNotContain(encoding.GetBytes(symbols), value => value < 0x20 || value == 0x7F);
    }

    [Fact]
    public void From_UsesUtf8WithoutMarkInUnicodeConsoles()
    {
        foreach (var console in new[] { Encoding.UTF8, Encoding.Unicode })
        {
            var encoding = PipeEncoding.From(console);
            Assert.Equal(65001, encoding.CodePage);
            Assert.Empty(encoding.GetPreamble());
            Assert.Equal("a → b…", RoundTrip("a → b…", encoding));
        }
    }

    private static string RoundTrip(string text, Encoding encoding) =>
        encoding.GetString(encoding.GetBytes(PipeEncoding.Adapt(text, encoding)));

    private static Encoding CodePage(int number)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(number);
    }
}
