using System.Text.Json;

namespace WinMessages.Core.Tests;

public class ForumSearchTests
{
    private static readonly Forum Forum = ForumSearch.Forums[0];

    [Fact]
    public void For_SendsOnlyProviderAndId()
    {
        var entry = Entry() with { Message = "secreto", Computer = "secreto", Channel = "secreto", Properties = ["secreto"] };

        var address = ForumSearch.For(entry, Forum)!;

        Assert.StartsWith("https://api.stackexchange.com/2.3/search/advanced?site=superuser&", address.AbsoluteUri);
        Assert.EndsWith("&q=%22Mi-Servicio%22%201000", address.AbsoluteUri);
        Assert.DoesNotContain("secreto", address.AbsoluteUri);
        Assert.Null(ForumSearch.For(Entry() with { EventId = null }, Forum));
        Assert.Null(ForumSearch.For(Entry() with { Provider = "Disk", EventId = 153 }, Forum));
    }

    [Fact]
    public void For_KeepsStrangeProvidersInsideTheQuery()
    {
        var address = ForumSearch.For(Entry() with { Provider = "a\"&site=otro#b" }, Forum)!;

        Assert.EndsWith("&q=%22a%26site%3Dotro%23b%22%201000", address.AbsoluteUri);
        Assert.Equal("", address.Fragment);
    }

    [Theory]
    [InlineData("Evento 1000 de mi servicio", "", true)] // Los dos en el título, con otra ortografía.
    [InlineData("Mi-Servicio falla", "Sale el ID 1000.", true)]
    [InlineData("Fallo 1000", "Lo escribe Mi-Servicio.", true)]
    [InlineData("Mi equipo se reinicia", "Mi-Servicio 1000", false)] // Solo en el cuerpo: suele ser otro problema.
    [InlineData("Mi-Servicio falla", "Sale el ID 10001.", false)]
    [InlineData("Mi-Servicios 1000", "", false)]
    [InlineData("Evento 1000", "Otro programa", false)]
    public void Choose_RequiresTheQuestionToBeAboutTheEvent(string title, string body, bool expected) =>
        Assert.Equal(expected, ForumSearch.Choose(Json(title, body, Reply(1, 2)), Forum, Entry()) is not null);

    [Fact]
    public void Choose_DoesNotTrustShortIdsInTheTitle()
    {
        var json = Json("Tengo 1 problema", "Mi-Servicio 1", Reply(1, 2));

        Assert.Null(ForumSearch.Choose(json, Forum, Entry() with { EventId = 1 }));
    }

    [Fact]
    public void Choose_PrefersVotesThenAcceptedAndSkipsNegative()
    {
        var answer = ForumSearch.Choose(
            Json("Mi-Servicio 1000", "", Reply(1, 3), Reply(2, 5), Reply(3, 5, accepted: true)), Forum, Entry())!;

        Assert.Equal((5, true, "https://superuser.com/a/3"), (answer.Score, answer.IsAccepted, answer.Address.AbsoluteUri));
        Assert.True(WebSearch.IsSafe(answer.Address));
        Assert.Null(ForumSearch.Choose(Json("Mi-Servicio 1000", "", Reply(1, -1)), Forum, Entry()));
        Assert.Null(ForumSearch.Choose(Json("Mi-Servicio 1000", ""), Forum, Entry()));
    }

    [Fact]
    public void Choose_TurnsHtmlIntoPlainText()
    {
        var answer = ForumSearch.Choose(
            Json("Mi-Servicio &quot;1000&quot;", "", Reply(1, 1, "<p>Uno &lt;b&gt;\u001b[31m</p>\n\n\n<ul><li>dos</li><li><a href=\"javascript:x\">tres</a></li></ul>")),
            Forum, Entry())!;

        Assert.Equal("Mi-Servicio \"1000\"", answer.Question);
        Assert.Equal("Uno <b>\n\n- dos\n- tres", answer.Text.ReplaceLineEndings("\n"));
        Assert.Equal("Ana & cía", answer.Author);
    }

    [Fact]
    public void Choose_ShortensLongAnswers()
    {
        var text = ForumSearch.Choose(
            Json("Mi-Servicio 1000", "", Reply(1, 1, string.Join(' ', Enumerable.Repeat("palabra", 500)))), Forum, Entry())!.Text;

        Assert.InRange(text.Length, 800, 901);
        Assert.EndsWith("palabra…", text);
    }

    [Fact]
    public void Choose_ShowsHostileTextAsPlainText()
    {
        var answer = ForumSearch.Choose(
            Json("Mi-Servicio 1000 <img src=x onerror=alert(1)>\u202egpj.exe", "", Reply(1, 1, "<script>alert(1)</script><p>Uno\0\u202e</p><iframe src='file:///C:/x.exe'></iframe>=cmd|'/c calc'!A1")),
            Forum, Entry())!;

        Assert.Equal("Mi-Servicio 1000 gpj.exe", answer.Question);
        Assert.Equal("alert(1)Uno\n=cmd|'/c calc'!A1", answer.Text.ReplaceLineEndings("\n"));
        Assert.Equal("superuser.com", answer.Address.Host);
    }

    [Theory]
    [InlineData("<")]
    [InlineData("<li ")]
    [InlineData("<br ")]
    [InlineData("\n ")]
    [InlineData("&lt;")]
    public void Choose_IsFastAndShortWithHugeDamagedText(string piece)
    {
        var huge = string.Concat(Enumerable.Repeat(piece, 1_000_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var answer = ForumSearch.Choose(Json("Mi-Servicio 1000 " + huge, huge, Reply(1, 1, "texto " + huge)), Forum, Entry())!;

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 15);
        Assert.InRange(answer.Question.Length, 1, 301);
        Assert.InRange(answer.Text.Length, 1, 901);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"items":[1,{"title":5,"answers":{}}]}""")]
    public void Choose_AcceptsUnexpectedShapes(string json) => Assert.Null(ForumSearch.Choose(json, Forum, Entry()));

    private static EventEntry Entry() =>
        new(new DateTime(2026, 12, 27), "System", 1, "EQUIPO", "Microsoft-Windows-Mi-Servicio", 1000, 2, "mensaje");

    private static object Reply(int id, int score, string body = "<p>texto</p>", bool accepted = false) => new
    {
        answer_id = id, score, is_accepted = accepted, body, content_license = "CC BY-SA 4.0", owner = new { display_name = "Ana &amp; cía" },
    };

    private static string Json(string title, string body, params object[] answers) =>
        JsonSerializer.Serialize(new { items = new[] { new { title, body, question_id = 9, answers } } });
}
