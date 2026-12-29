using System.Globalization;

namespace WinMessages.Core;

/// <summary>Interpreta los filtros escritos por el usuario. Los errores son <see cref="FormatException"/> con un texto para mostrar.</summary>
public static class FilterParser
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss",
    ];

    /// <summary>
    /// Acepta una duración hacia atrás (30m, 24h, 7d) o una fecha local; sin hora equivale a las 00:00.
    /// Los minutos y las horas son tiempo real, aunque cambie la hora; los días, los del calendario.
    /// </summary>
    public static DateTime ParseTime(string text, DateTime now)
    {
        text = text.Trim();

        if (text.Length > 1
            && int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            try
            {
                switch (char.ToLowerInvariant(text[^1]))
                {
                    case 'm': return now.ToUniversalTime().AddMinutes(-amount).ToLocalTime();
                    case 'h': return now.ToUniversalTime().AddHours(-amount).ToLocalTime();
                    case 'd': return now.AddDays(-amount);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new FormatException(Tr($"La duración \"{text}\" es demasiado grande."));
            }
        }

        if (DateTime.TryParseExact(
            text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date))
        {
            return date;
        }

        throw new FormatException(
            Tr($"\"{text}\" no es una duración (30m, 24h, 7d) ni una fecha (2026-12-27 o \"2026-12-27 10:15\")."));
    }

    public static IReadOnlyList<Severity> ParseLevels(string text) => [.. ParseNames(text).Select(ParseLevel).Distinct()];

    public static IReadOnlyList<int> ParseIds(string text) => CheckCount([.. ParseNames(text).Select(ParseId).Distinct()]);

    public static IReadOnlyList<string> ParseProviders(string text)
    {
        var names = CheckCount(ParseNames(text));
        return names.FirstOrDefault(name => !EventQuery.CanQuote(name)) is { } invalid
            ? throw new FormatException(Tr($"El proveedor {invalid} mezcla comillas simples y dobles, y Windows no permite buscarlo."))
            : names;
    }

    /// <summary>Acepta un ID, un proveedor o los dos como en la lista: <c>Disk[153]</c>.</summary>
    public static IReadOnlyList<HiddenEvent> ParseHidden(string text) => [.. ParseNames(text).Select(ParseHiddenEvent)];

    private static HiddenEvent ParseHiddenEvent(string text)
    {
        if (text.All(char.IsAsciiDigit))
        {
            return new(null, ParseId(text));
        }

        int? id = null;
        var provider = text;
        if (text.EndsWith(']') && text.LastIndexOf('[') is >= 0 and var start)
        {
            id = ParseId(text[(start + 1)..^1]);
            provider = text[..start].TrimEnd();
        }

        return provider.Length > 0
            ? new(provider, id)
            : throw new FormatException(Tr($"Falta el proveedor en \"{text}\"."));
    }

    /// <summary>Separa una lista por comas, sin repetidos.</summary>
    public static IReadOnlyList<string> ParseNames(string text)
    {
        var names = text.Split(',', StringSplitOptions.TrimEntries);
        return names.Contains("")
            ? throw new FormatException(Tr("Falta un valor."))
            : [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Acepta un solo signo, como "," o ";", o la palabra "tab".</summary>
    public static char ParseSeparator(string text)
    {
        if (text.Equals("tab", StringComparison.OrdinalIgnoreCase))
        {
            return '\t';
        }

        return text is [var separator] && CsvFormatter.IsValidSeparator(separator)
            ? separator
            : throw new FormatException(Tr($"\"{text}\" no es un separador. Usa un signo como \",\" o \";\", o la palabra tab."));
    }

    private static Severity ParseLevel(string name)
    {
        foreach (var severity in Enum.GetValues<Severity>())
        {
            if (severity.ToLabel().Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return severity;
            }
        }

        throw new FormatException(Tr($"\"{name}\" no es una severidad. Usa crit, error, warn, info o debug."));
    }

    private static int ParseId(string text) =>
        ushort.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new FormatException(Tr($"\"{text}\" no es un ID de evento. Debe ser un número de 0 a 65535."));

    private static IReadOnlyList<T> CheckCount<T>(IReadOnlyList<T> values) =>
        values.Count <= EventQuery.MaxValues
            ? values
            : throw new FormatException(Tr($"Hay demasiados valores: el máximo es {EventQuery.MaxValues}."));
}
