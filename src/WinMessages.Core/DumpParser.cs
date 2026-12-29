using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace WinMessages.Core;

public enum DumpKind
{
    /// <summary>De un programa que se cerró con un error.</summary>
    Program,

    /// <summary>De todo Windows: un pantallazo azul o un aviso de sus controladores.</summary>
    System,
}

/// <param name="Path">Ruta del programa o la biblioteca. En los volcados del sistema, solo el nombre.</param>
public sealed record DumpModule(string Path, ulong Start, uint Size, string Version)
{
    public string Name => Path[(Path.LastIndexOf('\\') + 1)..];

    public bool Contains(ulong address) => address >= Start && address - Start < Size;
}

/// <summary>Datos técnicos de un volcado. No lleva el contenido de la memoria.</summary>
/// <param name="Code">Código del pantallazo o del error del programa. <c>null</c> si se hizo sin que hubiera un error.</param>
public sealed record DumpInfo(DumpKind Kind, uint? Code)
{
    public DateTime? Time { get; init; }

    public string Windows { get; init; } = "";

    public string Architecture { get; init; } = "";

    public int Processors { get; init; }

    public TimeSpan? Uptime { get; init; }

    public int? ProcessId { get; init; }

    /// <summary>Instrucción que dio el error, en los programas.</summary>
    public ulong? FaultAddress { get; init; }

    public IReadOnlyList<ulong> Parameters { get; init; } = [];

    /// <summary>En los programas, el primero es el propio programa.</summary>
    public IReadOnlyList<DumpModule> Modules { get; init; } = [];

    /// <summary>Módulos cuyas direcciones están en la pila del fallo, de lo más reciente a lo más antiguo. Puede haber restos de llamadas ya terminadas.</summary>
    public IReadOnlyList<DumpModule> Stack { get; init; } = [];
}

/// <summary>Lee los volcados de memoria de Windows sin ninguna herramienta externa. Un volcado puede estar dañado o manipulado: todo se comprueba antes de usarlo.</summary>
/// <remarks>
/// Los de programas (MDMP) siguen el formato que documenta Microsoft en minidumpapiset.h. La cabecera de los del sistema (PAGEDU64)
/// no tiene página oficial: se comprobó con un volcado real, comparándolo con el depurador de Microsoft.
/// </remarks>
public static class DumpParser
{
    private const int MaxModules = 5000;
    private const int MaxRanges = 200_000;
    private const int MaxStack = 256 * 1024;
    private const int MaxName = 1024;
    private const int MaxStackModules = 30;

    /// <exception cref="InvalidDataException">No es un volcado que el programa entienda. El mensaje es para el usuario.</exception>
    public static DumpInfo Parse(Stream stream)
    {
        var data = new Source(stream);
        var start = data.Read(0, 8) ?? throw new InvalidDataException(Tr("El fichero está vacío o cortado."));
        return Encoding.ASCII.GetString(start) switch
        {
            ['M', 'D', 'M', 'P', ..] => ParseProgram(data),
            "PAGEDU64" => ParseSystem(data),
            "PAGEDUMP" => throw new InvalidDataException(Tr("Es un volcado de un Windows de 32 bits, que este programa no lee.")),
            _ => throw new InvalidDataException(Tr("No es un volcado de memoria de Windows, o está dañado.")),
        };
    }

