using System.Net.NetworkInformation;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee la configuración y los contadores de red del equipo.</summary>
public interface INetworkReader
{
    NetworkSnapshot Read();
}

/// <summary>Lo que ha pasado por los adaptadores que llevan a la red.</summary>
public interface ITrafficReader
{
    TrafficCounters ReadTraffic();
}

/// <summary>Solo pregunta a Windows: no envía nada a la red ni cambia ajustes.</summary>
public sealed class NetworkReader : INetworkReader, ILanReader, ITrafficReader
{
    private const string Scope = @"root\StandardCimv2";

    public NetworkSnapshot Read()
    {
        var problems = new List<string>();
        var jumbo = Try(ReadJumboPackets, Tr("jumbo frames"), problems) ?? [];
        var adapters = Try(() => ReadAdapters(jumbo, problems), Tr("adaptadores"), problems) ?? [];
        return new NetworkSnapshot(
            DateTime.Now,
            Environment.MachineName,
            adapters,
            Try(ReadTcp, Tr("contadores TCP"), problems),
            Try(ReadWindow, Tr("ventana TCP"), problems) is { Count: 1 } window ? window[0] : null,
            problems);
    }

    public TrafficCounters ReadTraffic()
    {
        var (received, sent, speed) = (0L, 0L, 0L);
        var adapters = new Dictionary<string, (long, long)>();
        foreach (var item in NetworkInterface.GetAllNetworkInterfaces())
        {
            // Los filtros y las redes virtuales repiten el tráfico del adaptador de verdad, y no tienen puerta de enlace.
            try
            {
                if (item.OperationalStatus == OperationalStatus.Up && item.GetIPProperties().GatewayAddresses.Count > 0)
                {
                    var counters = item.GetIPStatistics();
                    adapters[item.Id] = (counters.BytesReceived, counters.BytesSent);
                    (received, sent, speed) = (received + counters.BytesReceived, sent + counters.BytesSent, Math.Max(speed, item.Speed));
                }
            }
            catch (NetworkInformationException)
            {
                // Se ha desconectado mientras se leía, como una VPN al cerrarse.
            }
        }

        return new(DateTime.UtcNow, received, sent, speed) { Adapters = adapters };
    }

    public IReadOnlyList<LanNetwork> ReadNetworks()
    {
        var networks = new List<LanNetwork>();
        foreach (var item in NetworkInterface.GetAllNetworkInterfaces())
        {
            // Sin puerta de enlace suelen ser redes internas de máquinas virtuales. Las VPN no son la red local.
            if (item.OperationalStatus == OperationalStatus.Up
                && item.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                && item.Supports(NetworkInterfaceComponent.IPv4)
                && item.GetIPProperties() is var properties
                && properties.GatewayAddresses.Select(gateway => gateway.Address.ToString()).FirstOrDefault(gateway => LanRange.ToNumber(gateway) > 0) is { } gateway
                && properties.UnicastAddresses.Select(ReadAddress).FirstOrDefault(address => address.IsV4) is { } address)
            {
                networks.Add(new(LineFormatter.ToSingleLine(item.Name), Describe(item.NetworkInterfaceType), properties.GetIPv4Properties().Index, address.Address, address.Mask, gateway)
                {
                    PhysicalAddress = Format(item.GetPhysicalAddress()),
                    Computer = Environment.MachineName,
                });
            }
        }

        return networks;
    }

    public IReadOnlyList<Neighbor> ReadNeighbors(int index) =>
    [
        .. WmiReader.Query(
            Scope,
            $"SELECT IPAddress, LinkLayerAddress, State FROM MSFT_NetNeighbor WHERE InterfaceIndex = {index} AND AddressFamily = 2",
            item => new Neighbor($"{item("IPAddress")}", $"{item("LinkLayerAddress")}", Convert.ToInt32(item("State")) switch
            {
                5 => NeighborState.Confirmed,
                2 or 3 or 4 => NeighborState.Seen,

                // Sin contestar, o fijas: las de grupo y difusión general, que no son dispositivos.
                _ => NeighborState.Gone,
            })).Where(item => item.State == NeighborState.Gone || item.PhysicalAddress is not ("" or "00-00-00-00-00-00")),
    ];

