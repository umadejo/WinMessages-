using System.Globalization;

namespace WinMessages.Core;

/// <summary>Contadores de un núcleo lógico, tal como los da Windows: tiempo acumulado, en unidades de 100 ns.</summary>
/// <param name="Group">Windows reparte los núcleos en grupos de 64 como máximo.</param>
public sealed record CoreCounter(int Group, int Number, long User, long System);

/// <summary>Bytes de memoria y de archivo de paginación.</summary>
/// <param name="Available">Lo que un programa puede pedir: lo libre y la caché.</param>
/// <param name="PageTotal">0 si el equipo no tiene archivo de paginación.</param>
public sealed record MemoryLoad(long Total, long Available, long Free, long PageTotal, long PageUsed)
{
    public long Used => Math.Max(0, Total - Available);

    /// <summary>Datos que Windows guarda por si hacen falta otra vez, y que suelta en cuanto se necesita sitio.</summary>
    public long Cache => Math.Max(0, Available - Free);
}

/// <param name="Time">En UTC, en el formato de fecha de los archivos de Windows: unidades de 100 ns.</param>
/// <param name="Paging"><c>null</c> si Windows no lo da.</param>
public sealed record LoadReading(long Time, IReadOnlyList<CoreCounter> Cores, MemoryLoad Memory, IReadOnlyList<PagingCounter>? Paging = null);

/// <summary>Uso de un núcleo, en tanto por ciento.</summary>
/// <param name="System">Lo que gasta Windows, incluidos los controladores.</param>
/// <param name="Peak">El máximo visto desde que se empezó a mirar.</param>
public sealed record CoreLoad(string Label, double User, double System, double Peak)
{
    public double Total => User + System;
}

/// <summary>Barra de la gráfica. Las partes van de 0 a 1.</summary>
public sealed record LoadBar(string Label, string Text, double First, double Second, double? Peak);

/// <summary>Compara cada lectura con la anterior y recuerda los máximos.</summary>
public sealed class LoadTracker
{
    /// <summary>Con más separación, la media de un rato entero pasaría por el uso de ahora.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(15);

    internal static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(200);

    private Dictionary<string, double> peaks = [];
    private (long Used, long PageUsed) memoryPeak;
    private LoadReading? previous;

    /// <summary>Bytes: el máximo de memoria en uso y el de paginación.</summary>
    public (long Used, long PageUsed) MemoryPeak => memoryPeak;

    /// <summary>La media va aparte: la última.</summary>
    /// <returns>Vacío si todavía no hay con qué comparar.</returns>
    public IReadOnlyList<CoreLoad> Add(LoadReading next)
    {
        var before = previous;
        var gap = next.Time - (before?.Time ?? 0);
        if (before is not null && gap >= 0 && gap < MinGap.Ticks)
        {
            return [];
        }

        previous = next;
        memoryPeak = (Math.Max(memoryPeak.Used, next.Memory.Used), Math.Max(memoryPeak.PageUsed, next.Memory.PageUsed));
        if (before is null || gap < 0 || gap > MaxGap.Ticks || next.Cores.Count == 0)
        {
            return [];
        }

        var old = before.Cores.ToDictionary(core => (core.Group, core.Number));
        var loads = new List<CoreLoad>();
        foreach (var core in next.Cores.OrderBy(core => core.Group).ThenBy(core => core.Number))
        {
            var start = old.GetValueOrDefault((core.Group, core.Number), core);
            var system = Percent(core.System - start.System, gap);
            loads.Add(WithPeak($"{loads.Count + 1}", Math.Min(Percent(core.User - start.User, gap), 100 - system), system));
        }

        loads.Add(WithPeak(LoadReport.Average, loads.Average(load => load.User), loads.Average(load => load.System)));
        return loads;
    }

    public void ForgetPeaks()
    {
        peaks = [];
        memoryPeak = previous is null ? default : (previous.Memory.Used, previous.Memory.PageUsed);
    }

    private CoreLoad WithPeak(string label, double user, double system)
    {
        var peak = peaks[label] = Math.Max(peaks.GetValueOrDefault(label), user + system);
        return new(label, user, system, peak);
    }

    private static double Percent(long used, long time) => Math.Clamp(100d * used / time, 0, 100);
}

/// <summary>Textos y barras del uso en directo.</summary>
public static class LoadReport
{
    public static string Average => Tr("Media");

    public static LoadBar ToBar(CoreLoad load) =>
        new(load.Label, $"{Pad(load.User)} {Pad(load.System)}", load.User / 100, load.System / 100, load.Peak / 100);

    public static LoadBar ToAverageBar(CoreLoad load) =>
        ToBar(load) with { Text = Tr($"Usuario {load.User:0} % · Sistema {load.System:0} % · Máximo {load.Peak:0} %") };

    /// <summary>Una barra por dato. Las tres primeras son partes de la RAM; la paginación está en el disco y va sobre su propio total.</summary>
    public static IReadOnlyList<LoadBar> ToMemoryBars(MemoryLoad memory, (long Used, long PageUsed) peak) =>
    [
        ToMemoryBar(Tr("En uso"), memory.Used, memory.Total, peak.Used),
        ToMemoryBar(Tr("Caché"), memory.Cache, memory.Total, note: Tr(" · Se libera si hace falta")),
        ToMemoryBar(Tr("Libre"), memory.Free, memory.Total),
        memory.PageTotal <= 0
            ? new(Tr("Paginado en disco"), Tr("Este equipo no la usa"), 0, 0, null)
            : ToMemoryBar(Tr("Paginado en disco"), memory.PageUsed, memory.PageTotal, peak.PageUsed, Tr($" de {ResourceReport.Size(memory.PageTotal)}")),
    ];

    public static string DescribeMemory(MemoryLoad memory) => Tr($"{ResourceReport.Size(memory.Total)} en total");

    /// <summary>Para copiar.</summary>
    public static string ToText(IReadOnlyList<CoreLoad> loads, MemoryLoad memory, (long Used, long PageUsed) peak) => string.Join(Environment.NewLine,
    [
        Tr("Procesador\tUsuario\tSistema\tMáximo"),
        .. loads.Select(load => $"{load.Label}\t{load.User:0} %\t{load.System:0} %\t{load.Peak:0} %"),
        "",
        Tr($"Memoria RAM\t{DescribeMemory(memory)}"),
        .. ToMemoryBars(memory, peak).Select(bar => $"{bar.Label}\t{bar.Text}"),
    ]);

    private static LoadBar ToMemoryBar(string label, long part, long total, long? peak = null, string of = "", string note = "") => new(
        label,
        $"{ResourceReport.Size(part)}{of} · {100 * Share(part, total):0} %{(peak is { } most ? Tr($" · Máximo {ResourceReport.Size(most)}") : "")}{note}",
        Share(part, total), 0, peak is { } value ? Share(value, total) : null);

    // Con un espacio tan ancho como una cifra, para que las columnas queden alineadas.
    private static string Pad(double value) => value.ToString("0", CultureInfo.InvariantCulture).PadLeft(3, '\u2007');

    private static double Share(long part, long total) => total <= 0 ? 0 : Math.Clamp((double)part / total, 0, 1);
}
