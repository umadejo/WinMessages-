using System.Globalization;

namespace WinMessages.Core;

/// <summary>Convierte eventos en filas CSV (RFC 4180) que Excel abre sin ejecutar su contenido.</summary>
public static class CsvFormatter
{
    private static string[] Columns =>
        [Tr("Fecha"), Tr("Equipo"), Tr("Canal"), Tr("Proveedor"), Tr("ID"), Tr("Severidad"), Tr("Mensaje"), Tr("Registro")];

    private static string[] GroupColumns =>
        [Tr("Veces"), Tr("Primera"), Tr("Última"), Tr("Equipo"), Tr("Canal"), Tr("Proveedor"), Tr("ID"), Tr("Severidad"), Tr("Mensaje")];

    /// <summary>Separador de listas de Windows, que es el que espera Excel.</summary>
    public static char RegionalSeparator =>
        CultureInfo.CurrentCulture.TextInfo.ListSeparator is [var separator] && IsValidSeparator(separator)
            ? separator
            : ';';

    public static bool IsValidSeparator(char value) =>
        value == '\t' || !(char.IsLetterOrDigit(value) || char.IsWhiteSpace(value) || char.IsControl(value) || value is '"' or '\'');

    public static string Header(char separator) => Join(Columns, separator);

    public static string GroupHeader(char separator) => Join(GroupColumns, separator);

    public static string Format(EventEntry entry, char separator) => Join(
        [
            FormatTime(entry.TimeCreated),
            ToSafeText(entry.Computer),
            ToSafeText(entry.Channel),
            ToSafeText(entry.Provider),
            entry.EventId?.ToString(CultureInfo.InvariantCulture) ?? "",
            entry.Severity.ToLabel(),
            Neutralize(LineFormatter.FormatMessage(entry)),
            entry.RecordId.ToString(CultureInfo.InvariantCulture),
        ],
        separator);

    public static string Format(EventGroup group, char separator) => Join(
        [
            group.Count.ToString(CultureInfo.InvariantCulture),
            FormatTime(group.First),
            FormatTime(group.Latest.TimeCreated),
            ToSafeText(group.Latest.Computer),
            ToSafeText(group.Latest.Channel),
            ToSafeText(group.Latest.Provider),
            group.Latest.EventId?.ToString(CultureInfo.InvariantCulture) ?? "",
            group.Latest.Severity.ToLabel(),
            Neutralize(LineFormatter.FormatMessage(group.Latest)),
        ],
        separator);

    private static string FormatTime(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string ToSafeText(string text) => Neutralize(LineFormatter.ToSingleLine(text));

    // Excel ejecuta como fórmula lo que empieza así, aunque vaya entre comillas.
    private static string Neutralize(string text) => text is ['=' or '+' or '-' or '@', ..] ? "'" + text : text;

    private static string Join(IEnumerable<string> fields, char separator) =>
        string.Join(separator, fields.Select(field => Quote(field, separator)));

    private static string Quote(string field, char separator) =>
        field.Contains(separator) || field.AsSpan().ContainsAny('"', '\r', '\n')
            ? $"\"{field.Replace("\"", "\"\"")}\""
            : field;
}
