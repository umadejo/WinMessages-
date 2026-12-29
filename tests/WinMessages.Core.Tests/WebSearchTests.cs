namespace WinMessages.Core.Tests;

public class WebSearchTests
{
    [Theory]
    [InlineData("MiServicio", "qué significa el evento 1000 de \"MiServicio\" en Windows")]
    [InlineData("Año & cía", "qué significa el evento 1000 de \"Año & cía\" en Windows")]
    [InlineData("a\" site:example.com \"b", "qué significa el evento 1000 de \"a site:example.com b\" en Windows")]
    [InlineData("x&q=otro#y", "qué significa el evento 1000 de \"x&q=otro#y\" en Windows")]
    [InlineData("a\u001b[31m\r\nb\u202E", "qué significa el evento 1000 de \"a b\" en Windows")]
    public void For_KeepsTheProviderInsideTheQuery(string provider, string expected)
    {
        var address = WebSearch.For(Entry(provider))!;

        Assert.Equal("www.google.com", address.Host);
        Assert.Equal("https", address.Scheme);
        Assert.Equal("/search", address.AbsolutePath);
        Assert.Equal("", address.Fragment);
        Assert.StartsWith("?hl=es&q=", address.Query);
        var query = address.Query["?hl=es&q=".Length..];
        Assert.DoesNotContain('&', query);
        Assert.Equal(expected, Uri.UnescapeDataString(query));
    }

    [Fact]
    public void For_NeverIncludesAnythingElse()
    {
        var entry = Entry("Prueba") with { Message = "secreto", Computer = "secreto", Channel = "secreto", Properties = ["secreto"] };

        Assert.Equal(WebSearch.For(Entry("Prueba")), WebSearch.For(entry));
        Assert.DoesNotContain("secreto", WebSearch.For(entry)!.AbsoluteUri);
    }

    [Fact]
    public void For_LimitsTheLength() =>
        Assert.True(WebSearch.For(Entry(new string('x', 5000)))!.AbsoluteUri.Length < 250);

    [Fact]
    public void For_SkipsKnownEventsAndEventsWithoutIdOrProvider()
    {
        Assert.Null(WebSearch.For(Entry("Disk") with { EventId = 153 }));
        Assert.Null(WebSearch.For(Entry("CSI") with { EventId = null }));
        Assert.Null(WebSearch.For(Entry(" \"\" ")));
    }

    private static EventEntry Entry(string provider) =>
        new(new DateTime(2026, 12, 27), "Application", 1, "EQUIPO", provider, 1000, 2, "mensaje");

    [Theory]
    [InlineData("http://example.com/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://a:b@example.com/")]
    public void IsSafe_RejectsAnythingButPlainWebPages(string address) => Assert.False(WebSearch.IsSafe(new Uri(address)));
}
