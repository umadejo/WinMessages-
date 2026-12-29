namespace WinMessages.Core;

/// <summary>Reparte un rango largo en tramos que se leen a la vez, sin huecos ni solapes.</summary>
public static class TimeSlices
{
    /// <summary>Medido: con 8 no se gana nada.</summary>
    public const int Count = 4;

    /// <summary>En rangos más cortos se gana muy poco.</summary>
    public static readonly TimeSpan MinRange = TimeSpan.FromDays(2);

    /// <summary>Filtros que, juntos, equivalen al original.</summary>
    /// <param name="utcNow">Final del reparto si el filtro no lo tiene.</param>
    public static IReadOnlyList<EventFilter> Split(IEventSource source, string channel, EventFilter filter, DateTime utcNow)
    {
        // En UTC, para que el cambio de hora no deje huecos ni repita eventos.
        var start = filter.Since.ToUniversalTime();
        var end = filter.Until?.ToUniversalTime() is { } until && until < utcNow ? until : utcNow;
        if (end - start <= MinRange || GetOldest(source, channel) is not { } oldest)
        {
            return [filter];
        }

        // Sin contar el tiempo anterior al primer evento, que daría tramos vacíos.
        start = oldest > start ? oldest : start;
        if (end - start <= MinRange)
        {
            return [filter];
        }

        var step = (end - start) / Count;
        var cuts = Enumerable.Range(1, Count - 1).Select(i => ToMillisecond(start + (step * i))).ToList();

        // Los extremos son los del filtro original: ningún evento queda fuera por tener una fecha inesperada.
        return
        [
            filter with { Until = cuts[0].AddTicks(-1) },
            .. cuts.Zip(cuts.Skip(1), (from, next) => filter with { Since = from, Until = next.AddTicks(-1) }),
            filter with { Since = cuts[^1] },
        ];
    }

    // Windows compara las fechas sin lo que pasa del milisegundo: un corte a mitad de uno repetiría sus eventos.
    private static DateTime ToMillisecond(DateTime time) => time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMillisecond));

    private static DateTime? GetOldest(IEventSource source, string channel)
    {
        try
        {
            return source.GetOldest(channel)?.ToUniversalTime();
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            // El fallo se anota al leer el canal.
            return null;
        }
    }
}
