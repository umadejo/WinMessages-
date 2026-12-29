using Windows.Networking.Connectivity;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Uso de la red por programa, del registro que lleva Windows.</summary>
public interface IUsageReader
{
    /// <summary>Uso en cada tramo, en UTC. Los nombres vienen limpios y sin repetir.</summary>
    IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation);
}

/// <summary>
/// Es el único archivo que lo consulta: lo mismo que enseña Configuración en «Uso de datos». Solo lee, y solo de la conexión actual.
/// </summary>
public sealed class UsageReader : IUsageReader
{
    private const int AtOnce = 8;

    public IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation)
    {
        var profile = NetworkInformation.GetInternetConnectionProfile()
            ?? throw new InvalidOperationException(Tr("Windows no encuentra ninguna conexión a internet."));
        var slices = new TrafficSlice[parts.Count];

        // Varios a la vez: 24 tramos tardan unos 3 segundos en vez de 7.
        var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellation };
        Parallel.For(0, parts.Count, options, index =>
        {
            var (start, end) = parts[index];
            var usages = profile.GetAttributedNetworkUsageAsync(start, end, new NetworkUsageStates()).AsTask(cancellation).GetAwaiter().GetResult();
            slices[index] = TrafficSlice.Create(start, end, TrafficReport.Merge(
                usages.Select(item => new ProgramTraffic(TrafficReport.NameOf(item.AttributionId), item.BytesReceived, item.BytesSent))));
        });
        return slices;
    }
}
