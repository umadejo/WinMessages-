using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <summary>Lee CBS.log y dism.log como si fueran canales. Solo abre esos archivos, y solo para leer.</summary>
/// <remarks>
/// Columnas fijas: fecha (0-18), nivel (desde 21), componente (43-49, a veces vacío) y mensaje (desde 50).
/// Las líneas sin fecha continúan el mensaje anterior.
/// </remarks>
public sealed class TextLogSource(IReadOnlyDictionary<string, string> paths) : IEventSource
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";
    private const int LevelStart = 21;
    private const int ComponentStart = 43;
    private const int MessageStart = 50;

    // Un archivo dañado y sin fechas no debe acabar entero en un solo mensaje.
    private const int MaxMessageLength = 100_000;

    public static IReadOnlyList<string> Channels { get; } = ["CBS", "DISM"];

    public TextLogSource()
        : this(DefaultPaths())
    {
    }

    public static bool IsTextLog(string channel) => Channels.Contains(channel, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// El número de registro es el de la línea. No hay ID de evento, así que un filtro por ID no deja pasar ninguno.
    /// </summary>
    public IEnumerable<EventEntry> Read(string channel, EventFilter filter)
    {
        var name = Channels.First(item => item.Equals(channel, StringComparison.OrdinalIgnoreCase));
        return filter.Ids.Count > 0 ? [] : ReadFile(name, paths[name]).Where(entry => Matches(entry, filter));
    }

    private static Dictionary<string, string> DefaultPaths()
    {
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Logs");
        return new()
        {
            ["CBS"] = Path.Combine(logs, "CBS", "CBS.log"),
            ["DISM"] = Path.Combine(logs, "DISM", "dism.log"),
        };
    }

    private static IEnumerable<EventEntry> ReadFile(string channel, string path)
    {
        // Compartido del todo: Windows puede seguir escribiendo, renombrando o borrando el archivo.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        EventEntry? current = null;
        var message = new StringBuilder();
        long number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (Parse(line, channel, number) is { } next)
            {
                if (current is not null)
                {
                    yield return current with { Message = message.ToString() };
                }

                current = next;
                message = new StringBuilder(next.Message);
            }
            else if (current is not null && message.Length + line.Length < MaxMessageLength)
            {
                message.Append('\n').Append(line);
            }
        }

        if (current is not null)
        {
            yield return current with { Message = message.ToString() };
        }
    }

    private static EventEntry? Parse(string line, string channel, long number)
    {
        if (line.Length <= LevelStart
            || line[DateFormat.Length] != ','
            || !DateTime.TryParseExact(
                line.AsSpan(0, DateFormat.Length), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time))
        {
            return null;
        }

        var rest = line.AsSpan(LevelStart);
        var end = rest.IndexOf(' ');
        var level = end < 0 ? rest : rest[..end];

        var component = "";
        var message = end < 0 ? "" : rest[end..].Trim().ToString();
        if (line.Length > MessageStart && line[ComponentStart - 1] == ' ' && line[MessageStart - 1] == ' ')
        {
            component = line[ComponentStart..MessageStart].Trim();
            message = line[MessageStart..].Trim();
        }

        return new EventEntry(
            time, channel, number, Environment.MachineName, component.Length > 0 ? component : channel, null, ToLevel(level), message);
    }

    private static byte ToLevel(ReadOnlySpan<char> name) =>
        name.Equals("Fatal", StringComparison.OrdinalIgnoreCase) ? (byte)1
        : name.Equals("Error", StringComparison.OrdinalIgnoreCase) ? (byte)2
        : name.StartsWith("Warn", StringComparison.OrdinalIgnoreCase) ? (byte)3
        : (byte)4;

    // Los eventos de Windows se filtran en la consulta; aquí no hay consulta.
    private static bool Matches(EventEntry entry, EventFilter filter) =>
        entry.TimeCreated >= filter.Since
        && (filter.Until is not { } until || entry.TimeCreated <= until)
        && filter.MatchesLevel(entry.Severity)
        && (filter.Providers.Count == 0 || filter.Providers.Contains(entry.Provider, StringComparer.OrdinalIgnoreCase))
        && !filter.IsHidden(entry.Provider, entry.EventId);
}
