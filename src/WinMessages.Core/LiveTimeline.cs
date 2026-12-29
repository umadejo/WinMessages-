using System.Collections.Concurrent;
using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core;

/// <summary>Muestra los eventos existentes y después los nuevos, sin perder ni repetir ninguno.</summary>
public static class LiveTimeline
{
    /// <summary>
    /// Vuelve cuando se cancela o cuando ya no queda ningún canal que seguir.
    /// Las funciones recibidas se llaman siempre desde el hilo que llama a este método.
    /// </summary>
    /// <returns><c>true</c> si terminó por cancelación.</returns>
    public static bool Run(
        ILiveEventSource source,
        IReadOnlyList<string> channels,
        EventFilter filter,
        Action<Timeline> showExisting,
        Action<EventEntry> showNew,
        Action<ChannelFailure> showFailure,
        CancellationToken cancellation)
    {
        // La posición se toma antes de cargar: lo que se escriba durante la carga llega también en vivo
        // y se descarta si ya se mostró. Así no depende de que algún evento pase los filtros.
        var positions = new Dictionary<string, EventBookmark?>();
        var failures = new List<ChannelFailure>();
        foreach (var channel in channels)
        {
            try
            {
                positions[channel] = source.GetPosition(channel);
            }
            catch (Exception error) when (ChannelFailure.IsExpected(error))
            {
                failures.Add(ChannelFailure.From(channel, error));
            }
        }

        var timeline = Timeline.Load(source, channels, filter);
        failures.AddRange(timeline.Failures.ExceptBy(failures.Select(failure => failure.Channel), failure => failure.Channel));
        showExisting(timeline with { Failures = failures });

        foreach (var failure in failures)
        {
            positions.Remove(failure.Channel);
        }

        var shown = timeline.Events.Select(Identity).ToHashSet();
        var watchers = new Dictionary<string, IDisposable>();

        // Los avisos llegan desde varios hilos; la cola los entrega de uno en uno.
        using var pending = new BlockingCollection<(string Channel, EventEntry? Entry, Exception? Error)>();
        try
        {
            foreach (var (channel, position) in positions)
            {
                try
                {
                    watchers[channel] = source.Follow(
                        channel,
                        filter,
                        position,
                        entry => pending.Add((channel, entry, null)),
                        error => pending.Add((channel, null, error)));
                }
                catch (Exception error) when (ChannelFailure.IsExpected(error))
                {
                    showFailure(ChannelFailure.From(channel, error));
                }
            }

            while (watchers.Count > 0)
            {
                var (channel, entry, error) = pending.Take(cancellation);
                if (entry is not null)
                {
                    if (!shown.Contains(Identity(entry)) && filter.MatchesSearch(entry))
                    {
                        showNew(entry);
                    }
                }
                else if (watchers.Remove(channel, out var watcher))
                {
                    watcher.Dispose();
                    showFailure(ChannelFailure.From(channel, error!));
                }
            }

            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        finally
        {
            // Antes de liberar la cola, para que nadie escriba ya en ella.
            foreach (var watcher in watchers.Values)
            {
                watcher.Dispose();
            }
        }
    }

    // RecordId se repite entre canales, y también en el mismo canal si se vacía el registro.
    private static (string, long, DateTime) Identity(EventEntry entry) => (entry.Channel, entry.RecordId, entry.TimeCreated);
}
