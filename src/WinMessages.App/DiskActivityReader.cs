using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee cuánto han escrito y leído el disco y cada programa.</summary>
public interface IDiskActivityReader
{
    DiskReading Read();
}

/// <summary>Solo pregunta a Windows, sin permisos. Los contadores de cada programa los aprobó el usuario.</summary>
public sealed class DiskActivityReader : IDiskActivityReader
{
    private readonly PagingReader programs = new();

    public DiskReading Read()
    {
        var found = programs.Read();
        var time = DateTime.UtcNow;
        var disk = ReadDisks();
        return new(time, disk is null ? null : (disk.Value.Read, disk.Value.Written), found);
    }

    /// <summary>Bytes de todos los discos, y el momento de los contadores en unidades de 100 ns.</summary>
    internal static (long Time, long Read, long Written)? ReadDisks()
    {
        var disks = WmiReader.Query(
            @"root\cimv2", "SELECT DiskReadBytesPersec, DiskWriteBytesPersec, Timestamp_Sys100NS FROM Win32_PerfRawData_PerfDisk_PhysicalDisk WHERE Name = '_Total'",
            item => (Time: ToLong(item("Timestamp_Sys100NS")), Read: ToLong(item("DiskReadBytesPersec")), Written: ToLong(item("DiskWriteBytesPersec"))));
        return disks.Count == 0 ? null : disks[0];
    }

    private static long ToLong(object? value) => unchecked((long)Convert.ToUInt64(value));
}
