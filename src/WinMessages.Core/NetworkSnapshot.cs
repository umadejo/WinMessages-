namespace WinMessages.Core;

/// <summary>Datos de red del equipo en un momento. Los contadores suman desde que arrancó Windows o el adaptador.</summary>
/// <param name="Tcp"><c>null</c> si no se ha podido leer, igual que en los demás datos opcionales.</param>
/// <param name="Problems">Lo que no se ha podido leer, ya redactado para el usuario.</param>
public sealed record NetworkSnapshot(
    DateTime Time,
    string Computer,
    IReadOnlyList<NetworkAdapter> Adapters,
    TcpCounters? Tcp,
    TcpWindow? Window,
    IReadOnlyList<string> Problems);

/// <summary>Adaptador conectado.</summary>
/// <param name="Id">Identificador de Windows, para reconocerlo en la toma siguiente.</param>
/// <param name="Speed">Bits por segundo, o <c>null</c> si no se conoce.</param>
/// <param name="JumboPacket">Tamaño de trama configurado en el controlador, o <c>null</c> si no tiene ese ajuste.</param>
public sealed record NetworkAdapter(string Id, string Name, string Description, string Kind)
{
    public IReadOnlyList<NetworkAddress> Addresses { get; init; } = [];

    public IReadOnlyList<string> Gateways { get; init; } = [];

    public IReadOnlyList<string> DnsServers { get; init; } = [];

    public bool? UsesDhcp { get; init; }

    public IReadOnlyList<string> DhcpServers { get; init; } = [];

    public string PhysicalAddress { get; init; } = "";

    public long? Speed { get; init; }

    public int? Mtu { get; init; }

    public int? JumboPacket { get; init; }

    public AdapterCounters? Counters { get; init; }
}

/// <param name="Mask">Máscara en IPv4, o la longitud del prefijo en IPv6.</param>
public sealed record NetworkAddress(string Address, string Mask, bool IsV4);

public sealed record AdapterCounters(
    long PacketsReceived,
    long PacketsSent,
    long ReceivedErrors,
    long SentErrors,
    long ReceivedDiscards,
    long SentDiscards);

/// <summary>Segmentos TCP de todo el equipo, IPv4 e IPv6 juntos.</summary>
public sealed record TcpCounters(long Sent, long Resent);

/// <summary>Ajuste automático de la ventana de recepción TCP, con los valores de Windows.</summary>
public enum TcpWindow
{
    Disabled = 0,
    HighlyRestricted = 1,
    Restricted = 2,
    Normal = 3,
    Experimental = 4,
}