    // Que falte un dato no impide ver los demás.
    private static T? Try<T>(Func<T> read, string name, List<string> problems) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            problems.Add($"{name} ({error.GetType().Name}): {LineFormatter.ToSingleLine(error.Message)}");
            return null;
        }
    }

    private static List<NetworkAdapter> ReadAdapters(Dictionary<string, int> jumbo, List<string> problems)
    {
        var adapters = new List<NetworkAdapter>();
        foreach (var item in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (item.OperationalStatus == OperationalStatus.Up
                && item.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                && Try(() => ReadAdapter(item, jumbo, problems), item.Name, problems) is { } adapter
                // Windows añade una entrada por cada filtro instalado sobre un adaptador, sin direcciones ni ajustes.
                && (adapter.Addresses.Count > 0 || adapter.JumboPacket is not null))
            {
                adapters.Add(adapter);
            }
        }

        return adapters;
    }

    private static NetworkAdapter ReadAdapter(NetworkInterface item, Dictionary<string, int> jumbo, List<string> problems)
    {
        var properties = item.GetIPProperties();
        var v4 = item.Supports(NetworkInterfaceComponent.IPv4) ? properties.GetIPv4Properties() : null;
        return new NetworkAdapter(item.Id, LineFormatter.ToSingleLine(item.Name), LineFormatter.ToSingleLine(item.Description), Describe(item.NetworkInterfaceType))
        {
            Addresses = [.. properties.UnicastAddresses.Select(ReadAddress)],
            Gateways = [.. properties.GatewayAddresses.Select(gateway => gateway.Address.ToString())],
            DnsServers = [.. properties.DnsAddresses.Select(address => address.ToString())],
            DhcpServers = [.. properties.DhcpServerAddresses.Select(address => address.ToString())],
            UsesDhcp = v4?.IsDhcpEnabled,
            PhysicalAddress = Format(item.GetPhysicalAddress()),
            Speed = item.Speed > 0 ? item.Speed : null,
            Mtu = v4?.Mtu,
            JumboPacket = jumbo.TryGetValue(item.Id, out var size) ? size : null,
            Counters = Try(() => ReadCounters(item.GetIPStatistics()), Tr($"paquetes de {item.Name}"), problems),
        };
    }

    private static string Format(PhysicalAddress address) => string.Join('-', address.GetAddressBytes().Select(part => part.ToString("X2")));

    private static NetworkAddress ReadAddress(UnicastIPAddressInformation item)
    {
        var isV4 = item.Address.GetAddressBytes().Length == 4;
        return new NetworkAddress(item.Address.ToString(), isV4 ? item.IPv4Mask.ToString() : item.PrefixLength.ToString(), isV4);
    }

    private static AdapterCounters ReadCounters(IPInterfaceStatistics item) => new(
        item.UnicastPacketsReceived + item.NonUnicastPacketsReceived,
        item.UnicastPacketsSent + item.NonUnicastPacketsSent,
        item.IncomingPacketsWithErrors,
        item.OutgoingPacketsWithErrors,
        item.IncomingPacketsDiscarded,
        item.OutgoingPacketsDiscarded);

    private static TcpCounters ReadTcp()
    {
        var computer = IPGlobalProperties.GetIPGlobalProperties();
        var (v4, v6) = (computer.GetTcpIPv4Statistics(), computer.GetTcpIPv6Statistics());
        return new TcpCounters(v4.SegmentsSent + v6.SegmentsSent, v4.SegmentsResent + v6.SegmentsResent);
    }

    // Una directiva de la organización, si la hay, manda sobre el ajuste del equipo.
    private static List<TcpWindow> ReadWindow() => WmiReader.Query(
        Scope,
        "SELECT AutoTuningLevelLocal, AutoTuningLevelGroupPolicy, AutoTuningLevelEffective FROM MSFT_NetTCPSetting WHERE SettingName = 'Internet'",
        item => (TcpWindow)Convert.ToInt32(item(Convert.ToInt32(item("AutoTuningLevelEffective")) == 1 ? "AutoTuningLevelGroupPolicy" : "AutoTuningLevelLocal")));

    private static Dictionary<string, int> ReadJumboPackets()
    {
        var sizes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var found = WmiReader.Query(
            Scope,
            "SELECT InstanceID, RegistryValue FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE InstanceID LIKE '%::*JumboPacket'",
            item => (Id: (string)item("InstanceID")!, Values: item("RegistryValue") as string[]));
        foreach (var (id, values) in found)
        {
            // El identificador es el del adaptador, seguido del nombre del ajuste.
            if (values is [var value, ..] && int.TryParse(value, out var size))
            {
                sizes[id.Split("::")[0]] = size;
            }
        }

        return sizes;
    }

    private static string Describe(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => Tr("wifi"),
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => "Ethernet",
        NetworkInterfaceType.Ppp => Tr("PPP o VPN"),
        NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => Tr("red móvil"),
        _ => type.ToString(),
    };
}
