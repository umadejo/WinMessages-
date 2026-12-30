using System.Net;
using System.Net.Http;
using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>Con un servicio simulado: ninguna prueba se conecta a internet.</summary>
public class ReleaseTests
{
    private static readonly Version Current = new(3, 47, 0, 0);

    private static string Reply(string tag, string date = "2027-01-13T12:00:00Z") =>
        $$"""{"tag_name":"{{tag}}","published_at":"{{date}}","html_url":"https://example.com/malo","body":"texto ajeno"}""";

    [Theory]
    [InlineData("v3.48.0", true, "Hay una versión nueva: la 3.48.0, del 13 ene")]
    [InlineData("v3.47.1", true, "Tienes la 3.47.0.")]
    [InlineData("v3.100.0", true, "la 3.100.0")]
    [InlineData("v4.0.0", true, "la 4.0.0")]
    [InlineData("v3.47.0", false, "Tienes la última versión, la 3.47.0")]
    [InlineData("v3.46.9", false, "posterior a la última publicada, la 3.46.9")]
    public async Task Check_ComparesTheNumbers(string tag, bool isNewer, string expected)
    {
        var (panel, browser) = Create(HttpStatusCode.OK, Reply(tag));
        await panel.CheckAsync();
        Assert.Contains(expected, panel.Title);
        Assert.Equal((isNewer, isNewer, false), (panel.IsWarning, panel.OffersPage, panel.IsBusy));
        Assert.Equal(isNewer, panel.Text.Contains("Comprobar un ZIP…", StringComparison.Ordinal));

        // Nada de lo que venga en la respuesta se enseña ni se abre.
        Assert.DoesNotContain("ajeno", panel.Title + panel.Text);
        panel.OpenPage();
        Assert.Equal([new Uri("https://github.com/umadejo/WinMessages-/releases/latest")], browser.Opened);
        Assert.True(WebSearch.IsSafe(ReleaseCheck.Page));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "", "límite de consultas")]
    [InlineData(HttpStatusCode.TooManyRequests, "", "límite de consultas")]
    [InlineData(HttpStatusCode.NotFound, "", "ya no está")]
    [InlineData(HttpStatusCode.MovedPermanently, "", "ya no está")]
    [InlineData(HttpStatusCode.InternalServerError, "", "error 500")]
    [InlineData(HttpStatusCode.OK, "<html>", "no se entiende")]
    [InlineData(HttpStatusCode.OK, "[]", "no se entiende")]
    [InlineData(HttpStatusCode.OK, "{}", "no se entiende")]
    [InlineData(HttpStatusCode.OK, """{"tag_name":"\ud800"}""", "no se entiende")]
    [InlineData(HttpStatusCode.OK, """{"tag_name":3,"published_at":"2027-01-13T12:00:00Z"}""", "no se entiende")]
    public async Task Check_NeverSaysItIsUpToDateWithoutKnowing(HttpStatusCode code, string text, string expected)
    {
        var (panel, _) = Create(code, text);
        await panel.CheckAsync();
        Assert.Contains("No se ha podido consultar", panel.Title);
        Assert.Contains(expected, panel.Text);
        Assert.Equal((true, true), (panel.IsWarning, panel.OffersPage));
    }

    [Theory]
    [InlineData("3.48.0", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48.0 ", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48.0\\n", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48.99999", "2027-01-13T12:00:00Z")]
    [InlineData("v٣.48.0", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48.0 descarga aquí", "2027-01-13T12:00:00Z")]
    [InlineData("v3.48.0", "ayer")]
    [InlineData("v3.48.0", "")]
    public void Read_RejectsWhatDoesNotFit(string tag, string date) =>
        Assert.Throws<InvalidDataException>(() => ReleaseCheck.Read(Reply(tag, date)));

    [Fact]
    public async Task Request_CarriesNoData()
    {
        var service = new ForumClientTests.FakeService(_ => (HttpStatusCode.OK, Reply("v3.47.0")));
        await new ServiceClient(service).ReadLatestAsync(default);
        var request = Assert.Single(service.Requests);
        Assert.Equal((HttpMethod.Get, ReleaseCheck.Service, null), (request.Method, request.RequestUri!.AbsoluteUri, request.Content));
        Assert.Equal("User-Agent: event-log-viewer/1.0", request.Headers.ToString().Trim());
    }

    [Fact]
    public async Task Check_CanBeCancelledAndAskedAgain()
    {
        var client = new SlowClient();
        var panel = new ReleasePanel(client, new FakeBrowser(), Current);
        var first = panel.CheckAsync();
        Assert.True(panel.IsBusy);

        // Pulsar otra vez no lanza otra consulta.
        await panel.CheckAsync();
        Assert.Equal(1, client.Count);
        panel.Cancel();
        await first;
        Assert.Equal(("Consulta cancelada.", false), (panel.Title, panel.IsBusy));
        client.Reply = Reply("v3.47.0");
        await panel.CheckAsync();
        Assert.StartsWith("Tienes la última", panel.Title);
    }

    private static (ReleasePanel Panel, FakeBrowser Browser) Create(HttpStatusCode code, string text)
    {
        var browser = new FakeBrowser();
        return (new(new ServiceClient(new ForumClientTests.FakeService(_ => (code, text))), browser, Current), browser);
    }

    private sealed class SlowClient : IReleaseClient
    {
        public int Count { get; private set; }

        public string? Reply { get; set; }

        public async Task<string> ReadLatestAsync(CancellationToken cancellation)
        {
            Count++;
            if (Reply is null)
            {
                await Task.Delay(Timeout.Infinite, cancellation);
            }

            return Reply!;
        }
    }

    private sealed class FakeBrowser : IBrowser
    {
        public List<Uri> Opened { get; } = [];

        public void Open(Uri address) => Opened.Add(address);

        public void OpenUpdates() => throw new NotSupportedException();

        public void ShowInExplorer(string path) => throw new NotSupportedException();

        public void OpenFolder(string path) => throw new NotSupportedException();
    }
}
