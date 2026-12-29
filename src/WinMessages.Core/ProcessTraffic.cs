using System.Buffers.Binary;
using System.Globalization;

namespace WinMessages.Core;

/// <summary>Bytes de un proceso desde el envío anterior.</summary>
public readonly record struct ProcessBytes(int Id, long Received, long Sent);

/// <summary>Lo que la copia auxiliar cuenta a la ventana cada segundo. Solo números de proceso y bytes.</summary>
public sealed record TrafficFrame(int Milliseconds, IReadOnlyList<ProcessBytes> Processes)
{
    private const int MaxProcesses = 10_000;
    private const int MaxMilliseconds = 60_000;

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture, $"{Milliseconds}{string.Concat(Processes.Select(item => $" {item.Id}:{item.Received}:{item.Sent}"))}");

    /// <returns><c>null</c> si la línea no es exactamente lo que se espera.</returns>
    public static TrafficFrame? Parse(string line)
    {
        var parts = line.Split(' ');
        if (parts.Length > MaxProcesses || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var time) || time is 0 or > MaxMilliseconds)
        {
            return null;
        }

        var processes = new List<ProcessBytes>();
        foreach (var part in parts.Skip(1))
        {
            if (part.Split(':') is not [var id, var received, var sent]
                || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || !long.TryParse(received, NumberStyles.None, CultureInfo.InvariantCulture, out var down)
                || !long.TryParse(sent, NumberStyles.None, CultureInfo.InvariantCulture, out var up))
            {
                return null;
            }

            processes.Add(new(number, down, up));
        }

        return new(time, processes);
    }

    /// <summary>Junta los que han llegado seguidos, si la ventana estaba ocupada.</summary>
    public static TrafficFrame Merge(IReadOnlyList<TrafficFrame> frames) => frames.Count == 1 ? frames[0] : new(
        Math.Min(MaxMilliseconds, frames.Sum(frame => frame.Milliseconds)),
        [
            .. frames.SelectMany(frame => frame.Processes).GroupBy(item => item.Id)
                .Select(group => new ProcessBytes(group.Key, group.Sum(item => item.Received), group.Sum(item => item.Sent))),
        ]);

    /// <summary>
    /// Junta los procesos por programa y añade lo que ha pasado por el adaptador y no es de ninguno.
    /// </summary>
    /// <param name="counters">Lo que ha pasado por el adaptador en ese tiempo.</param>
    public TrafficSlice ToSlice(TrafficSlice counters, Func<int, string> findName)
    {
        var programs = TrafficReport.Merge(Processes.Select(item => new ProgramTraffic(findName(item.Id), item.Received, item.Sent)));
        var (received, sent) = (programs.Sum(item => item.Received), programs.Sum(item => item.Sent));
        var rest = new ProgramTraffic(TrafficReport.Unattributed, Math.Max(0, counters.Received - received), Math.Max(0, counters.Sent - sent));

        // Las dos cuentas no acaban en el mismo instante: el total no puede ser menor que sus partes.
        return counters with
        {
            Received = Math.Max(received, counters.Received),
            Sent = Math.Max(sent, counters.Sent),
            Programs = rest.Total > 0 ? [.. programs, rest] : programs,
        };
    }
}

/// <summary>Suma los bytes de cada proceso con los avisos de red de Windows. Se puede usar desde varios hilos.</summary>
public sealed class ProcessTally
{
    private const int Addresses = 8;

    private static ReadOnlySpan<byte> Loopback => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1];

    private static ReadOnlySpan<byte> Mapped => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255];

    private readonly Lock gate = new();
    private Dictionary<int, (long Received, long Sent)> totals = [];

    /// <summary>
    /// Cuenta un aviso de «Microsoft-Windows-Kernel-Network»: proceso, bytes y las dos direcciones. Las direcciones solo se comparan, para
    /// descartar lo que no sale de este equipo: el usuario lo aprobó con la condición de no guardarlas, mostrarlas ni pasarlas a la ventana.
    /// </summary>
    public void Add(int eventId, ReadOnlySpan<byte> data)
    {
        // Envío y recepción, por TCP y UDP, en IPv4 e IPv6. Los demás avisos repiten esos bytes o no llevan datos.
        var (length, isSent) = eventId switch
        {
            10 or 42 => (4, true),
            11 or 43 => (4, false),
            26 or 58 => (16, true),
            27 or 59 => (16, false),
            _ => (0, false),
        };
        if (length == 0 || data.Length < Addresses + (2 * length) || IsInternal(data.Slice(Addresses, length), data.Slice(Addresses + length, length)))
        {
            return;
        }

        var id = BinaryPrimitives.ReadInt32LittleEndian(data);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (id < 0)
        {
            return;
        }

        lock (gate)
        {
            var (received, sent) = totals.GetValueOrDefault(id);
            totals[id] = isSent ? (received, sent + size) : (received + size, sent);
        }
    }

    /// <summary>Lo contado desde la vez anterior.</summary>
    public IReadOnlyList<ProcessBytes> Take()
    {
        Dictionary<int, (long Received, long Sent)> taken;
        lock (gate)
        {
            (taken, totals) = (totals, []);
        }

        return [.. taken.Select(item => new ProcessBytes(item.Key, item.Value.Received, item.Value.Sent))];
    }

    private static bool IsInternal(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        first.SequenceEqual(second) || IsLoopback(first) || IsLoopback(second);

    // 127.x.x.x, ::1 y ::ffff:127.x.x.x.
    private static bool IsLoopback(ReadOnlySpan<byte> address) => address.Length == 4
        ? address[0] == 127
        : address.SequenceEqual(Loopback) || (address[..12].SequenceEqual(Mapped) && address[12] == 127);
}

/// <summary>Cómo pide la ventana a su copia auxiliar que mida.</summary>
public static class TrafficCommand
{
    public const string Switch = "--traffic";

    public static IReadOnlyList<string> Create(string id) => [Switch, id];

    /// <returns>El nombre del canal con la ventana, o <c>null</c> si los argumentos no tienen la forma exacta.</returns>
    public static string? Parse(IReadOnlyList<string> arguments) =>
        arguments is [Switch, var id] && id.Length == 32 && id.All(char.IsAsciiHexDigitLower) ? PipeName(id) : null;

    public static string PipeName(string id) => $"WinMessages-{id}";
}

/// <summary>Con qué acaba la copia auxiliar. Un número negativo es un error de Windows.</summary>
public static class TrafficResult
{
    public const int Done = 0;
    public const int NotElevated = 2;
    public const int BadArguments = 3;
    public const int NoWindow = 4;
    public const int Interrupted = 5;

    /// <param name="code"><c>null</c> si el usuario no ha dado el permiso.</param>
    public static string Describe(int? code) => code switch
    {
        Done => "",
        null => Tr("Sin el permiso, los procesos se siguen viendo una vez por minuto."),
        -5 or NotElevated => Tr("Windows no ha dado el permiso para medir los procesos."),
        -1450 => Tr("Windows no admite más seguimientos a la vez. Cierra otros programas que midan la red y vuelve a probar."),
        Interrupted => Tr("Se ha dejado de medir: otra ventana de WinMessages u otro programa ha parado el seguimiento de la red."),
        _ => Tr($"No se ha podido medir por procesos (código {code})."),
    };
}
