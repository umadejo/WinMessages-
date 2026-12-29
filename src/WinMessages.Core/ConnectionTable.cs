using System.Buffers.Binary;
using System.Globalization;

namespace WinMessages.Core;

/// <summary>Estados de TCP, con los números que usa Windows.</summary>
public enum TcpState
{
    /// <summary>UDP no tiene estados.</summary>
    None = 0,
    Closed = 1,
    Listening = 2,
    SynSent = 3,
    SynReceived = 4,
    Established = 5,
    FinWait1 = 6,
    FinWait2 = 7,
    CloseWait = 8,
    Closing = 9,
    LastAck = 10,
    TimeWait = 11,
    DeleteTcb = 12,
}

/// <summary>Puerto en uso. En UDP y en los puertos a la espera no hay equipo remoto.</summary>
public sealed record Connection(
    bool IsTcp, string LocalAddress, int LocalPort, string RemoteAddress, int RemotePort, TcpState State, int ProcessId);

/// <summary>Interpreta las tablas de puertos que devuelve Windows: el número de filas y, después, las filas seguidas.</summary>
public static class ConnectionTable
{
    private const int AddressV6 = 16;

    public static List<Connection> Parse(ReadOnlySpan<byte> table, bool isTcp, bool isV6)
    {
        var rows = new List<Connection>();
        if (table.Length < 4)
        {
            return rows;
        }

        var size = (isTcp, isV6) switch { (true, false) => 24, (true, true) => 56, (false, false) => 12, _ => 28 };
        var count = Math.Min(Number(table), (table.Length - 4) / size);
        for (var index = 0; index < count; index++)
        {
            var row = table.Slice(4 + (index * size), size);
            rows.Add((isTcp, isV6) switch
            {
                (true, false) => Tcp(row[4..8], 0, Port(row[8..]), row[12..16], 0, Port(row[16..]), Number(row), Number(row[20..])),
                (true, true) => Tcp(row[..AddressV6], Number(row[16..]), Port(row[20..]), row[24..40], Number(row[40..]), Port(row[44..]), Number(row[48..]), Number(row[52..])),
                (false, false) => new(false, FormatAddress(row[..4]), Port(row[4..]), "", 0, TcpState.None, Number(row[8..])),
                _ => new(false, FormatAddress(row[..AddressV6], Number(row[16..])), Port(row[20..]), "", 0, TcpState.None, Number(row[24..])),
            });
        }

        return rows;

        static Connection Tcp(ReadOnlySpan<byte> local, int localZone, int localPort, ReadOnlySpan<byte> remote, int remoteZone, int remotePort, int state, int process) =>
            // A la espera no hay otro lado: Windows deja ahí ceros o restos.
            (TcpState)state == TcpState.Listening
                ? new(true, FormatAddress(local, localZone), localPort, "", 0, TcpState.Listening, process)
                : new(true, FormatAddress(local, localZone), localPort, FormatAddress(remote, remoteZone), remotePort, (TcpState)state, process);
    }

    /// <summary>Escribe una dirección IPv4 o IPv6 en su forma corta habitual.</summary>
    public static string FormatAddress(ReadOnlySpan<byte> bytes, int zone = 0)
    {
        if (bytes.Length == 4)
        {
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
        }

        // IPv4 dentro de IPv6.
        if (bytes[..10].IndexOfAnyExcept((byte)0) < 0 && bytes[10] == 0xFF && bytes[11] == 0xFF)
        {
            return $"::ffff:{FormatAddress(bytes[12..])}";
        }

        var groups = new int[8];
        var (longest, length) = (0, 1);
        for (var index = 0; index < groups.Length; index++)
        {
            groups[index] = BinaryPrimitives.ReadUInt16BigEndian(bytes[(index * 2)..]);
        }

        // La serie más larga de ceros, de dos o más, se abrevia con "::".
        for (var start = 0; start < groups.Length; start++)
        {
            var end = start;
            while (end < groups.Length && groups[end] == 0)
            {
                end++;
            }

            if (end - start > length)
            {
                (longest, length) = (start, end - start);
            }
        }

        var text = length > 1
            ? $"{Join(groups[..longest])}::{Join(groups[(longest + length)..])}"
            : Join(groups);
        return zone == 0 ? text : $"{text}%{zone.ToString(CultureInfo.InvariantCulture)}";

        static string Join(int[] groups) => string.Join(':', groups.Select(group => group.ToString("x", CultureInfo.InvariantCulture)));
    }

    private static int Number(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);

    // El puerto va en orden de red.
    private static int Port(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
}
