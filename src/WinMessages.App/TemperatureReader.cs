using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinMessages.Core;

namespace WinMessages.App;

public interface ITemperatureReader
{
    TemperatureSample Read();
}

/// <summary>
/// Pregunta la temperatura a las gráficas y a los discos, aprobado por el usuario. Es el único archivo que habla con ellos: solo hace
/// esas preguntas, sin permiso para leer ni escribir el contenido de los discos.
/// </summary>
public sealed class TemperatureReader : ITemperatureReader
{
    private const int NamesQuestion = 8;
    private const int PerformanceQuestion = 62;
    private const int LimitsQuestion = 63;
    private const int NamesSize = 4 * MaxName * sizeof(char);
    private const int MaxName = 260;
    private const int MaxAdapters = 64;

    private const uint AskProperty = 0x2D1400;
    private const int DeviceTemperature = 52;
    private const uint NoAccess = 0;
    private const uint ShareAll = 3;
    private const uint OpenExisting = 3;

    public TemperatureSample Read() => new(DateTime.UtcNow, Temperature.Clean([.. ReadGpus(), .. ReadDisks()]));

    private static List<Temperature> ReadGpus()
    {
        var items = new List<Temperature>();
        var adapters = new Adapter[MaxAdapters];
        var pinned = GCHandle.Alloc(adapters, GCHandleType.Pinned);
        try
        {
            var list = new AdapterList { Count = MaxAdapters, Adapters = pinned.AddrOfPinnedObject() };
            if (D3DKMTEnumAdapters2(ref list) != 0)
            {
                return items;
            }

            foreach (var adapter in adapters.Take((int)Math.Min(list.Count, MaxAdapters)))
            {
                var handle = adapter.Handle;
                try
                {
                    // El dibujado por software también sale como gráfica, pero no contesta.
                    if (Ask(handle, PerformanceQuestion, TemperatureParser.GpuSize) is { } data
                        && TemperatureParser.ReadGpu(ReadName(handle), data, Ask(handle, LimitsQuestion, TemperatureParser.GpuLimitsSize)) is { } item)
                    {
                        items.Add(item);
                    }
                }
                finally
                {
                    _ = D3DKMTCloseAdapter(ref handle);
                }
            }
        }
        finally
        {
            pinned.Free();
        }

        return items;
    }

    private static string ReadName(uint adapter)
    {
        var text = MemoryMarshal.Cast<byte, char>(Ask(adapter, NamesQuestion, NamesSize) ?? [])[..];
        text = text.Length > MaxName ? text[..MaxName] : text;
        var end = text.IndexOf('\0');
        return end == 0 || text.IsEmpty ? Tr("Gráfica") : new string(end < 0 ? text : text[..end]);
    }

    private static byte[]? Ask(uint adapter, int question, int size)
    {
        var data = new byte[size];
        var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var query = new AdapterQuery { Adapter = adapter, Question = question, Data = pinned.AddrOfPinnedObject(), Size = (uint)size };
            return D3DKMTQueryAdapterInfo(ref query) == 0 ? data : null;
        }
        finally
        {
            pinned.Free();
        }
    }

    private static List<Temperature> ReadDisks()
    {
        List<(uint Index, string Model)> disks;
        try
        {
            disks = WmiReader.Query(@"root\cimv2", "SELECT Index, Model FROM Win32_DiskDrive", get => (Convert.ToUInt32(get("Index")), get("Model") as string ?? Tr("Disco")));
        }
        catch (Exception)
        {
            // La gráfica se puede ver igual.
            return [];
        }

        return [.. disks.OrderBy(disk => disk.Index).Select(disk => ReadDisk(disk.Index, disk.Model)).OfType<Temperature>()];
    }

    private static Temperature? ReadDisk(uint index, string name)
    {
        using var disk = CreateFileW($@"\\.\PhysicalDrive{index}", NoAccess, ShareAll, 0, OpenExisting, 0, 0);
        var question = new byte[12];
        BitConverter.TryWriteBytes(question, DeviceTemperature);
        var data = new byte[1024];
        return !disk.IsInvalid && DeviceIoControl(disk, AskProperty, question, question.Length, data, data.Length, out var length, 0)
            ? TemperatureParser.ReadDisk(name, data.AsSpan(0, Math.Clamp(length, 0, data.Length)))
            : null;
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTEnumAdapters2(ref AdapterList list);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTCloseAdapter(ref uint adapter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool DeviceIoControl(SafeFileHandle disk, uint code, byte[] question, int questionSize, byte[] data, int dataSize, out int length, nint overlapped);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterList
    {
        public uint Count;
        public nint Adapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Adapter
    {
        public uint Handle;
        public uint IdLow;
        public int IdHigh;
        public uint Sources;
        public int Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterQuery
    {
        public uint Adapter;
        public int Question;
        public nint Data;
        public uint Size;
    }
}
