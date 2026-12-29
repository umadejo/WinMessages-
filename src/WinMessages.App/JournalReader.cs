using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee de una vez todo lo que se anota en el registro detallado.</summary>
public interface IJournalReader
{
    JournalHeader ReadHeader(TimeSpan interval);

    JournalReading Read(bool withTemperatures);
}

/// <summary>Solo pregunta a Windows, sin permisos. Usa las consultas más baratas, porque se repiten cada segundo durante todo el día.</summary>
public sealed class JournalReader : IJournalReader
{
    private const string Scope = @"root\cimv2";

    // Lo guardado en el archivo de paginación cambia despacio, y preguntarlo cuesta tanto como lo demás.
    private static readonly TimeSpan PageInterval = TimeSpan.FromSeconds(5);

    private readonly PagingReader processes = new();
    private readonly NetworkReader network = new();
    private readonly TemperatureReader temperatures = new();
    private bool? isReliable;
    private (long Total, long PageTotal, long PageUsed, DateTime Time) memory;

    public JournalHeader ReadHeader(TimeSpan interval)
    {
        ReadMemory(DateTime.UtcNow);
        return new(Environment.MachineName, Environment.ProcessorCount, memory.Total, memory.PageTotal, interval);
    }

    public JournalReading Read(bool withTemperatures)
    {
        var time = DateTime.UtcNow;
        var programs = ReadPrograms();
        var (coresTime, cores) = LoadReader.ReadCores();
        if (time - memory.Time >= PageInterval || time < memory.Time)
        {
            ReadMemory(time);
        }

        var (available, free) = WmiReader.Query(
            Scope, "SELECT AvailableBytes, FreeAndZeroPageListBytes FROM Win32_PerfRawData_PerfOS_Memory",
            item => (Convert.ToInt64(item("AvailableBytes")), Convert.ToInt64(item("FreeAndZeroPageListBytes")))).Single();
        var disk = WmiReader.Query(
            Scope, "SELECT DiskReadBytesPersec, DiskWriteBytesPersec, Timestamp_Sys100NS FROM Win32_PerfRawData_PerfDisk_PhysicalDisk WHERE Name = '_Total'",
            item => (Read: ToLong(item("DiskReadBytesPersec")), Written: ToLong(item("DiskWriteBytesPersec")), Time: ToLong(item("Timestamp_Sys100NS")))).FirstOrDefault();
        return new(
            time,
            new(coresTime, cores, new(memory.Total, available, Math.Min(free, available), memory.PageTotal, memory.PageUsed)),
            disk.Time, disk.Read, disk.Written,
            network.ReadTraffic(),
            programs,
            withTemperatures ? temperatures.Read().Items : null);
    }

    // Microsoft no garantiza la forma de esa lista: la primera vez se contrasta con lo que este programa sabe de sí mismo.
    private IReadOnlyList<PagingCounter>? ReadPrograms()
    {
        var before = Environment.CpuUsage.TotalTime;
        var programs = isReliable == false ? null : processes.Read();
        isReliable ??= programs?.FirstOrDefault(program => program.Id == Environment.ProcessId) is { } own
            && PagingParser.IsPlausibleUse(own, before, Environment.CpuUsage.TotalTime, Environment.WorkingSet);
        return isReliable == true ? programs : null;
    }

    private void ReadMemory(DateTime time)
    {
        var (total, _, pageTotal, pageFree) = LoadReader.ReadSystem();
        memory = (total, pageTotal, Math.Max(0, pageTotal - pageFree), time);
    }

    private static long ToLong(object? value) => unchecked((long)Convert.ToUInt64(value));
}
