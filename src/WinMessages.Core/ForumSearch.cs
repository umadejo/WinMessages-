using System.Globalization;
using System.Text.Json;
using System.Web;

namespace WinMessages.Core;

/// <summary>Foro que se puede consultar.</summary>
/// <param name="Id">Nombre en el servicio de Stack Exchange y en su dirección.</param>
public sealed record Forum(string Id, string Name);

/// <summary>Respuesta de un foro, como texto sin formato y sin verificar.</summary>
public sealed record ForumAnswer(
    Forum Forum, string Question, string Text, int Score, bool IsAccepted, string Author, string License, Uri Address);

/// <summary>Prepara la consulta a los foros y elige la respuesta. Aquí no hay conexión: la hace la ventana.</summary>
public static class ForumSearch
{
    public static string Warning => Tr("Respuesta de un foro, sin verificar. Puede no ser válida para tu equipo.");

    public const string Service = "https://api.stackexchange.com/2.3/search/advanced";

    // Elige los campos que devuelve el servicio: pregunta y respuestas en una sola petición. No caduca.
    private const string Fields = "!))7cw.l5C6bN4T*d8J_t6pqvMrSV*Z1HO5P";

    private const string WindowsPrefix = "Microsoft-Windows-";
    private const int MaxTextLength = 900;
    private const int MaxTitleLength = 300;
    private const int MaxNameLength = 60;

    public static IReadOnlyList<Forum> Forums { get; } = [new("superuser", "Super User"), new("serverfault", "Server Fault")];

    /// <summary>Consulta para un foro, o <c>null</c> si el evento no se puede buscar. Lleva solo el proveedor y el ID.</summary>
    public static Uri? For(EventEntry entry, Forum forum)
    {
        if (WebSearch.For(entry) is null)
        {
            return null;
        }

        var query = string.Create(CultureInfo.InvariantCulture, $"\"{ShortProvider(entry)}\" {entry.EventId}");
        return new Uri($"{Service}?site={forum.Id}&answers=1&pagesize=10&order=desc&sort=relevance"
            + $"&filter={Uri.EscapeDataString(Fields)}&q={Uri.EscapeDataString(query)}");
    }

    /// <summary>
    /// La respuesta más votada de la primera pregunta que trata del evento: nombra el proveedor y el ID,
    /// y uno de los dos en el título. Si no la hay, <c>null</c>: es mejor que mostrar la de otro problema.
    /// </summary>
    /// <exception cref="JsonException">La respuesta del servicio no se entiende.</exception>
    public static ForumAnswer? Choose(string json, Forum forum, EventEntry entry)
    {
        using var document = JsonDocument.Parse(json);
        foreach (var question in ServiceText.Items(document.RootElement, "items"))
        {
            var title = ServiceText.FromHtml(ServiceText.Text(question, "title"));
            if (!IsAbout(entry, title, ServiceText.FromHtml(ServiceText.Text(question, "body"))))
            {
                continue;
            }

            var best = ServiceText.Items(question, "answers")
                .Select(answer => (Answer: answer, Score: ServiceText.Number(answer, "score"), IsAccepted: ServiceText.IsTrue(answer, "is_accepted")))
                .Where(item => item.Score >= 0 && ServiceText.Number(item.Answer, "answer_id") > 0)
                .OrderByDescending(item => item.Score)
                .ThenByDescending(item => item.IsAccepted)
                .FirstOrDefault();
            if (best.Answer.ValueKind == JsonValueKind.Object && ServiceText.FromHtml(ServiceText.Text(best.Answer, "body")) is { Length: > 0 } text)
            {
                var author = best.Answer.TryGetProperty("owner", out var owner) ? ServiceText.Text(owner, "display_name") : "";
                return new(
                    forum,
                    ServiceText.Shorten(LineFormatter.ToSingleLine(title), MaxTitleLength),
                    ServiceText.Shorten(text, MaxTextLength),
                    best.Score,
                    best.IsAccepted,
                    ServiceText.Shorten(LineFormatter.ToSingleLine(HttpUtility.HtmlDecode(author)), MaxNameLength),
                    ServiceText.Shorten(LineFormatter.ToSingleLine(ServiceText.Text(best.Answer, "content_license")), MaxNameLength),
                    new Uri(string.Create(CultureInfo.InvariantCulture, $"https://{forum.Id}.com/a/{ServiceText.Number(best.Answer, "answer_id")}")));
            }
        }

        return null;
    }

    private static bool IsAbout(EventEntry entry, string title, string body)
    {
        var provider = ServiceText.Normalize(ShortProvider(entry));
        var id = entry.EventId?.ToString(CultureInfo.InvariantCulture) ?? "";
        var (shortText, fullText) = (ServiceText.Normalize(title), ServiceText.Normalize($"{title} {body}"));

        // Un ID corto, como el 1, sale en cualquier título.
        return fullText.Contains(provider, StringComparison.Ordinal)
            && fullText.Contains($" {id} ", StringComparison.Ordinal)
            && (shortText.Contains(provider, StringComparison.Ordinal)
                || (id.Length >= 3 && shortText.Contains($" {id} ", StringComparison.Ordinal)));
    }

    // En los foros se escribe "DNS Client" o "DNS-Client", casi nunca el nombre completo.
    private static string ShortProvider(EventEntry entry)
    {
        var name = WebSearch.CleanProvider(entry);
        return name.Length > WindowsPrefix.Length && name.StartsWith(WindowsPrefix, StringComparison.OrdinalIgnoreCase)
            ? name[WindowsPrefix.Length..]
            : name;
    }
}
