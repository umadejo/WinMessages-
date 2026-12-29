using System.Globalization;

namespace WinMessages.Core;

/// <summary>Formato de los ficheros del historial: uno por día y una muestra por línea.</summary>
public static class ResourceHistory
{
    public const int Days = 7;

    private const string Prefix = "recursos-";
    private const int MaxName = 100;
    private const int MaxProcesses = 200;

    public static string FileName(DateTime time) => DayFile.Name(Prefix, time);

    /// <summary>Día de un fichero del historial, o <c>null</c> si no lo es: los demás no se tocan.</summary>
    public static DateTime? ReadDay(string name) => DayFile.ReadDay(Prefix, name);

    public static string Format(ResourceSample sample) => string.Join('\t',
    [
        DayFile.FormatTime(sample.Time),
        ToText(sample.Cpu),
        ToText(sample.UsedMemory),
        ToText(sample.TotalMemory),
        .. sample.Processes.Select(use => string.Join('|', CleanName(use.Name), ToText(use.Cpu), ToText(use.Memory), ToText(use.Count))),
    ]);

    /// <summary><c>null</c> si la línea está a medias o dañada: se pierde esa muestra y no las demás.</summary>
    public static ResourceSample? Parse(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length is < 4 or > 4 + MaxProcesses
            || !DayFile.IsTime(parts[0], out var time)
            || !IsPercent(parts[1], out var cpu)
            || !IsCount(parts[2], out var used)
            || !IsCount(parts[3], out var total) || total == 0 || used > total)
        {
            return null;
        }

        var processes = new List<ProcessUse>();
        foreach (var part in parts.Skip(4))
        {
            var fields = part.Split('|');
            if (fields.Length != 4 || !IsPercent(fields[1], out var share) || !IsCount(fields[2], out var memory) || !IsCount(fields[3], out var count) || count > 100_000)
            {
                return null;
            }

            processes.Add(new(CleanName(fields[0]), share, memory, (int)count));
        }

        return new(time, cpu, used, total, processes);
    }

    // Cualquier programa elige su nombre: no puede romper el fichero ni lo que se ve.
    private static string CleanName(string name)
    {
        var text = LineFormatter.ToSingleLine(name).Replace('|', ' ').Trim();
        return text.Length > MaxName ? text[..MaxName] : text.Length == 0 ? Tr("(sin nombre)") : text;
    }

    private static string ToText(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string ToText(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool IsPercent(string text, out double value) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value <= 100;

    private static bool IsCount(string text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value < 1L << 50;
}
