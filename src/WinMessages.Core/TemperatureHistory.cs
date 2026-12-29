using System.Globalization;

namespace WinMessages.Core;

/// <summary>Formato de los ficheros con las temperaturas: uno por día y una anotación por línea.</summary>
public static class TemperatureHistory
{
    private const string Prefix = "temperaturas-";
    private const int MaxItems = 100;

    public static string FileName(DateTime time) => DayFile.Name(Prefix, time);

    /// <summary>Día de un fichero, o <c>null</c> si no es de los nuestros.</summary>
    public static DateTime? ReadDay(string name) => DayFile.ReadDay(Prefix, name);

    public static string Format(TemperatureSample sample) => string.Join('\t',
    [
        DayFile.FormatTime(sample.Time),
        .. sample.Items.Select(item => $"{Temperature.CleanName(item.Name)}|{item.Value.ToString("0.#", CultureInfo.InvariantCulture)}"),
    ]);

    /// <summary><c>null</c> si la línea está a medias o dañada.</summary>
    public static TemperatureSample? Parse(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length is < 2 or > MaxItems + 1 || !DayFile.IsTime(parts[0], out var time))
        {
            return null;
        }

        var items = new List<Temperature>();
        foreach (var part in parts.Skip(1))
        {
            if (part.Split('|') is not [var name, var text]
                || !double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                || !Temperature.IsPossible(value))
            {
                return null;
            }

            items.Add(new(Temperature.CleanName(name), value));
        }

        return new(time, items);
    }
}
