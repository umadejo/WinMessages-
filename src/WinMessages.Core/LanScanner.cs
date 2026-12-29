using System.Globalization;

namespace WinMessages.Core;

/// <summary>Red local a la que está conectado este equipo.</summary>
/// <param name="Kind">«wifi» o «Ethernet»: cómo se conecta este equipo, no los demás.</param>
/// <param name="Index">Número del adaptador en Windows.</param>
public sealed record LanNetwork(string Name, string Kind, int Index, string Address, string Mask, string Gateway)
{
    public string PhysicalAddress { get; init; } = "";

    public string Computer { get; init; } = "";

    public string Label => $"{Name} ({Kind}): {Address}";
}

/// <summary>Lo que Windows sabe de una dirección de la red local.</summary>
public enum NeighborState
{
    /// <summary>No hay nadie en esa dirección.</summary>
    Gone,

    /// <summary>Estuvo hace poco, sin confirmar que siga.</summary>
    Seen,

    /// <summary>Ha contestado hace unos segundos.</summary>
    Confirmed,
}

public sealed record Neighbor(string Address, string PhysicalAddress, NeighborState State);

/// <summary>Consultas a Windows sobre la red local, sin enviar nada.</summary>
public interface ILanReader
{
    IReadOnlyList<LanNetwork> ReadNetworks();

    IReadOnlyList<Neighbor> ReadNeighbors(int index);
}

/// <summary>Lo único que la búsqueda envía a la red.</summary>
public interface ILanProbe
{
    /// <summary>Un solo ping, que no puede salir de la red local. Devuelve si ha contestado.</summary>
    Task<bool> AskAsync(string address, CancellationToken cancellation);

    /// <summary>Nombre de esa dirección, o vacío si no tiene o tarda demasiado. Es texto no fiable.</summary>
    Task<string> FindNameAsync(string address, CancellationToken cancellation);
}

/// <summary>Direcciones que se preguntan, con el máximo que aprobó el usuario.</summary>
/// <param name="IsPartial">La red es mayor que el máximo y solo se mira la parte en la que está este equipo.</param>
public sealed record LanRange(uint First, uint Last, bool IsPartial)
{
    public const int MaxAddresses = 1024;

    /// <summary>Lanza <see cref="ProbeException"/> si no es una red privada en la que buscar.</summary>
    public static LanRange Create(LanNetwork network)
    {
        if (ToNumber(network.Address) is not { } address || ToNumber(network.Mask) is not { } mask || (~mask & (~mask + 1)) != 0)
        {
            throw new ProbeException(Tr("No se entiende la dirección de esa red."));
        }

        if (!IsPrivate(address))
        {
            throw new ProbeException(Tr("Solo se buscan dispositivos en redes privadas, como la de casa. Este equipo tiene una dirección de internet."));
        }

        var (start, end) = (address & mask, address | ~mask);
        if (end - start < 3)
        {
            throw new ProbeException(Tr("Esa red solo admite este equipo y su puerta de enlace."));
        }

        const uint Block = MaxAddresses - 1;
        var (from, to) = (Math.Max(start, address & ~Block), Math.Min(end, address | Block));

        // La primera y la última de una red no son de ningún equipo: la última pregunta a todos a la vez.
        return new(from == start ? from + 1 : from, to == end ? to - 1 : to, from != start || to != end);
    }

    public static uint? ToNumber(string address)
    {
        var parts = address.Split('.');
        uint number = 0;
        foreach (var part in parts)
        {
            if (parts.Length != 4 || !byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            number = (number << 8) | value;
        }

        return number;
    }

    public static string ToAddress(uint number) => $"{number >> 24}.{(number >> 16) & 255}.{(number >> 8) & 255}.{number & 255}";

    private static bool IsPrivate(uint address) => address >> 24 == 10 || address >> 20 == 0xAC1 || address >> 16 == 0xC0A8;
}

public enum LanAnswer
{
    /// <summary>Contesta al ping.</summary>
    Ping,

    /// <summary>No contesta al ping, pero está: Windows ha confirmado su dirección física.</summary>
    Present,

