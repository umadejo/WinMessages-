using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// La copia auxiliar que mira quién ocupa la caché, aprobada por el usuario. Se ejecuta como administrador y sin ventana, lee una vez y termina.
/// Pregunta a qué corresponde cada página de la RAM y escucha un momento los nombres de los archivos abiertos.
/// No vacía la caché, no lee el contenido de la memoria ni guarda nada.
/// </summary>
public static class CacheTrace
{
    private const int ConnectTimeout = 10_000;

    // Preguntas de NtQuerySystemInformation.
    private const int SuperfetchQuestion = 79;
    private const int MemoryListQuestion = 80;

    // Preguntas de Superfetch. Hay otras, que cambian cosas y no se usan.
    private const int PagesQuestion = 6;
    private const int RangesQuestion = 17;
    private const int SuperfetchVersion = 45;
    private const int SuperfetchMagic = 0x6B756843;
    private const int ProfilePrivilege = 13;

    private const int PagesHeader = 192;
    private const int PagesAtOnce = 65_536;
    private const long MaxPages = 1L << 32;

    public static int Run(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return CacheResult.NotElevated;
        }

        if (!Environment.Is64BitProcess)
        {
            return CacheResult.Not64Bit;
        }

        if (CacheCommand.Parse(arguments) is not { } name)
        {
            return CacheResult.BadArguments;
        }

        try
        {
            // Identification: quien esté al otro lado no puede usar los permisos de esta copia.
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectTimeout);
            if (ReadPages() is not { } tally)
            {
                return CacheResult.NotAvailable;
            }

            var processes = new PagingReader().Read()?.ToDictionary(process => process.Id, process => process.Name);
            if (processes is null || !tally.IsPlausible(ReadExpected(), processes.ContainsKey))
            {
                return CacheResult.NotAvailable;
            }

            var items = tally.ToItems(id => processes.GetValueOrDefault(id, $"Proceso {id}"), OpenFileNames.Read(tally.HasFile));
            using var writer = new StreamWriter(pipe);
            foreach (var item in items)
            {
                writer.WriteLine(item);
            }

            return CacheResult.Done;
        }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return CacheResult.NoWindow;
        }
    }

    private static CacheTally? ReadPages()
    {
        // Solo activa en esta copia un permiso que ya tiene por ser de administrador.
        if (RtlAdjustPrivilege(ProfilePrivilege, true, false, out _) != 0)
        {
            return null;
        }

        var tally = new CacheTally();
        var buffer = GC.AllocateArray<byte>(PagesHeader + (PagesAtOnce * CacheTally.EntrySize), pinned: true);
        var ranges = ReadRanges();
        foreach (var (start, count) in ranges)
        {
            for (var page = start; page < start + count; page += PagesAtOnce)
            {
                var size = (int)Math.Min(PagesAtOnce, start + count - page);
                var data = buffer.AsSpan(0, PagesHeader + (size * CacheTally.EntrySize));
                data.Fill(0);
                BitConverter.TryWriteBytes(data, 1); // Versión.
                BitConverter.TryWriteBytes(data[4..], 1);
                BitConverter.TryWriteBytes(data[8..], (long)size);
                var entries = data[PagesHeader..];
                for (var index = 0; index < size; index++)
                {
                    BitConverter.TryWriteBytes(entries[((index * CacheTally.EntrySize) + 8)..], page + index);
                }

                if (AskSuperfetch(PagesQuestion, buffer, data.Length) != 0)
                {
                    return null;
                }

                tally.Add(entries);
            }
        }

        return ranges.Count == 0 ? null : tally;
    }

    /// <summary>Zonas de la RAM: primera página y cuántas.</summary>
    private static List<(long Start, long Count)> ReadRanges()
    {
        const int Header = 16;
        const int Size = 16;
        var data = GC.AllocateArray<byte>(65_536, pinned: true);
        BitConverter.TryWriteBytes(data, 2); // Versión.
        if (AskSuperfetch(RangesQuestion, data, data.Length) != 0)
        {
            return [];
        }

        var count = BitConverter.ToInt32(data, 8);
        if (count < 0 || count > (data.Length - Header) / Size)
        {
            return [];
        }

        var ranges = Enumerable.Range(0, count).Select(index => (BitConverter.ToInt64(data, Header + (index * Size)), BitConverter.ToInt64(data, Header + (index * Size) + 8))).ToList();
        return ranges.TrueForAll(range => range.Item1 is >= 0 and < MaxPages && range.Item2 is >= 0 and < MaxPages) ? ranges : [];
    }

    /// <summary>Bytes en espera según el contador de Windows, para contrastar.</summary>
    private static long ReadExpected()
    {
        // SYSTEM_MEMORY_LIST_INFORMATION: las páginas en espera, por prioridad, en las posiciones 5 a 12.
        var data = GC.AllocateArray<byte>(176, pinned: true);
        return NtQuerySystemInformation(MemoryListQuestion, AddressOf(data), data.Length, out _) != 0 ? 0
            : Enumerable.Range(5, 8).Sum(index => BitConverter.ToInt64(data, index * 8)) * 4096;
    }

    private static int AskSuperfetch(int question, byte[] data, int size)
    {
        // SUPERFETCH_INFORMATION. Solo se usa en 64 bits.
        var request = GC.AllocateArray<byte>(32, pinned: true);
        BitConverter.TryWriteBytes(request, SuperfetchVersion);
        BitConverter.TryWriteBytes(request.AsSpan(4), SuperfetchMagic);
        BitConverter.TryWriteBytes(request.AsSpan(8), question);
        BitConverter.TryWriteBytes(request.AsSpan(16), (long)AddressOf(data));
        BitConverter.TryWriteBytes(request.AsSpan(24), size);
        return NtQuerySystemInformation(SuperfetchQuestion, AddressOf(request), request.Length, out _);
    }

    private static nint AddressOf(byte[] pinned) => Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQuerySystemInformation(int kind, nint data, int size, out int needed);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int RtlAdjustPrivilege(int privilege, bool enable, bool onlyThread, out bool wasEnabled);
}
