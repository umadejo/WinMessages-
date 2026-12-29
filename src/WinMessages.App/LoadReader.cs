using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee cuánto trabaja cada núcleo y cómo está repartida la memoria.</summary>
public interface ILoadReader
{
    LoadReading Read();
}

/// <summary>Solo pregunta a Windows, sin permisos.</summary>
public sealed class LoadReader : ILoadReader
{
    private const string Scope = @"root\cimv2";

    private readonly PagingReader paging = new();

    /// <returns>El momento de los contadores y el tiempo que ha trabajado cada núcleo.</returns>
    internal static (long Time, IReadOnlyList<CoreCounter> Cores) ReadCores()
    {
        var cores = WmiReader.Query(
            Scope,
            "SELECT Name, PercentUserTime, PercentPrivilegedTime, Timestamp_Sys100NS FROM Win32_PerfRawData_Counters_ProcessorInformation",
            item => (
                Name: item("Name") as string ?? "",
                User: Convert.ToInt64(item("PercentUserTime")),
                System: Convert.ToInt64(item("PercentPrivilegedTime")),
                Time: Convert.ToInt64(item("Timestamp_Sys100NS"))));
        return (
            cores[0].Time,
            [.. cores.Select(core => (Id: ParseName(core.Name), core)).Where(item => item.Id is not null)
                .Select(item => new CoreCounter(item.Id!.Value.Group, item.Id.Value.Number, item.core.User, item.core.System))]);
    }

    /// <summary>Lo que Windows cuenta de toda la memoria.</summary>
    internal static (long Total, long Available, long PageTotal, long PageFree) ReadSystem() => WmiReader.Query(
            Scope,
            "SELECT TotalVisibleMemorySize, FreePhysicalMemory, SizeStoredInPagingFiles, FreeSpaceInPagingFiles FROM Win32_OperatingSystem",
            item => (ToBytes(item("TotalVisibleMemorySize")), ToBytes(item("FreePhysicalMemory")), ToBytes(item("SizeStoredInPagingFiles")), ToBytes(item("FreeSpaceInPagingFiles")))).Single();

    public LoadReading Read()
    {
        var (time, cores) = ReadCores();
        var (total, available, pageTotal, pageFree) = ReadSystem();
        var free = WmiReader.Query(Scope, "SELECT FreeAndZeroPageListBytes FROM Win32_PerfRawData_PerfOS_Memory", item => Convert.ToInt64(item("FreeAndZeroPageListBytes"))).Single();

        // Son dos preguntas, y entre una y otra lo libre puede crecer un poco.
        return new(
            time,
            cores,
            new(total, available, Math.Min(free, available), pageTotal, Math.Max(0, pageTotal - pageFree)),
            paging.Read());
    }

    // Windows los da en KB, y nada si no hay archivo de paginación.
    private static long ToBytes(object? kilobytes) => Convert.ToInt64(kilobytes) * 1024;

    // «0,12» es el núcleo 12 del grupo 0. «0,_Total» y «_Total» son sumas.
    private static (int Group, int Number)? ParseName(string name) =>
        name.Split(',') is [var first, var second] && int.TryParse(first, out var group) && int.TryParse(second, out var number) ? (group, number) : null;
}
