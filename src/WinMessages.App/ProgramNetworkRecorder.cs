using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Red de cada programa, minuto a minuto, para el registro. Sale de lo que ya guarda Windows, sin permisos.</summary>
public sealed class ProgramNetworkRecorder(IUsageReader usage, ITrafficReader counters)
{
    // Windows junta los minutos antiguos en bloques de una hora: con un principio lejano, los totales darían saltos.
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(2);
    private static readonly TimeSpan FirstAge = TimeSpan.FromHours(1);

    // Tras suspender el equipo no se sabe en qué momento pasó.
    private static readonly TimeSpan MaxLength = TimeSpan.FromMinutes(5);

    private ProgramTracker? tracker;
    private DateTime start;

    /// <returns>Lo que ha usado cada programa desde el cambio anterior, o <c>null</c> si Windows todavía no ha contado nada nuevo.</returns>
    public TrafficSlice? Read()
    {
        var now = counters.ReadTraffic();
        TrafficSlice? found = null;
        if (tracker is not null)
        {
            found = tracker.Add(now, Ask(start, now.Time));
        }

        // Si el reloj se atrasa, también se empieza de nuevo. Se hace justo después de un cambio, para no perder nada.
        if (tracker is null || now.Time < start || (found is not null && now.Time - start > MaxAge))
        {
            var next = new ProgramTracker();
            var first = now.Time - FirstAge;
            next.Add(now, Ask(first, now.Time));
            (tracker, start) = (next, first);
        }

        return found is not null && found.End - found.Start <= MaxLength ? found : null;
    }

    private IReadOnlyList<ProgramTraffic> Ask(DateTime from, DateTime to) => usage.Read([(from, to)], CancellationToken.None)[0].Programs;
}
