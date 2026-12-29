using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinMessages.Core;

/// <summary>
/// Lee los idiomas que añade el usuario: un archivo por idioma, en la carpeta <c>idiomas</c> de al lado del programa.
/// Es el único que los abre, aprobado por el usuario, y solo para leer. No son fiables: lo que no encaja se descarta.
/// </summary>
public static partial class LanguageFiles
{
    public const string Folder = "idiomas";

    private const long MaxSize = 2_000_000;
    private const int MaxFiles = 50;
    private const int MaxName = 40;

    public static (IReadOnlyList<Language> Languages, IReadOnlyList<Func<string>> Problems) Read(string folder)
    {
        var languages = new List<Language>();
        var problems = new List<Func<string>>();
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*.json").Take(MaxFiles).Order(StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileNameWithoutExtension(path);

                    // La plantilla en inglés está ahí para copiarla.
                    if (name.ToLowerInvariant() is not ("en" or "es"))
                    {
                        Add(path, name);
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problems.Add(() => $"{Folder}: {ExportFile.Describe(error)}");
        }

        return (languages, problems);

        void Add(string path, string name)
        {
            try
            {
                languages.Add(ReadFile(path, name));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or RejectedException)
            {
                problems.Add(() => $"{Folder}\\{LineFormatter.ToSingleLine(name)}.json: {Describe(error)}");
            }
        }
    }

    private static string Describe(Exception error) => error switch
    {
        RejectedException rejected => rejected.Reason(),
        JsonException { LineNumber: { } line } => Tr($"tiene un error de escritura en la línea {line + 1}."),
        JsonException => Tr("tiene un error de escritura."),
        _ => ExportFile.Describe(error),
    };

    private static Language ReadFile(string path, string code)
    {
        CheckCode(code);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxSize)
        {
            throw new RejectedException(() => Tr("es demasiado grande."));
        }

        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return Parse(code, document.RootElement);
    }

    private static void CheckCode(string code)
    {
        try
        {
            if (Code().IsMatch(code))
            {
                if (CultureInfo.GetCultureInfo(code, predefinedOnly: true).TextInfo.IsRightToLeft)
                {
                    throw new RejectedException(() => Tr("los idiomas que se escriben de derecha a izquierda no se pueden usar."));
                }

                return;
            }
        }
        catch (CultureNotFoundException)
        {
            // El motivo es el mismo.
        }

        throw new RejectedException(() => Tr("el nombre del archivo no es un código de idioma, como fr o pt-BR."));
    }

    private static Language Parse(string code, JsonElement root)
    {
        var texts = ParseTexts(root);
        var name = root.TryGetProperty("language", out var own) && own.ValueKind == JsonValueKind.String ? LineFormatter.ToSingleLine(own.GetString()!) : "";
        return new(code, name.Length is > 0 and <= MaxName ? name : code, new(texts), false);
    }

    /// <summary>Se queda con las traducciones que encajan con su texto en español.</summary>
    internal static IReadOnlyDictionary<string, string> ParseTexts(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("texts", out var list) || list.ValueKind != JsonValueKind.Object)
        {
            throw new RejectedException(() => Tr("no tiene la forma de la plantilla en.json."));
        }

        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in list.EnumerateObject())
        {
            if (item.Value.ValueKind == JsonValueKind.String && item.Value.GetString() is { } text && Fits(item.Name, text))
            {
                texts[item.Name] = text;
            }
        }

        return texts;
    }

    /// <summary>Con los mismos huecos para datos y las mismas columnas, sin signos de control y sin un tamaño absurdo.</summary>
    public static bool Fits(string spanish, string text) =>
        text.Length > 0 && text.Length <= (4 * spanish.Length) + 60
        && text.Count(letter => letter == '\t') == spanish.Count(letter => letter == '\t')
        && (spanish.Contains('\n') || !text.Contains('\n'))
        && !text.Any(letter => (char.IsControl(letter) && letter is not ('\t' or '\n')) || char.GetUnicodeCategory(letter) == UnicodeCategory.Format)
        && Slots(text).SequenceEqual(Slots(spanish))
        && Slot().Replace(text, "").IndexOfAny(['{', '}']) < 0;

    private static IEnumerable<string> Slots(string text) => Slot().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Slot();

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z]{4})?(-[A-Za-z]{2})?$")]
    private static partial Regex Code();

    // El motivo se escribe después, cuando ya se sabe en qué idioma.
    private sealed class RejectedException(Func<string> reason) : Exception
    {
        public Func<string> Reason { get; } = reason;
    }
}
