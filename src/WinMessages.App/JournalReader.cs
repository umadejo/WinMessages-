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

        var (available, free, pages) = WmiReader.Query(
            Scope, "SELECT AvailableBytes, FreeAndZeroPageListBytes, PagesInputPersec, PagesOutputPersec FROM Win32_PerfRawData_PerfOS_Memory",
            item => (Convert.ToInt64(item("AvailableBytes")), Convert.ToInt64(item("FreeAndZeroPageListBytes")),
                (Convert.ToUInt32(item("PagesInputPersec")), Convert.ToUInt32(item("PagesOutputPersec"))))).Single();
        var disk = DiskActivityReader.ReadDisks() ?? default;
        return new(
            time,
            new(coresTime, cores, new(memory.Total, available, Math.Min(free, available), memory.PageTotal, memory.PageUsed)),
            disk.Time, disk.Read, disk.Written,
            network.ReadTraffic(),
            programs,
            withTemperatures ? temperatures.Read().Items : null)
        {
            Pages = pages,
        };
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
}
