using System.Globalization;

namespace WinMessages.Core;

/// <summary>Nombre de los ficheros de un historial: uno por día.</summary>
internal static class DayFile
{
    private const string Extension = ".txt";
    private const string DayFormat = "yyyy-MM-dd";
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static string Name(string prefix, DateTime time) => prefix + time.ToString(DayFormat, CultureInfo.InvariantCulture) + Extension;

    public static DateTime? ReadDay(string prefix, string name) =>
        name.Length == prefix.Length + DayFormat.Length + Extension.Length
        && name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(Extension, StringComparison.Ordinal)
        && DateTime.TryParseExact(name.AsSpan(prefix.Length, DayFormat.Length), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    public static string FormatTime(DateTime time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static bool IsTime(string text, out DateTime time) => DateTime.TryParseExact(
        text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
}
