namespace WinMessages.Core;

/// <summary>Contadores de un proceso, tal como los da Windows.</summary>
/// <param name="Start">Cuándo empezó, en el formato de fecha de los archivos de Windows (UTC): junto con el número lo identifica, porque Windows reutiliza los números.</param>
/// <param name="Cpu">Tiempo de procesador acumulado, en unidades de 100 ns.</param>
/// <param name="Memory">Bytes que solo usa él, como en el Administrador de tareas.</param>
public sealed record ProcessCounter(int Id, long Start, string Name, long Cpu, long Memory);

/// <param name="Idle">Tiempo acumulado sin hacer nada, sumando todos los núcleos.</param>
public sealed record ProcessReading(DateTime Time, int Cores, long UsedMemory, long TotalMemory, long Idle, IReadOnlyList<ProcessCounter> Processes);

/// <summary>Consumo de un programa, con todos sus procesos juntos.</summary>
/// <param name="Cpu">Tanto por ciento de todo el procesador.</param>
public sealed record ProcessUse(string Name, double Cpu, long Memory, int Count);

/// <summary>Consumo del equipo entre dos lecturas.</summary>
/// <param name="Time">En UTC.</param>
public sealed record ResourceSample(DateTime Time, double Cpu, long UsedMemory, long TotalMemory, IReadOnlyList<ProcessUse> Processes)
{
    /// <summary>Más separadas, las lecturas no sirven: el equipo ha estado apagado o suspendido.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(500);

    public static bool CanCompare(ProcessReading previous, ProcessReading next) =>
        next.Time - previous.Time >= MinGap && next.Time - previous.Time <= MaxGap && next.Cores == previous.Cores;

    /// <param name="top">Cuántos se guardan de los que más CPU usan y cuántos de los que más memoria. Sin él, todos.</param>
    public static ResourceSample Create(ProcessReading previous, ProcessReading next, int? top = null)
    {
        if (!CanCompare(previous, next))
        {
            throw new ArgumentException(Tr("Las lecturas no se pueden comparar."), nameof(previous));
        }

        var available = (double)(next.Time - previous.Time).Ticks * next.Cores;
        var before = new Dictionary<(int, long), long>();
        foreach (var process in previous.Processes)
        {
            before[(process.Id, process.Start)] = process.Cpu;
        }

        var limit = previous.Time.ToFileTimeUtc();
        long GetCpu(ProcessCounter process) =>
            before.TryGetValue((process.Id, process.Start), out var used) ? Math.Max(0, process.Cpu - used)
            : process.Start >= limit ? process.Cpu
            : 0;

        // Uno nuevo cuenta desde que empezó. Uno que ya existía y no estaba en la lectura anterior no se puede medir:
        // contar todo lo que lleva gastado desde que se abrió daría un pico falso.
        // Los que ya se han cerrado no están: solo se notan en el total.
        List<ProcessUse> uses =
        [
            .. next.Processes.GroupBy(process => process.Name, StringComparer.OrdinalIgnoreCase).Select(group => new ProcessUse(
                group.Key,
                ToPercent(group.Sum(GetCpu), available),
                group.Sum(process => process.Memory),
                group.Count())),
        ];
        if (top is { } count)
        {
            uses = [.. uses.OrderByDescending(use => use.Cpu).Take(count).Union(uses.OrderByDescending(use => use.Memory).Take(count))];
        }

        return new(next.Time, 100 - ToPercent(next.Idle - previous.Idle, available), next.UsedMemory, next.TotalMemory, uses);
    }

    private static double ToPercent(long used, double available) => Math.Clamp(100 * used / available, 0, 100);
}
