namespace WinMessages.Core;

public readonly record struct SeriesPoint(DateTime Time, double Value);

/// <summary>Prepara las líneas de la gráfica de recursos.</summary>
public static class ResourceSeries
{
    /// <summary>
    /// Tramos sin interrupción. Se corta donde falta el dato: con el equipo apagado, o cuando el programa no estaba entre los que más
    /// consumían y no se sabe cuánto usaba. Unir esos puntos inventaría un consumo.
    /// </summary>
    /// <param name="step">Junta en su media las muestras de cada intervalo, para que se distinga la línea en un periodo largo.</param>
    public static IReadOnlyList<IReadOnlyList<SeriesPoint>> Create(IReadOnlyList<ResourceSample> samples, Func<ResourceSample, double?> getValue, TimeSpan step = default) =>
        Split(samples.Select(sample => (sample.Time, getValue(sample))), ResourceSample.MaxGap, step);

    /// <param name="maxGap">Más separadas, dos lecturas no se unen.</param>
    public static IReadOnlyList<IReadOnlyList<SeriesPoint>> Create(IReadOnlyList<SeriesPoint> points, TimeSpan maxGap, TimeSpan step) =>
        Split(points.Select(point => (point.Time, (double?)point.Value)), maxGap, step);

    private static List<IReadOnlyList<SeriesPoint>> Split(IEnumerable<(DateTime Time, double? Value)> samples, TimeSpan maxGap, TimeSpan step)
    {
        var parts = new List<IReadOnlyList<SeriesPoint>>();
        var part = new List<SeriesPoint>();
        var previous = DateTime.MinValue;
        foreach (var (time, value) in samples)
        {
            if (part.Count > 0 && (value is null || time - previous > maxGap))
            {
                parts.Add(Reduce(part, step));
                part = [];
            }

            if (value is { } number)
            {
                part.Add(new(time, number));
                previous = time;
            }
        }

        if (part.Count > 0)
        {
            parts.Add(Reduce(part, step));
        }

        return parts;
    }

    public static ProcessUse? Find(ResourceSample sample, string? program) =>
        program is null ? null : sample.Processes.FirstOrDefault(use => use.Name.Equals(program, StringComparison.OrdinalIgnoreCase));

    /// <summary>Posición de la muestra más cercana, o -1 si no hay ninguna.</summary>
    public static int FindNearest(IReadOnlyList<ResourceSample> samples, DateTime time) => FindNearest(samples, sample => sample.Time, time);

    public static int FindNearest(IReadOnlyList<SeriesPoint> points, DateTime time) => FindNearest(points, point => point.Time, time);

    public static int FindNearest<T>(IReadOnlyList<T> samples, Func<T, DateTime> getTime, DateTime time)
    {
        var (low, high) = (0, samples.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = getTime(samples[middle]) < time ? (middle + 1, high) : (low, middle);
        }

        return samples.Count == 0 ? -1
            : low == samples.Count ? low - 1
            : low > 0 && time - getTime(samples[low - 1]) < getTime(samples[low]) - time ? low - 1
            : low;
    }

    private static List<SeriesPoint> Reduce(List<SeriesPoint> points, TimeSpan step) => step <= TimeSpan.Zero ? points :
    [
        .. points.GroupBy(point => point.Time.Ticks / step.Ticks).Select(group => new SeriesPoint(
            new DateTime((long)group.Average(point => (double)(point.Time.Ticks - points[0].Time.Ticks)) + points[0].Time.Ticks, DateTimeKind.Utc),
            group.Average(point => point.Value))),
    ];
}
