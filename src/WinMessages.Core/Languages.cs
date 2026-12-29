using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace WinMessages.Core;

/// <summary>Idioma de los textos del programa.</summary>
/// <param name="Code">El de Windows, como <c>es</c> o <c>pt-BR</c>.</param>
/// <param name="Name">Cómo se llama ese idioma en ese idioma.</param>
/// <param name="Texts">Traducción de cada texto en español. Se lee al usarla por primera vez, para no retrasar el arranque.</param>
/// <param name="IsOfficial">Viene dentro del programa. Los demás los puede haber escrito cualquiera.</param>
public sealed record Language(string Code, string Name, Lazy<IReadOnlyDictionary<string, string>> Texts, bool IsOfficial)
{
    /// <summary>Para escribir números, porcentajes y días.</summary>
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(Code switch { "es" => "es-ES", "en" => "en-US", _ => Code });

    // Lo que lee un lector de pantalla en la lista de idiomas.
    public override string ToString() => Name;
}

/// <summary>Idiomas disponibles y el que se usa. El español está en el código y los demás son una lista de traducciones.</summary>
public static class Languages
{
    // Para usar otro idioma un momento, sin cambiar el de los demás hilos.
    private static readonly AsyncLocal<Language?> Scoped = new();
    private static volatile Language chosen = new("es", "Español", new(() => new Dictionary<string, string>()), true);

    public static Language Spanish { get; } = chosen;

    public static Language English { get; } = new("en", "English", new(LoadEnglish), true);

    /// <summary>Los de dentro del programa y, después, los añadidos.</summary>
    public static IReadOnlyList<Language> Available { get; private set; } = [Spanish];

    /// <summary>El idioma en uso.</summary>
    public static Language Current => Scoped.Value ?? chosen;

    /// <summary>Lee los idiomas añadidos en la carpeta de al lado del programa. Como administrador solo valen los de dentro.</summary>
    /// <returns>Los archivos que no se han podido usar y el motivo, que se escribe en el idioma de ese momento.</returns>
    public static IReadOnlyList<Func<string>> Load() => Load(Path.Combine(AppContext.BaseDirectory, LanguageFiles.Folder), Environment.IsPrivilegedProcess);

    public static IReadOnlyList<Func<string>> Load(string folder, bool isAdministrator)
    {
        var (added, problems) = isAdministrator ? ([], []) : LanguageFiles.Read(folder);
        Available = [Spanish, English, .. added];
        return problems;
    }

    public static void Use(Language language) => chosen = language;

    /// <summary>El idioma pedido, como <c>en</c>, o <c>null</c> si no está.</summary>
    public static Language? Find(string code) => Available.FirstOrDefault(item => item.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>El que mejor va con el idioma de Windows. Si no está, inglés.</summary>
    public static Language Choose(CultureInfo windows)
    {
        for (var culture = windows; culture.Name.Length > 0; culture = culture.Parent)
        {
            if (Find(culture.Name) is { } found)
            {
                return found;
            }
        }

        return English;
    }

    /// <summary>
    /// Escribe un texto sin usar traducciones añadidas, que podrían decir otra cosa. Para lo que el usuario tiene que confirmar.
    /// </summary>
    public static T Official<T>(Func<T> write) => Current.IsOfficial ? write() : With(English, write);

    /// <summary>Escribe un texto en otro idioma, sin cambiar el que se usa.</summary>
    public static T With<T>(Language language, Func<T> write)
    {
        var previous = Scoped.Value;
        Scoped.Value = language;
        try
        {
            return write();
        }
        finally
        {
            Scoped.Value = previous;
        }
    }

    /// <summary>La traducción de un texto. Si falta, en inglés y, si tampoco, en español.</summary>
    public static string Translate(string spanish)
    {
        var language = Current;
        return ReferenceEquals(language, Spanish) ? spanish
            : language.Texts.Value.TryGetValue(spanish, out var text) || English.Texts.Value.TryGetValue(spanish, out text) ? text
            : spanish;
    }

    private static IReadOnlyDictionary<string, string> LoadEnglish()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinMessages.Core.en.json")!;
        using var document = JsonDocument.Parse(stream);
        return LanguageFiles.ParseTexts(document.RootElement);
    }
}

/// <summary>Valor que lleva textos dentro: se vuelve a preparar al cambiar de idioma.</summary>
internal sealed class PerLanguage<T>(Func<T> create) where T : class
{
    private Tuple<Language, T>? last;

    public T Value
    {
        get
        {
            var language = Languages.Current;
            var known = last;
            if (known is null || !ReferenceEquals(known.Item1, language))
            {
                last = known = Tuple.Create(language, create());
            }

            return known.Item2;
        }
    }
}
