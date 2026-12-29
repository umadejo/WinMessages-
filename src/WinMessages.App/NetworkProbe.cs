using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Envía los paquetes de las pruebas de red, solo cuando el usuario pulsa el botón y nunca como administrador.
/// El contenido es fijo y no lleva datos del equipo; de lo que se recibe solo se muestra el saludo de la conexión detallada, y nada se guarda.
/// </summary>
public sealed class NetworkProbe : INetworkProbe, ILanProbe
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LanTimeout = TimeSpan.FromSeconds(1);

    // Windows tarda unos 2 segundos en dar por cerrado un puerto que rechaza la conexión.
    private static readonly TimeSpan TcpTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan UdpTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GreetingTimeout = TimeSpan.FromSeconds(2);

    // Consulta DNS mínima (los servidores raíz) y petición de hora NTP: esos servicios no contestan a otra cosa.
    private static readonly byte[] DnsQuery = [0, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1];
    private static readonly byte[] NtpQuery = [0x23, .. new byte[47]];
    private static readonly byte[] PlainText = Encoding.ASCII.GetBytes("prueba de red");

    /// <summary>Un solo equipo: ni direcciones de grupo ni de difusión general.</summary>
    public static bool IsSingle(IPAddress address)
    {
        var bytes = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
        return bytes.Length == 4 ? bytes[0] is > 0 and < 224 : !address.IsIPv6Multicast && !address.Equals(IPAddress.IPv6Any);
    }

    /// <summary>A qué tipo de red pertenece una dirección, por los rangos reservados.</summary>
    public static string DescribeNetwork(string address)
    {
        if (!IPAddress.TryParse(address, out var parsed))
        {
            return Tr("Red desconocida");
        }

        var bytes = parsed.GetAddressBytes();
        var isPrivate = parsed.AddressFamily == AddressFamily.InterNetwork
            ? bytes[0] is 10 or 127 || (bytes[0], bytes[1]) is (192, 168) or (169, 254) or (172, >= 16 and <= 31)
            : IPAddress.IsLoopback(parsed) || parsed.IsIPv6LinkLocal || (bytes[0] & 0xFE) == 0xFC;
        return isPrivate ? Tr("Red privada (tu casa, una empresa o el interior del proveedor)")
            : bytes.Length == 4 && bytes[0] == 100 && bytes[1] is >= 64 and <= 127 ? Tr("Red interna del proveedor, compartida entre clientes (CGNAT)")
            : "Internet";
    }

    public async Task<ProbeTarget> FindAsync(string host, CancellationToken cancellation)
    {
        ThrowIfElevated();
        IPAddress[] found;
        try
        {
            found = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellation);
        }
        catch (SocketException error)
        {
            var code = ConnectionCodes.Find(error.ErrorCode);
            throw new ProbeException(Tr($"No se encuentra \"{host}\" (código {error.ErrorCode}{(code is null ? "" : $", {code.Name}")}). ")
                + (code is null ? Tr("Comprueba el nombre y la conexión.") : Tr($"{code.Meaning} {code.Check} En netcat: {code.Netcat}.")));
        }

        found = [.. found.OrderBy(item => item.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)];
        var address = found.FirstOrDefault()
            ?? throw new ProbeException(Tr($"\"{host}\" no tiene ninguna dirección."));
        return IsSingle(address)
            ? new ProbeTarget(host, address.ToString(), address.AddressFamily == AddressFamily.InterNetwork) { All = [.. found.Select(item => item.ToString())] }
            : throw new ProbeException(Tr("Esa dirección no es de un solo equipo."));
    }

    public async Task<PingResult> PingAsync(ProbeTarget target, int size, bool allowsFragments, CancellationToken cancellation)
    {
        ThrowIfElevated();
        using var ping = new Ping();
        try
        {
            // Windows no interrumpe un ping al cancelar: sin WaitAsync habría que esperar hasta 2 segundos.
            var reply = await ping.SendPingAsync(
                IPAddress.Parse(target.Address), PingTimeout, Fill(size), new PingOptions(128, !allowsFragments), CancellationToken.None).WaitAsync(cancellation);
            return reply.Status switch
            {
                IPStatus.Success => new(PingOutcome.Reply, reply.RoundtripTime),
                IPStatus.PacketTooBig => new(PingOutcome.TooBig),
                IPStatus.TimedOut => new(PingOutcome.NoAnswer),
                _ => new(PingOutcome.Unreachable),
            };
        }
        catch (PingException) when (!cancellation.IsCancellationRequested)
        {
            return new(PingOutcome.Unreachable);
        }
    }

    public async Task<bool> AskAsync(string address, CancellationToken cancellation)
    {
        ThrowIfElevated();
        using var ping = new Ping();
        try
        {
            // Con un solo salto permitido, ningún router lo deja salir de la red local.
            var reply = await ping.SendPingAsync(IPAddress.Parse(address), LanTimeout, Fill(32), new PingOptions(1, true), CancellationToken.None).WaitAsync(cancellation);
            return reply.Status == IPStatus.Success;
        }
        catch (PingException) when (!cancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<HopResult> SendHopAsync(ProbeTarget target, int hops, CancellationToken cancellation)
    {
        ThrowIfElevated();
        using var ping = new Ping();
        var watch = Stopwatch.StartNew();
        try
        {
            var reply = await ping.SendPingAsync(IPAddress.Parse(target.Address), PingTimeout, Fill(32), new PingOptions(hops, false), CancellationToken.None).WaitAsync(cancellation);

            // .NET solo da el tiempo cuando contesta el destino.
            var time = reply.Status == IPStatus.Success ? reply.RoundtripTime : watch.ElapsedMilliseconds;
            var address = reply.Address is null || reply.Address.Equals(IPAddress.Any) || reply.Address.Equals(IPAddress.IPv6Any) ? "" : $"{reply.Address}";
            return reply.Status switch
            {
                IPStatus.Success => new(HopOutcome.Arrived, address, time),
                IPStatus.TtlExpired or IPStatus.TimeExceeded => new(HopOutcome.Passed, address, time) { Network = DescribeNetwork(address) },
                IPStatus.TimedOut => new(HopOutcome.NoAnswer),
                _ when address.Length > 0 => new(HopOutcome.Refused, address, time) { Network = DescribeNetwork(address) },
                _ => new(HopOutcome.NotSent),
            };
        }
        catch (PingException) when (!cancellation.IsCancellationRequested)
        {
            return new(HopOutcome.NotSent);
        }
    }

    public async Task<string> FindNameAsync(string address, CancellationToken cancellation)
    {
        ThrowIfElevated();
        try
        {
            // Windows no deja cancelar esta consulta: se deja de esperar.
            return (await Dns.GetHostEntryAsync(IPAddress.Parse(address)).WaitAsync(NameTimeout, cancellation)).HostName;
        }
        catch (Exception error) when (error is SocketException or TimeoutException)
        {
            return "";
        }
    }

    public Task<PortResult> ConnectAsync(ProbeTarget target, int port, CancellationToken cancellation) =>
        TryAsync(target, SocketType.Stream, ProtocolType.Tcp, TcpTimeout, cancellation, async (socket, limit) =>
            await socket.ConnectAsync(IPAddress.Parse(target.Address), port, limit));

    public Task<PortResult> SendUdpAsync(ProbeTarget target, int port, CancellationToken cancellation) =>
        TryAsync(target, SocketType.Dgram, ProtocolType.Udp, UdpTimeout, cancellation, async (socket, limit) =>
        {
            // Conectado, solo recibe de ese equipo y se entera si rechaza el paquete.
            await socket.ConnectAsync(IPAddress.Parse(target.Address), port, limit);
            await socket.SendAsync(port switch { 53 => DnsQuery, 123 => NtpQuery, _ => PlainText }, limit);
            await socket.ReceiveAsync(new byte[2048], limit);
        });

    public async Task<ConnectionDetail> InspectAsync(ProbeTarget target, int port, CancellationToken cancellation)
    {
        ThrowIfElevated();
        using var socket = new Socket(target.IsV4 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TcpTimeout);
        var watch = Stopwatch.StartNew();
        try
        {
            await socket.ConnectAsync(IPAddress.Parse(target.Address), port, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(PortOutcome.NoAnswer, watch.ElapsedMilliseconds);
        }
        catch (SocketException error)
        {
            return new(Describe(error), watch.ElapsedMilliseconds, error.ErrorCode);
        }

        var detail = new ConnectionDetail(PortOutcome.Open, watch.ElapsedMilliseconds) { Local = $"{socket.LocalEndPoint}" };
        limit.CancelAfter(GreetingTimeout);
        try
        {
            var data = new byte[512];
            var count = await socket.ReceiveAsync(data, limit.Token);
            return count == 0
                ? detail with { Greeting = GreetingOutcome.Closed }
                : detail with { Greeting = GreetingOutcome.Received, Data = data[..count] };
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return detail;
        }
        catch (SocketException error)
        {
            return detail with { Greeting = GreetingOutcome.Broken, Code = error.ErrorCode };
        }
    }

    private static async Task<PortResult> TryAsync(
        ProbeTarget target, SocketType type, ProtocolType protocol, TimeSpan timeout, CancellationToken cancellation, Func<Socket, CancellationToken, Task> action)
    {
        ThrowIfElevated();
        using var socket = new Socket(target.IsV4 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6, type, protocol);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);
        var watch = Stopwatch.StartNew();
        try
        {
            await action(socket, limit.Token);
            return new(PortOutcome.Open, watch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(PortOutcome.NoAnswer);
        }
        catch (SocketException error)
        {
            return new(Describe(error), watch.ElapsedMilliseconds);
        }
    }

    private static byte[] Fill(int size)
    {
        var data = new byte[size];
        for (var index = 0; index < size; index++)
        {
            data[index] = PlainText[index % PlainText.Length];
        }

        return data;
    }

    private static PortOutcome Describe(SocketException error) => error.SocketErrorCode switch
    {
        SocketError.ConnectionRefused or SocketError.ConnectionReset => PortOutcome.Closed,
        SocketError.TimedOut => PortOutcome.NoAnswer,

        // Una respuesta más larga que lo reservado sigue siendo una respuesta.
        SocketError.MessageSize => PortOutcome.Open,
        _ => PortOutcome.Unreachable,
    };

    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new ProbeException(Tr("Como administrador el programa no envía nada a la red."));
        }
    }
}