    /// <summary>Windows lo vio hace poco y no se ha podido confirmar.</summary>
    Seen,
}

/// <param name="PhysicalAddress">Vacía si Windows no la ha dado.</param>
public sealed record LanDevice(string Address, string PhysicalAddress, string Name, LanAnswer Answer);

/// <param name="Echoes">Direcciones en las que solo contesta el router en nombre de otros.</param>
public sealed record LanSnapshot(DateTime Time, LanNetwork Network, LanRange Range, IReadOnlyList<LanDevice> Devices, int Echoes = 0);

/// <summary>Busca los dispositivos de la red local: un ping por dirección y lo que Windows aprende al enviarlo.</summary>
/// <param name="recheck">Lo que tarda Windows en confirmar una dirección que ya conocía.</param>
public sealed class LanScanner(ILanProbe probe, ILanReader reader, TimeSpan? recheck = null)
{
    // Windows guarda unas 256 direcciones físicas por adaptador: se leen tras cada bloque, antes de que las olvide.
    public const int AtOnce = 64;

    private const int NamesAtOnce = 10;
    private const int MaxName = 100;

    private readonly TimeSpan recheck = recheck ?? TimeSpan.FromSeconds(8);

    /// <param name="report">Recibe las direcciones preguntadas, el total y los dispositivos encontrados.</param>
    public async Task<LanSnapshot> ScanAsync(LanNetwork network, Action<int, int, int> report, CancellationToken cancellation)
    {
        var range = LanRange.Create(network);
        var addresses = new List<string>();
        for (var number = range.First; number <= range.Last; number++)
        {
            if (LanRange.ToAddress(number) is var address && address != network.Address)
            {
                addresses.Add(address);
            }
        }

        var answered = new HashSet<string>();
        var known = new Dictionary<string, Neighbor>();
        var asked = 0;
        foreach (var block in addresses.Chunk(AtOnce))
        {
            report(asked, addresses.Count, Count());
            var replies = await Task.WhenAll(block.Select(address => probe.AskAsync(address, cancellation)));
            answered.UnionWith(block.Where((_, index) => replies[index]));
            await LearnAsync();
            asked += block.Length;
        }

        report(asked, addresses.Count, Count());
        if (known.Values.Any(item => item.State == NeighborState.Seen && !answered.Contains(item.Address)))
        {
            await Task.Delay(recheck, cancellation);
            await LearnAsync();
        }

        var router = known.GetValueOrDefault(network.Gateway)?.PhysicalAddress;
        var inRange = addresses.ToHashSet();
        var present = known.Values.Where(item => item.State != NeighborState.Gone && inRange.Contains(item.Address) && !answered.Contains(item.Address)).ToList();

        // Algunos routers contestan por direcciones en las que no hay nadie.
        var echoes = present.RemoveAll(item => item.PhysicalAddress == router && item.Address != network.Gateway);
        var found = answered.Select(address => new LanDevice(address, known.GetValueOrDefault(address)?.PhysicalAddress ?? "", "", LanAnswer.Ping))
            .Concat(present.Select(item => new LanDevice(item.Address, item.PhysicalAddress, "", item.State == NeighborState.Confirmed ? LanAnswer.Present : LanAnswer.Seen)))
            .ToList();
        var devices = new List<LanDevice> { new(network.Address, network.PhysicalAddress, network.Computer, LanAnswer.Ping) };
        foreach (var block in found.Chunk(NamesAtOnce))
        {
            devices.AddRange(await Task.WhenAll(block.Select(async item => item with { Name = Clean(await probe.FindNameAsync(item.Address, cancellation), item.Address) })));
        }

        return new(DateTime.Now, network, range, [.. devices.OrderBy(item => LanRange.ToNumber(item.Address))], echoes);

        int Count() => answered.Union(known.Values.Where(item => item.State == NeighborState.Confirmed).Select(item => item.Address)).Count();

        async Task LearnAsync()
        {
            foreach (var item in await Task.Run(() => reader.ReadNeighbors(network.Index), cancellation).WaitAsync(cancellation))
            {
                // Una confirmación de esta misma búsqueda no se pierde aunque Windows ya la dé por antigua.
                if (known.GetValueOrDefault(item.Address)?.State != NeighborState.Confirmed)
                {
                    known[item.Address] = item;
                }
            }
        }
    }

    private static string Clean(string name, string address)
    {
        var text = LineFormatter.ToSingleLine(name).Trim();
        return text == address ? "" : text.Length > MaxName ? text[..MaxName] + "…" : text;
    }
}
