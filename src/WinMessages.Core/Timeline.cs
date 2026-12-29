using System.Diagnostics.Eventing.Reader;
using System.Runtime.ExceptionServices;

namespace WinMessages.Core;

/// <summary>Canal que no se pudo leer, o que solo se leyó en parte.</summary>
public sealed record ChannelFailure(string Channel, string Reason)
{
    private static string AccessDenied => Tr("sin permiso");

    public bool IsAccessDenied => Reason == AccessDenied;

    /// <summary>Errores previstos al leer un registro. Los demás son fallos del programa y no se capturan.</summary>
    public static bool IsExpected(Exception error) => error is UnauthorizedAccessException or EventLogException or IOException;

    public static ChannelFailure From(string channel, Exception error) => new(channel, error switch
    {
        UnauthorizedAccessException => AccessDenied,
        EventLogNotFoundException or FileNotFoundException or DirectoryNotFoundException => Tr("no existe"),
        _ => Tr($"error de lectura: {error.Message}"),
    });
}

/// <summary>Eventos de varios canales en una sola lista, con lo más reciente al final.</summary>
public sealed record Timeline(IReadOnlyList<EventEntry> Events, IReadOnlyList<ChannelFailure> Failures)
{
    // Medido: con más tramos o más lecturas a la vez no se gana nada.
    private const int MaxReaders = 8;

    /// <summary>
    /// Lee los canales a la vez y por separado: si uno falla, se conservan los demás y lo que ya se leyó de él.
    /// Los rangos largos se reparten además en tramos de tiempo.
    /// Los fallos salen en el orden en que se pidieron los canales.
    /// </summary>
    public static Timeline Load(
        IEventSource source, IReadOnlyList<string> channels, EventFilter filter, CancellationToken cancellation = default)
    {
        var now = DateTime.UtcNow;
        var parts = channels.SelectMany(channel => TimeSlices.Split(source, channel, filter, now), (channel, slice) => (channel, slice)).ToList();
        var results = ReadAll(
            parts.Count, i => ReadChannel(source, parts[i].channel, parts[i].slice, cancellation), cancellation);

        // En UTC, para que el cambio de hora de otoño no mezcle los eventos de la hora repetida.
        var sorted = results
            .SelectMany(result => result.Events)
            .OrderBy(entry => entry.TimeCreated.ToUniversalTime())
            .ThenBy(entry => entry.Channel, StringComparer.Ordinal)
            .ThenBy(entry => entry.RecordId)
            .ToList();

        // Un canal se anota una sola vez, aunque fallen varios de sus tramos.
        return new(sorted, [.. results.Select(result => result.Failure).OfType<ChannelFailure>().DistinctBy(failure => failure.Channel)]);
    }

    /// <summary>Hace varias lecturas a la vez y devuelve los resultados en orden.</summary>
    internal static T[] ReadAll<T>(int count, Func<int, T> read, CancellationToken cancellation = default)
    {
        // Cada hilo escribe solo en su posición, así que no hace falta sincronizar.
        var results = new T[count];
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = MaxReaders };
        try
        {
            Parallel.For(0, count, options, i => results[i] = read(i));
        }
        catch (AggregateException error)
        {
            // Fallos no previstos: interesa el error original, no el envoltorio.
            ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
        }

        return results;
    }

    private static (List<EventEntry> Events, ChannelFailure? Failure) ReadChannel(
        IEventSource source, string channel, EventFilter filter, CancellationToken cancellation)
    {
        var events = new List<EventEntry>();
        var texts = new TextPool();

        try
        {
            foreach (var entry in source.Read(channel, filter))
            {
                // Antes de buscar el texto: si nada coincide, también hay que poder parar.
                cancellation.ThrowIfCancellationRequested();
                if (filter.MatchesSearch(entry))
                {
                    events.Add(texts.Share(entry));
                }
            }

            return (events, null);
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            return (events, ChannelFailure.From(channel, error));
        }
    }
}
