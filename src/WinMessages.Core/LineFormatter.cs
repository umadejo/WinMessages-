using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WinMessages.Core;

/// <summary>Convierte un evento en una sola línea al estilo de <c>/var/log/messages</c>.</summary>
public static partial class LineFormatter
{
    private static string MissingMessage => Tr("(sin mensaje)");

    // Fijos para que la salida no dependa de la configuración regional del equipo.
    private static readonly PerLanguage<string[]> Months = new(() =>
        [Tr("ene"), Tr("feb"), Tr("mar"), Tr("abr"), Tr("may"), Tr("jun"), Tr("jul"), Tr("ago"), Tr("sep"), Tr("oct"), Tr("nov"), Tr("dic")]);

    public static string Format(EventEntry entry)
    {
        return $"{FormatTime(entry.TimeCreated)}  {ToSingleLine(entry.Computer)}  {FormatBody(entry)}";
    }

    public static string Format(EventGroup group)
    {
        var latest = group.Latest;
        return $"{group.Count,6}x  {FormatTime(group.First)} → {FormatTime(latest.TimeCreated)}  " +
            $"{ToSingleLine(latest.Computer)}  {ToSingleLine(latest.Channel)}  {FormatBody(latest)}";
    }

    /// <summary>Mensaje limpio en una sola línea o, si no lo hay, los valores del evento.</summary>
    public static string FormatMessage(EventEntry entry)
    {
        var message = entry.Message is null ? "" : ToSingleLine(entry.Message);
        if (message.Length > 0)
        {
            return message;
        }

        var values = string.Join(" | ", entry.Properties.Select(ToSingleLine).Where(value => value.Length > 0));
        return values.Length == 0 ? MissingMessage : $"{MissingMessage} {values}";
    }

    /// <summary>Limpia un texto como el de la lista, pero conserva los saltos de línea y las tabulaciones.</summary>
    public static string CleanMultiline(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in AnsiSequence().Replace(text, "").ReplaceLineEndings("\n"))
        {
            if (c is '\n')
            {
                result.AppendLine();
            }
            else if (c is '\t' || !(char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
            {
                result.Append(c);
            }
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>Proveedor y, si lo hay, ID del evento: <c>Disk[153]</c>.</summary>
    public static string FormatSource(EventEntry entry) =>
        entry.EventId is { } id ? $"{ToSingleLine(entry.Provider)}[{id}]" : ToSingleLine(entry.Provider);

    private static string FormatBody(EventEntry entry) =>
        $"{FormatSource(entry)}  {entry.Severity.ToLabel()}  {FormatMessage(entry)}";

    private static string FormatTime(DateTime time) =>
        $"{Months.Value[time.Month - 1]} {time.Day,2} {time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";

    // El texto de los eventos no es fiable: podría manipular la terminal o falsificar líneas.
    public static string ToSingleLine(string text)
    {
        var result = new StringBuilder(text.Length);
        var pendingSpace = false;

        foreach (var c in AnsiSequence().Replace(text, ""))
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                pendingSpace = result.Length > 0;
                continue;
            }

            // Caracteres invisibles, entre ellos los que invierten la dirección del texto.
            if (char.GetUnicodeCategory(c) == UnicodeCategory.Format)
            {
                continue;
            }

            if (pendingSpace)
            {
                result.Append(' ');
                pendingSpace = false;
            }

            result.Append(c);
        }

        return result.ToString();
    }

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex AnsiSequence();
}
