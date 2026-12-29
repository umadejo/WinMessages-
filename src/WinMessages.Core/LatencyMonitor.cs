namespace WinMessages.Core;

public enum LatencyRole
{
    Router,
    Internet,
    Game,
}

public sealed record LatencyTarget(LatencyRole Role, ProbeTarget Target);

/// <summary>Lo medido en un segundo.</summary>
/// <param name="Time">En UTC.</param>
/// <param name="Router">Milisegundos, o <c>null</c> si no ha contestado. Lo mismo en los demás.</param>
/// <param name="Received">Bytes por segundo, de todo el equipo.</param>
public sealed record LatencySample(DateTime Time, double? Router, double? Internet, double? Game, double Received = 0, double Sent = 0)
{
    public double? Get(LatencyRole role) => role switch
    {
        LatencyRole.Router => Router,
        LatencyRole.Internet => Internet,
        _ => Game,
    };
}

/// <summary>
/// Un ping por segundo a cada equipo, hasta que el usuario lo para. Es la única prueba sin el límite de 20 paquetes, aprobada por él:
/// a cambio, son 3 equipos y 3 horas como máximo.
/// </summary>
public sealed class LatencyMonitor(INetworkProbe probe, Func<TrafficCounters> readCounters, TimeSpan? interval = null)
{
    public const int MaxTargets = 3;
    public const int PingSize = 32;
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(3);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly TimeSpan interval = interval ?? Interval;

    /// <param name="add">Recibe las medidas en orden, en el hilo que llama.</param>
    /// <returns>Al llegar al tiempo máximo.</returns>
    public async Task RunAsync(IReadOnlyList<LatencyTarget> targets, Action<LatencySample> add, CancellationToken cancellation)
    {
        if (targets.Count is 0 or > MaxTargets || targets.DistinctBy(target => target.Role).Count() != targets.Count)
        {
            throw new ArgumentException(Tr("Entre 1 y 3 equipos, uno de cada tipo."), nameof(targets));
        }

        // Un ping puede tardar más que el intervalo: se siguen enviando y las respuestas se entregan en orden.
        var waiting = new Queue<Task<LatencySample>>();
        using var timer = new PeriodicTimer(interval);
        var start = DateTime.UtcNow;
        TrafficCounters? previous = null;
        for (var index = 0; index < MaxDuration / Interval && DateTime.UtcNow - start < MaxDuration; index++)
        {
            var counters = await Task.Run(ReadCounters, cancellation);
            waiting.Enqueue(MeasureAsync(targets, previous is { } before && counters is { } now ? TrafficSlice.Create(before, now) : null, cancellation));
            previous = counters ?? previous;
            await timer.WaitForNextTickAsync(cancellation);
            while (waiting.TryPeek(out var first) && first.IsCompleted)
            {
                add(await waiting.Dequeue());
            }
        }

        while (waiting.TryDequeue(out var last))
        {
            add(await last);
        }
    }

    // Una caída de la red es justo lo que se quiere medir: sin el tráfico de ese segundo, la medida sigue.
    private TrafficCounters? ReadCounters()
    {
        try
        {
            return readCounters();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<LatencySample> MeasureAsync(IReadOnlyList<LatencyTarget> targets, TrafficSlice? traffic, CancellationToken cancellation)
    {
        var time = DateTime.UtcNow;
        var results = await Task.WhenAll(targets.Select(target => probe.PingAsync(target.Target, PingSize, allowsFragments: true, cancellation)));
        double? Find(LatencyRole role) =>
            targets.Zip(results).Where(pair => pair.First.Role == role && pair.Second.Outcome == PingOutcome.Reply).Select(pair => (double?)pair.Second.Milliseconds).FirstOrDefault();
        return new(
            time, Find(LatencyRole.Router), Find(LatencyRole.Internet), Find(LatencyRole.Game),
            traffic is null ? 0 : traffic.Received / traffic.Seconds, traffic is null ? 0 : traffic.Sent / traffic.Seconds);
    }
}
