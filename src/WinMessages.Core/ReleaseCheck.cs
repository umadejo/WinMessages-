using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinMessages.Core;

/// <summary>Versión publicada de WinMessages.</summary>
/// <param name="Published">En UTC.</param>
public sealed record PublishedRelease(Version Version, DateTime Published);

/// <summary>Compara la versión abierta con la última publicada. Aquí no hay conexión: la hace la ventana.</summary>
public static partial class ReleaseCheck
{
    public const string Service = "https://api.github.com/repos/umadejo/WinMessages-/releases/latest";

    /// <summary>Fija: de la respuesta no se usa ninguna dirección.</summary>
    public static readonly Uri Page = new("https://github.com/umadejo/WinMessages-/releases/latest");

    /// <summary>Lee solo el número y la fecha. Lo demás se ignora: cualquiera podría haber cambiado la respuesta.</summary>
    /// <exception cref="InvalidDataException">No tiene la forma esperada.</exception>
    public static PublishedRelease Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (Tag().Match(ServiceText.Text(root, "tag_name")) is { Success: true } tag
                && DateTime.TryParseExact(ServiceText.Text(root, "published_at"), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var published))
            {
                return new(new Version(Part(1), Part(2), Part(3)), published);
            }

            int Part(int group) => int.Parse(tag.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            // Igual que si faltara el número.
        }

        throw new InvalidDataException(Tr("no se entiende la respuesta del servicio."));
    }

    public static bool IsNewer(PublishedRelease latest, Version current) => latest.Version > Shorten(current);

    public static string Describe(PublishedRelease latest, Version current)
    {
        var (found, own) = (latest.Version, Shorten(current));
        var day = latest.Published.ToLocalTime().ToString("d MMM yyyy", Languages.Current.Culture);
        return found > own ? Tr($"Hay una versión nueva: la {found}, del {day}. Tienes la {own}.")
            : found == own ? Tr($"Tienes la última versión, la {own}, del {day}.")
            : Tr($"Tienes la {own}, posterior a la última publicada, la {found}.");
    }

    // La del programa lleva un cuarto número.
    private static Version Shorten(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));

    [GeneratedRegex(@"\Av([0-9]{1,4})\.([0-9]{1,4})\.([0-9]{1,4})\z")]
    private static partial Regex Tag();
}
