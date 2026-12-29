namespace WinMessages.Core;

public enum TemperatureKind
{
    /// <summary>El historial solo guarda el nombre.</summary>
    Unknown,
    Gpu,
    Disk,
}

/// <summary>Temperatura de un componente, en grados Celsius.</summary>
/// <param name="Name">Lo identifica también en el historial.</param>
/// <param name="Limit">Desde qué temperatura avisa el fabricante, o <c>null</c> si no lo dice.</param>
/// <param name="Others">Otros sensores del mismo componente.</param>
public sealed record Temperature(string Name, double Value, double? Limit = null, IReadOnlyList<double>? Others = null, TemperatureKind Kind = TemperatureKind.Unknown)
{
    /// <summary>
    /// Limpia los nombres, que son texto no fiable, y numera los repetidos: dos discos iguales no se pueden confundir.
    /// </summary>
    public static IReadOnlyList<Temperature> Clean(IEnumerable<Temperature> items)
    {
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Temperature>();
        foreach (var item in items)
        {
            var name = CleanName(item.Name);
            var count = used[name] = used.GetValueOrDefault(name) + 1;
            result.Add(item with { Name = count == 1 ? name : $"{name} ({count})" });
        }

        return result;
    }

    /// <summary>Fuera de aquí no es una temperatura: el sensor no contesta o el dato está dañado. Muchos dicen 0 cuando no la saben.</summary>
    public static bool IsPossible(double value) => value is > -40 and < 150 and not 0;

    internal static string CleanName(string name)
    {
        var text = LineFormatter.ToSingleLine(name).Replace('|', ' ').Trim();
        return text.Length > 100 ? text[..100] : text.Length == 0 ? Tr("(sin nombre)") : text;
    }
}

/// <param name="Time">En UTC.</param>
public sealed record TemperatureSample(DateTime Time, IReadOnlyList<Temperature> Items);

/// <summary>Interpreta lo que contesta Windows. No se fía de ningún valor.</summary>
public static class TemperatureParser
{
    /// <summary>Tamaño de la respuesta de la gráfica con sus medidas (D3DKMT_ADAPTER_PERFDATA).</summary>
    public const int GpuSize = 64;

    /// <summary>Tamaño de la respuesta de la gráfica con sus límites (D3DKMT_ADAPTER_PERFDATACAPS).</summary>
    public const int GpuLimitsSize = 40;

    private const int DiskHeader = 24;
    private const int DiskSensor = 16;

    /// <summary>Respuesta de un disco (STORAGE_TEMPERATURE_DATA_DESCRIPTOR). <c>null</c> si no dice su temperatura.</summary>
    /// <remarks>El primer sensor es la temperatura del disco entero, a la que se refieren los límites.</remarks>
    public static Temperature? ReadDisk(string name, ReadOnlySpan<byte> data)
    {
        if (data.Length < DiskHeader)
        {
            return null;
        }

        var values = new List<double>();
        var count = BitConverter.ToUInt16(data[12..]);
        for (var index = 0; index < count && DiskHeader + ((index + 1) * DiskSensor) <= data.Length; index++)
        {
            double value = BitConverter.ToInt16(data[(DiskHeader + (index * DiskSensor) + 2)..]);
            if (Temperature.IsPossible(value))
            {
                values.Add(value);
            }
            else if (index == 0)
            {
                return null;
            }
        }

        return values.Count == 0 ? null : new(name, values[0], ToLimit(BitConverter.ToInt16(data[10..])), values[1..], TemperatureKind.Disk);
    }

    /// <summary>Respuesta de la gráfica, en décimas de grado.</summary>
    /// <param name="limits">Vacío si no los dice.</param>
    public static Temperature? ReadGpu(string name, ReadOnlySpan<byte> data, ReadOnlySpan<byte> limits)
    {
        if (data.Length < GpuSize)
        {
            return null;
        }

        var value = BitConverter.ToUInt32(data[56..]) / 10.0;
        return Temperature.IsPossible(value) ? new(name, value, limits.Length < GpuLimitsSize ? null : ToLimit(BitConverter.ToUInt32(limits[32..]) / 10.0), Kind: TemperatureKind.Gpu) : null;
    }

    private static double? ToLimit(double value) => value > 0 && Temperature.IsPossible(value) ? value : null;
}
