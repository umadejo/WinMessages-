using System.Net;
using System.Net.Http;
using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>Con un servicio simulado: ninguna prueba se conecta a internet.</summary>
public class ForumClientTests
{
    private const string Found =
        """{"items":[{"title":"Prueba 1000","body":"","answers":[{"answer_id":3,"score":1,"body":"hola"}]}]}""";

    private static readonly EventEntry Entry =
        new(new DateTime(2026, 12, 27), "System", 1, "EQUIPO", "Prueba", 1000, 2, "secreto") { Properties = ["secreto"] };

    [Fact]
    public async Task Ask_SendsNothingElseAndDoesNotRepeat()
    {
        var service = new FakeService(_ => (HttpStatusCode.OK, """{"items":[]}"""));
        var client = new ForumClient(new ServiceClient(service));

        Assert.Null(await client.AskAsync(Entry, default));
        Assert.Null(await client.AskAsync(Entry with { RecordId = 2 }, default));

        Assert.Equal(ForumSearch.Forums.Select(forum => ForumSearch.For(Entry, forum)), service.Requests.Select(request => request.RequestUri));
        Assert.All(service.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Equal("User-Agent: event-log-viewer/1.0", request.Headers.ToString().Trim());
        });
    }

    [Fact]
    public async Task Ask_StopsAtTheFirstForumWithAnAnswer()
    {
        var service = new FakeService(_ => (HttpStatusCode.OK, Found));

        Assert.Equal("hola", (await new ForumClient(new ServiceClient(service)).AskAsync(Entry, default))!.Text);
        Assert.Single(service.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error_name":"throttle_violation"}""", "límite de consultas")]
    [InlineData(HttpStatusCode.Forbidden, "<html>", "error 403")]
    [InlineData(HttpStatusCode.Redirect, "", "error 302")]
    [InlineData(HttpStatusCode.OK, "<html>", "no se entiende")]
    [InlineData(HttpStatusCode.OK, "MZ\0\0", "no se entiende")]
    [InlineData(HttpStatusCode.OK, """{"items":[{"title":"\ud800"}]}""", "no se entiende")]
    public async Task Ask_ExplainsServiceErrors(HttpStatusCode code, string text, string expected)
    {
        var error = await Assert.ThrowsAnyAsync<IOException>(() => new ForumClient(new ServiceClient(new FakeService(_ => (code, text)))).AskAsync(Entry, default));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task Ask_ExplainsLostConnection()
    {
        var client = new ForumClient(new ServiceClient(new FakeService(_ => throw new HttpRequestException("x"))));

        Assert.Contains("no hay conexión", (await Assert.ThrowsAsync<IOException>(() => client.AskAsync(Entry, default))).Message);
    }

    [Fact]
    public async Task Ask_WaitsWhenTheServiceAsksForIt()
    {
        var clock = new ManualClock();
        var service = new FakeService(_ => (HttpStatusCode.OK, Found.Replace("{\"items\"", "{\"backoff\":10,\"items\"")));
        var client = new ForumClient(new ServiceClient(service), clock);
        var other = Entry with { EventId = 1001 };
        await client.AskAsync(Entry, default);

        Assert.Contains("esperar", (await Assert.ThrowsAsync<IOException>(() => client.AskAsync(other, default))).Message);
        Assert.Single(service.Requests);

        clock.Now = clock.Now.AddSeconds(11);
        await Assert.ThrowsAnyAsync<IOException>(() => client.AskAsync(other, default));
        Assert.Equal(2, service.Requests.Count);
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("https://www.google.com/search?q=a")]
    [InlineData("https://api.stackexchange.com.example.com/2.3/search/advanced")]
    public async Task Service_RejectsAnyOtherAddress(string address)
    {
        var service = new FakeService(_ => (HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<ArgumentException>(() => new ServiceClient(service).ReadForumAsync(new Uri(address), default));
        Assert.Empty(service.Requests);
    }

    internal sealed class FakeService(Func<HttpRequestMessage, (HttpStatusCode Code, string Text)> reply) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var (code, text) = reply(request);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(text) });
        }
    }
}
