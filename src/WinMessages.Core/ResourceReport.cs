using System.Globalization;

namespace WinMessages.Core;

/// <summary>Programa en la lista de recursos.</summary>
/// <param name="MaxCpu"><c>null</c> cuando se ve un solo momento.</param>
/// <param name="CpuShare">De 0 a 1, para la barra: la más larga es la del que más usa.</param>
public sealed record ResourceRow(string Name, double Cpu, double Memory, double? MaxCpu, double? MaxMemory, int Count, double CpuShare, double MemoryShare)
{
    /// <summary>Lecturas del disco por no estar en la RAM. Solo al ver el consumo de ahora.</summary>
    public PagingTotal? Paging { get; init; }

    public string Label => ResourceReport.LabelOf(Name);

    public string CpuText => ResourceReport.Percent(Cpu);

    public string MemoryText => ResourceReport.Size(Memory);

    public string MaxCpuText => MaxCpu is { } value ? ResourceReport.Percent(value) : "";

    public string MaxMemoryText => MaxMemory is { } value ? ResourceReport.Size(value) : "";
}

/// <summary>Textos y cálculos de la pestaña Recursos.</summary>
public static class ResourceReport
{
    private const double Gigabyte = 1L << 30;
    private const double Megabyte = 1L << 20;

    /// <summary>Nombre de un programa, con una aclaración en los de Windows que no se explican solos.</summary>
    public static string LabelOf(string name) => name.Equals("svchost", StringComparison.OrdinalIgnoreCase) ? Tr("svchost (servicios de Windows)")
        : name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase) ? Tr("Memory Compression (memoria comprimida por Windows)")
        : name;

    public static string Percent(double value) =>
        value is > 0 and < 0.1 ? Tr("< 0,1 %") : value.ToString(value < 10 ? "0.0" : "0", Languages.Current.Culture) + " %";

    public static string Size(double bytes) => bytes >= Gigabyte
        ? (bytes / Gigabyte).ToString("0.0", Languages.Current.Culture) + " GB"
        : (bytes / Megabyte).ToString("0", CultureInfo.InvariantCulture) + " MB";

    /// <param name="time">En hora local.</param>
    public static string Time(DateTime time) => $"{Day(time)}, {time:HH:mm}";

    public static string Day(DateTime time) => time.ToString("ddd d", Languages.Current.Culture);

    public static string Describe(ResourceSample sample) =>
        Tr($"CPU {Percent(sample.Cpu)} · Memoria RAM {Size(sample.UsedMemory)} de {Size(sample.TotalMemory)}");

    /// <summary>Programas de una sola muestra.</summary>
    public static IReadOnlyList<ResourceRow> Create(ResourceSample sample) =>
        Build(sample.Processes.Select(use => (use.Name, use.Cpu, (double)use.Memory, (double?)null, (double?)null, use.Count)));

    /// <summary>
    /// Programas de un periodo. En cada muestra solo están los que más consumen: la CPU se reparte entre todas las muestras
    /// y la memoria, entre aquellas en las que sale el programa.
    /// </summary>
    public static IReadOnlyList<ResourceRow> Create(IReadOnlyList<ResourceSample> samples) =>
        Build(samples.SelectMany(sample => sample.Processes).GroupBy(use => use.Name, StringComparer.OrdinalIgnoreCase).Select(group => (
            group.Key,
            group.Sum(use => use.Cpu) / samples.Count,
            group.Average(use => (double)use.Memory),
            (double?)group.Max(use => use.Cpu),
            (double?)group.Max(use => use.Memory),
            group.Max(use => use.Count))));

    public static string ToText(string title, IEnumerable<ResourceRow> rows) =>
        string.Join(Environment.NewLine, [title, .. rows.Select(row => string.Join('\t', row.Label, row.CpuText, row.MemoryText, row.MaxCpuText, row.MaxMemoryText))]);

    internal static IReadOnlyList<ResourceRow> Build(IEnumerable<(string Name, double Cpu, double Memory, double? MaxCpu, double? MaxMemory, int Count)> items)
    {
        var list = items.OrderByDescending(item => item.Cpu).ThenByDescending(item => item.Memory).ToList();
        var (cpu, memory) = (list.Select(item => item.Cpu).DefaultIfEmpty().Max(), list.Select(item => item.Memory).DefaultIfEmpty().Max());
        return [.. list.Select(item => new ResourceRow(
            item.Name, item.Cpu, item.Memory, item.MaxCpu, item.MaxMemory, item.Count, cpu > 0 ? item.Cpu / cpu : 0, memory > 0 ? item.Memory / memory : 0))];
    }
}
