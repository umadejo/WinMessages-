using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee cuánto procesador y memoria usa cada programa.</summary>
public interface IResourceReader
{
    ProcessReading Read();
}

/// <summary>Solo pregunta a Windows, sin permisos. No abre ni cierra ningún proceso.</summary>
public sealed class ResourceReader : IResourceReader
{
    private const string Scope = @"root\cimv2";

    public ProcessReading Read()
    {
        var (free, total) = WmiReader.Query(
            Scope,
            "SELECT FreePhysicalMemory, TotalVisibleMemorySize FROM Win32_OperatingSystem",
            item => (Free: Convert.ToInt64(item("FreePhysicalMemory")) * 1024, Total: Convert.ToInt64(item("TotalVisibleMemorySize")) * 1024)).Single();
        var rows = WmiReader.Query(
            Scope,
            "SELECT IDProcess, Name, PercentProcessorTime, WorkingSetPrivate, ElapsedTime, Timestamp_Sys100NS FROM Win32_PerfRawData_PerfProc_Process",
            item => (
                Time: Convert.ToInt64(item("Timestamp_Sys100NS")),
                Counter: new ProcessCounter(
                    Convert.ToInt32(item("IDProcess")),
                    Convert.ToInt64(item("ElapsedTime")),
                    RemoveNumber(item("Name") as string ?? ""),
                    Convert.ToInt64(item("PercentProcessorTime")),
                    Convert.ToInt64(item("WorkingSetPrivate")))));

        // El 0 es el tiempo libre; «_Total» también lleva ese número.
        var idle = rows.First(row => row.Counter is { Id: 0, Name: "Idle" });
        return new(
            DateTime.FromFileTimeUtc(idle.Time), Environment.ProcessorCount, total - free, total, idle.Counter.Cpu,
            [.. rows.Select(row => row.Counter).Where(counter => counter.Id != 0)]);
    }

    // Windows numera los repetidos: «chrome#3».
    private static string RemoveNumber(string name) =>
        name.LastIndexOf('#') is > 0 and var index && index < name.Length - 1 && name.AsSpan(index + 1).ContainsAnyExceptInRange('0', '9') is false ? name[..index] : name;
}
