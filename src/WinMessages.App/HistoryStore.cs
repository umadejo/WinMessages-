using System.Globalization;
using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Historial de recursos y temperaturas guardado en el equipo.</summary>
public interface IHistoryStore
{
    IReadOnlyList<ResourceSample> Load(DateTime since);

    IReadOnlyList<TemperatureSample> LoadTemperatures(DateTime since);

    /// <summary>Borra las muestras guardadas, también las temperaturas.</summary>
    void Clear();
}

/// <summary>
/// Único archivo que guarda el historial, aprobado por el usuario, y solo si activa el registro. Escribe en una carpeta propia,
/// y de ella solo borra sus ficheros, por su nombre exacto. Nunca lo hace como administrador.
/// </summary>
public sealed class HistoryStore(string? folder = null) : IHistoryStore
{
    private const string StateFile = "ultima-lectura.txt";

    // Un día ocupa menos de 1 MB: uno mucho mayor no es nuestro o está dañado.
    private const long MaxSize = 10_000_000;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Recursos");

    public IReadOnlyList<ResourceSample> Load(DateTime since)
    {
        return [.. LoadDays(ResourceHistory.ReadDay, since).Select(ResourceHistory.Parse).OfType<ResourceSample>().Where(sample => sample.Time >= since).OrderBy(sample => sample.Time)];
    }

    public IReadOnlyList<TemperatureSample> LoadTemperatures(DateTime since)
    {
        return [.. LoadDays(TemperatureHistory.ReadDay, since).Select(TemperatureHistory.Parse).OfType<TemperatureSample>().Where(sample => sample.Time >= since).OrderBy(sample => sample.Time)];
    }

    public void Add(ResourceSample sample)
    {
        ThrowIfElevated();
        Append(ResourceHistory.FileName(sample.Time), ResourceHistory.Format(sample), sample.Time);
    }

    public void Add(TemperatureSample sample)
    {
        ThrowIfElevated();
        Append(TemperatureHistory.FileName(sample.Time), TemperatureHistory.Format(sample), sample.Time);
    }

    public void Clear()
    {
        ThrowIfElevated();
        foreach (var item in FindDays(ReadAnyDay).ToList())
        {
            File.Delete(item.Path);
        }

        File.Delete(Path.Combine(folder, StateFile));
    }

    /// <summary>Lectura de la muestra anterior, para calcular el consumo desde entonces. <c>null</c> si no hay o no sirve.</summary>
    public ProcessReading? LoadState()
    {
        var lines = ReadLines(Path.Combine(folder, StateFile)).ToList();
        if (lines.Count == 0 || lines[0].Split('\t') is not [var time, var cores, var idle] || !IsNumber(time, out var ticks) || ticks > DateTime.MaxValue.Ticks
            || !IsNumber(cores, out var count) || !IsNumber(idle, out var unused))
        {
            return null;
        }

        var processes = new List<ProcessCounter>();
        foreach (var line in lines.Skip(1))
        {
            if (line.Split('\t') is [var id, var start, var cpu] && IsNumber(id, out var number) && number <= int.MaxValue && IsNumber(start, out var began) && IsNumber(cpu, out var used))
            {
                processes.Add(new((int)number, began, "", used, 0));
            }
        }

        return new(new DateTime(ticks, DateTimeKind.Utc), (int)Math.Min(count, int.MaxValue), 0, 0, unused, processes);
    }

    public void SaveState(ProcessReading reading)
    {
        ThrowIfElevated();
        Directory.CreateDirectory(folder);
        File.WriteAllLines(
            Path.Combine(folder, StateFile),
            [Join(reading.Time.Ticks, reading.Cores, reading.Idle), .. reading.Processes.Select(process => Join(process.Id, process.Start, process.Cpu))]);
    }

    private static DateTime? ReadAnyDay(string name) => ResourceHistory.ReadDay(name) ?? TemperatureHistory.ReadDay(name);

    private void Append(string name, string line, DateTime time)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);

        // Si la muestra anterior quedó a medias, esta empieza en su propia línea y no se pierde.
        File.AppendAllText(path, Environment.NewLine + line);
        foreach (var item in FindDays(ReadAnyDay).Where(item => item.Day < time.Date.AddDays(-ResourceHistory.Days)).ToList())
        {
            File.Delete(item.Path);
        }
    }

    // El nombre lleva la fecha UTC, como las muestras.
    private IEnumerable<string> LoadDays(Func<string, DateTime?> readDay, DateTime since) =>
        FindDays(readDay).Where(item => item.Day >= since.Date).SelectMany(item => ReadLines(item.Path));

    private IEnumerable<(string Path, DateTime Day)> FindDays(Func<string, DateTime?> readDay) => !Directory.Exists(folder) ? [] :
        from path in Directory.EnumerateFiles(folder)
        let day = readDay(Path.GetFileName(path))
        where day is not null
        select (path, day.Value);

    private static IEnumerable<string> ReadLines(string path) =>
        File.Exists(path) && new FileInfo(path).Length <= MaxSize ? File.ReadLines(path) : [];

    private static bool IsNumber(string text, out long value) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static string Join(params long[] values) => string.Join('\t', values.Select(value => value.ToString(CultureInfo.InvariantCulture)));

    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se guarda el historial."));
        }
    }
}