    private static DumpInfo ParseProgram(Source data)
    {
        var header = data.Need(0, 32);
        var count = Math.Min(U32(header, 8), 1000);
        var streams = new Dictionary<uint, (long Offset, int Size)>();
        var folder = data.Need(U32(header, 12), (int)count * 12);
        for (var index = 0; index < count; index++)
        {
            streams.TryAdd(U32(folder, index * 12), (U32(folder, (index * 12) + 8), (int)Math.Min(U32(folder, (index * 12) + 4), int.MaxValue)));
        }

        var modules = streams.TryGetValue(4, out var place) ? ReadProgramModules(data, place.Offset) : [];
        var system = streams.TryGetValue(7, out place) ? data.Read(place.Offset, 24) : null;
        var architecture = system is null ? -1 : BinaryPrimitives.ReadUInt16LittleEndian(system);
        var misc = streams.TryGetValue(15, out place) ? data.Read(place.Offset, 12) : null;
        var error = streams.TryGetValue(6, out place) ? data.Read(place.Offset, 168) : null;
        var info = new DumpInfo(DumpKind.Program, error is null || U32(error, 8) == 0 ? null : U32(error, 8))
        {
            Time = U32(header, 20) is > 0 and var seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime : null,
            Windows = system is null ? "" : string.Create(CultureInfo.InvariantCulture, $"{U32(system, 8)}.{U32(system, 12)}.{U32(system, 16)}"),
            Architecture = architecture switch { 0 => Tr("x86 (32 bits)"), 5 => Tr("ARM (32 bits)"), 9 => "x64", 12 => "ARM64", _ => "" },
            Processors = system?[6] ?? 0,
            ProcessId = misc is not null && (U32(misc, 4) & 1) != 0 ? (int)U32(misc, 8) : null,
            Modules = modules,
        };
        if (error is null || info.Code is null)
        {
            return info;
        }

        var parameters = new ulong[Math.Min(U32(error, 32), 15)];
        for (var index = 0; index < parameters.Length; index++)
        {
            parameters[index] = U64(error, 40 + (index * 8));
        }

        var address = U64(error, 24);
        return info with
        {
            FaultAddress = address,
            Parameters = parameters,
            Stack = FindStackModules(modules, address, ReadProgramStack(data, streams, U32(error, 0), U32(error, 164), architecture), architecture is 0 or 5 ? 4 : 8),
        };
    }

    private static List<DumpModule> ReadProgramModules(Source data, long offset)
    {
        const int Size = 108;
        var modules = new List<DumpModule>();
        var count = Math.Min(U32(data.Need(offset, 4), 0), MaxModules);
        for (var index = 0; index < count && data.Read(offset + 4 + (index * Size), Size) is { } row; index++)
        {
            // La versión solo vale si está su firma.
            var version = U32(row, 24) == 0xFEEF04BD
                ? string.Create(CultureInfo.InvariantCulture, $"{U32(row, 32) >> 16}.{U32(row, 32) & 0xFFFF}.{U32(row, 36) >> 16}.{U32(row, 36) & 0xFFFF}")
                : "";
            modules.Add(new(ReadText(data, U32(row, 20), 1), U64(row, 0), U32(row, 8), version));
        }

        return modules;
    }

    private static byte[] ReadProgramStack(Source data, Dictionary<uint, (long Offset, int Size)> streams, uint thread, uint context, int architecture)
    {
        // Dónde guarda cada procesador la cima de la pila en su registro de estado.
        var (at, size) = architecture switch { 0 => (0xC4, 4), 9 => (0x98, 8), 12 => (0x100, 8), _ => (0, 0) };
        if (size == 0 || context == 0 || data.Read(context + at, size) is not { } pointer || !streams.TryGetValue(3, out var threads))
        {
            return [];
        }

        var top = size == 4 ? U32(pointer, 0) : U64(pointer, 0);
        var count = Math.Min(U32(data.Need(threads.Offset, 4), 0), 10_000);
        for (var index = 0; index < count && data.Read(threads.Offset + 4 + (index * 48), 48) is { } row; index++)
        {
            if (U32(row, 0) != thread)
            {
                continue;
            }

            var (start, length, offset) = (U64(row, 24), U32(row, 32), (long)U32(row, 36));
            if (offset != 0)
            {
                return top >= start && top - start < length ? data.Read(offset + (long)(top - start), (int)Math.Min(length - (top - start), MaxStack)) ?? [] : [];
            }
        }

        return ReadFullMemory(data, streams, top);
    }

    // Los volcados completos guardan la memoria seguida al final del fichero.
    private static byte[] ReadFullMemory(Source data, Dictionary<uint, (long Offset, int Size)> streams, ulong address)
    {
        if (!streams.TryGetValue(9, out var place) || data.Read(place.Offset, 16) is not { } header)
        {
            return [];
        }

        var count = (int)Math.Min(U64(header, 0), MaxRanges);
        var offset = U64(header, 8);
        if (data.Read(place.Offset + 16, count * 16) is not { } ranges)
        {
            return [];
        }

        for (var index = 0; index < count; index++)
        {
            var (start, size) = (U64(ranges, index * 16), U64(ranges, (index * 16) + 8));
            if (address >= start && address - start < size)
            {
                var from = offset + (address - start);
                return from <= long.MaxValue ? data.Read((long)from, (int)Math.Min(size - (address - start), MaxStack)) ?? [] : [];
            }

            offset += size;
        }

        return [];
    }

