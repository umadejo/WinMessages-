using System.Globalization;

namespace WinMessages.Core;

/// <summary>Un componente en la tabla de temperaturas.</summary>
/// <param name="Current"><c>null</c> si ahora no contesta y solo está en el historial.</param>
public sealed record TemperatureRow(string Name, double? Current, double Average, double Max, double Min, double? Limit, IReadOnlyList<double> Others, TemperatureKind Kind = TemperatureKind.Unknown)
{
    // Desde aquí conviene mirarlo, aunque el límite no se haya alcanzado.
    private const double Margin = 10;

    public string KindText => Kind switch
    {
        TemperatureKind.Gpu => Tr("Tarjeta gráfica"),
        TemperatureKind.Disk => Tr("Disco"),
        _ => "",
    };

    public string CurrentText => Current is { } value ? TemperatureReport.Degrees(value) : Tr("Sin lectura");

    public string AverageText => TemperatureReport.Degrees(Average);

    public string MaxText => TemperatureReport.Degrees(Max);

    public string MinText => TemperatureReport.Degrees(Min);

    public string LimitText => Limit is { } value ? TemperatureReport.Degrees(value) : Tr("No lo dice");

    public string OthersText => string.Join(", ", Others.Select(TemperatureReport.Degrees));

    public bool IsWarning => Limit is { } limit && (Current >= limit - Margin || Max >= limit);

    public string StatusText => Limit is not { } limit ? ""
        : Current >= limit ? Tr("Ha llegado a su límite")
        : Current >= limit - Margin ? Tr("Cerca de su límite")
        : Max >= limit ? Tr("Llegó a su límite en este periodo")
        : Current is null ? ""
        : Tr("Por debajo de su límite");
}

/// <summary>Cálculos y textos de la pestaña Temperaturas.</summary>
public static class TemperatureReport
{
    public static string Missing =>
        Tr("Faltan el procesador, la memoria y la placa base: Windows no da su temperatura real sin instalar un controlador, y este programa no instala ninguno.");

    // Lo que separa dos anotaciones del historial.
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    public static string Degrees(double value) => value.ToString("0.#", Languages.Current.Culture) + " °C";

    /// <param name="samples">Por orden de fecha. Pueden mezclar anotaciones cada 5 minutos y lecturas cada 5 segundos.</param>
    /// <param name="now">La última lectura.</param>
    public static IReadOnlyList<TemperatureRow> Create(IReadOnlyList<TemperatureSample> samples, TemperatureSample now)
    {
        var values = samples.SelectMany(sample => sample.Items.Select(item => (sample.Time, item.Name, item.Value)))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, StringComparer.OrdinalIgnoreCase);

        // Primero los que contestan, en el orden en que los da Windows.
        List<TemperatureRow> rows = [.. now.Items.Select(item =>
            Build(item.Name, item, values.TryGetValue(item.Name, out var group) ? [.. group.Select(value => (value.Time, value.Value))] : [(now.Time, item.Value)]))];
        var present = now.Items.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        rows.AddRange(values.Where(pair => !present.Contains(pair.Key)).OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => Build(pair.Key, null, [.. pair.Value.Select(value => (value.Time, value.Value))])));
        return rows;
    }

    /// <summary>Valores de un componente, para la gráfica.</summary>
    public static IReadOnlyList<SeriesPoint> GetPoints(IReadOnlyList<TemperatureSample> samples, string? name) => name is null ? [] :
    [
        .. from sample in samples
           let item = sample.Items.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
           where item is not null
           select new SeriesPoint(sample.Time, item.Value),
    ];

    /// <summary>Escala de la gráfica: decenas enteras, con 20 grados como mínimo, para no exagerar los cambios pequeños.</summary>
    public static (double Min, double Max) GetScale(IReadOnlyList<SeriesPoint> points)
    {
        if (points.Count == 0)
        {
            return (0, 100);
        }

        var min = Math.Floor(points.Min(point => point.Value) / 10) * 10;
        var max = Math.Ceiling(points.Max(point => point.Value) / 10) * 10;
        return (min, Math.Max(max, min + 20));
    }

    public static string ToText(string title, IEnumerable<TemperatureRow> rows) => string.Join(Environment.NewLine,
    [
        title,
        string.Join('\t', Tr("Tipo"), Tr("Componente"), Tr("Actual"), Tr("Media"), Tr("Máxima"), Tr("Mínima"), Tr("Límite"), Tr("Estado"), Tr("Otros sensores")),
        .. rows.Select(row => string.Join('\t', row.KindText, row.Name, row.CurrentText, row.AverageText, row.MaxText, row.MinText, row.LimitText, row.StatusText, row.OthersText)),
        Missing,
    ]);

    // La media se calcula por tramos: si no, un rato con la pestaña abierta, con 60 lecturas por tramo, pesaría más que un día entero.
    private static TemperatureRow Build(string name, Temperature? now, IReadOnlyList<(DateTime Time, double Value)> values) => new(
        name,
        now?.Value,
        values.GroupBy(value => value.Time.Ticks / Step.Ticks).Average(group => group.Average(value => value.Value)),
        values.Max(value => value.Value),
        values.Min(value => value.Value),
        now?.Limit,
        now?.Others ?? [],
        now?.Kind ?? TemperatureKind.Unknown);
}
