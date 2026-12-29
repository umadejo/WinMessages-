using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace WinMessages.Core;

/// <summary>Lee respuestas de servicios de internet. Nada es fiable: ni la forma del JSON ni el texto que trae.</summary>
internal static partial class ServiceText
{
    public static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        List(parent, name).Where(item => item.ValueKind == JsonValueKind.Object);

    public static string Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : "";

    public static int Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;

    public static bool IsTrue(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>Convierte HTML en texto. No se interpreta nada: las etiquetas se quitan.</summary>
    public static string FromHtml(string html)
    {
        var lines = BlockEnd().Replace(ListItem().Replace(html, "\n- "), "\n");
        return BlankLines().Replace(LineFormatter.CleanMultiline(HttpUtility.HtmlDecode(Tag().Replace(lines, ""))), "\n\n").Trim();
    }

    /// <summary>Solo palabras, separadas y rodeadas por un espacio, para comparar palabras enteras.</summary>
    public static string Normalize(string text) => $" {NotWord().Replace(text.ToLowerInvariant(), " ").Trim()} ";

    public static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var end = text.LastIndexOfAny([' ', '\n'], maxLength);
        return text[..(end > 0 ? end : maxLength)].TrimEnd() + "…";
    }

    private static IEnumerable<JsonElement> List(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray()
            : [];

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
    private static partial Regex NotWord();

    // También se para en el siguiente <: si no, un texto dañado con millones de < tardaría horas.
    [GeneratedRegex(@"<li\b[^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"</(p|pre|h\d|ul|ol|blockquote|div)>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<[^<>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"(\r?\n[ \t]*){3,}")]
    private static partial Regex BlankLines();
}