    private static DumpInfo ParseSystem(Source data)
    {
        const int Header = 0x2000;
        const int SmallDump = 4;
        var header = data.Read(0, Header) ?? throw new InvalidDataException(Tr("El volcado está cortado."));
        var info = new DumpInfo(DumpKind.System, U32(header, 0x38))
        {
            Time = ReadTime(U64(header, 0xFA8)),
            Windows = Tr($"compilación {U32(header, 0xC)}"),
            Architecture = U32(header, 0x30) switch { 0x8664 => "x64", 0xAA64 => "ARM64", _ => "" },
            Processors = (int)Math.Min(U32(header, 0x34), 4096),
            Uptime = U64(header, 0x1030) is > 0 and < 3_153_600_000_000_000 and var ticks ? TimeSpan.FromTicks((long)ticks) : null,
            Parameters = [U64(header, 0x40), U64(header, 0x48), U64(header, 0x50), U64(header, 0x58)],
        };

        // Solo los volcados pequeños llevan a continuación la lista de controladores y la pila.
        if (U32(header, 0xF98) != SmallDump || data.Read(Header, 0x50) is not { } small)
        {
            return info;
        }

        var modules = ReadDrivers(data, U32(small, 0x30), U32(small, 0x34));
        var stack = data.Read(U32(small, 0x28), (int)Math.Min(U32(small, 0x2C), MaxStack)) ?? [];
        return info with { Modules = modules, Stack = FindStackModules(modules, null, stack, 8) };
    }

    private static List<DumpModule> ReadDrivers(Source data, long offset, uint count)
    {
        const int Size = 0x90;
        var modules = new List<DumpModule>();
        for (var index = 0; index < Math.Min(count, MaxModules) && data.Read(offset + (index * Size), Size) is { } row; index++)
        {
            var name = ReadText(data, U32(row, 0), 2);
            if (name.Length > 0)
            {
                modules.Add(new(name, U64(row, 0x38), U32(row, 0x48), ""));
            }
        }

        return modules;
    }

    private static List<DumpModule> FindStackModules(List<DumpModule> modules, ulong? fault, byte[] stack, int size)
    {
        var found = new List<DumpModule>();
        var sorted = modules.Where(module => module.Size > 0).OrderBy(module => module.Start).ToList();
        if (fault is { } address)
        {
            Add(address);
        }

        for (var index = 0; index + size <= stack.Length && found.Count < MaxStackModules; index += size)
        {
            Add(size == 4 ? U32(stack, index) : U64(stack, index));
        }

        return found;

        void Add(ulong value)
        {
            var (low, high) = (0, sorted.Count - 1);
            while (low <= high)
            {
                var middle = (low + high) / 2;
                if (sorted[middle].Contains(value))
                {
                    if (!found.Contains(sorted[middle]))
                    {
                        found.Add(sorted[middle]);
                    }

                    return;
                }

                (low, high) = value < sorted[middle].Start ? (low, middle - 1) : (middle + 1, high);
            }
        }
    }

    /// <param name="unit">Bytes que cuenta cada unidad de la longitud que va delante del texto.</param>
    private static string ReadText(Source data, uint offset, int unit)
    {
        if (offset == 0 || data.Read(offset, 4) is not { } length)
        {
            return "";
        }

        var size = (int)Math.Min((ulong)U32(length, 0) * (ulong)unit, MaxName * 2) & ~1;
        return data.Read(offset + 4L, size) is { } text ? LineFormatter.ToSingleLine(Encoding.Unicode.GetString(text)) : "";
    }

    private static DateTime? ReadTime(ulong value) =>
        value is > 0 and < 2_650_467_743_999_999_999 ? DateTime.FromFileTime((long)value) : null;

    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    private static ulong U64(byte[] data, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset));

    /// <summary>Lee trozos del fichero sin salirse nunca de él.</summary>
    private sealed class Source(Stream stream)
    {
        private readonly long length = stream.Length;

        public byte[]? Read(long offset, int count)
        {
            if (offset < 0 || count < 0 || offset > length || count > length - offset)
            {
                return null;
            }

            var data = new byte[count];
            stream.Position = offset;
            return stream.ReadAtLeast(data, count, throwOnEndOfStream: false) == count ? data : null;
        }

        public byte[] Need(long offset, int count) => Read(offset, count) ?? throw new InvalidDataException(Tr("El volcado está cortado o dañado."));
    }
}
