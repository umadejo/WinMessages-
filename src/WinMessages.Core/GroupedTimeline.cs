namespace WinMessages.Core;

/// <summary>Eventos repetidos de varios canales, leídos sin generar los mensajes que no se van a mostrar.</summary>
/// <param name="Groups">Los mismos grupos y en el mismo orden que <see cref="EventGroup.From"/>, pero sin sus eventos.</param>
/// <param name="Kinds">Eventos que representan a todos los tipos, por orden de primera aparición.</param>
public sealed record GroupedTimeline(
    IReadOnlyList<EventGroup> Groups, IReadOnlyList<EventEntry> Kinds, IReadOnlyList<ChannelFailure> Failures)
{
    /// <summary>Eventos en total, no grupos.</summary>
    public int EventCount => Groups.Sum(group => group.Count);

    /// <summary>Lee los canales a la vez. Si uno falla, se conserva lo que ya se leyó de él.</summary>
    public static GroupedTimeline Load(IEventSource source, IReadOnlyList<string> channels, EventFilter filter)
    {
        // Para buscar hacen falta todos los mensajes.
        if (!string.IsNullOrEmpty(filter.Search))
        {
            var timeline = Timeline.Load(source, channels, filter);
            return new(EventGroup.From(timeline.Events), timeline.Events, timeline.Failures);
        }

        // Cada canal de una vez: con tramos habría que generar un mensaje por tipo en cada uno, y es más lento.
        var results = Timeline.ReadAll(channels.Count, i => ReadChannel(source, channels[i], filter));
        var groups = results.SelectMany(result => result.Groups).ToList();
        return new(
            [.. groups.OrderBy(group => group.Last).Select(group => new EventGroup(group.Count, group.FirstTime, group.Latest))],
            [.. groups.OrderBy(group => group.First).Select(group => group.Latest)],
            [.. results.Select(result => result.Failure).OfType<ChannelFailure>()]);
    }

    private static (IReadOnlyCollection<Counter> Groups, ChannelFailure? Failure) ReadChannel(
        IEventSource source, string channel, EventFilter filter)
    {
        // Los mismos criterios que EventGroup.From, dentro de un canal.
        var groups = new Dictionary<(string Provider, int? EventId, Severity Severity), Counter>();
        try
        {
            foreach (var header in source.ReadHeaders(channel, filter))
            {
                var key = (header.Provider, header.EventId, header.Severity);
                var position = new Position(header.TimeCreated.ToUniversalTime(), channel, header.RecordId);
                if (groups.TryGetValue(key, out var group))
                {
                    group.Add(header, position);
                }
                else
                {
                    groups.Add(key, new Counter(header, position));
                }
            }

            return (groups.Values, null);
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            return (groups.Values, ChannelFailure.From(channel, error));
        }
    }

    // El mismo orden que Timeline.Load.
    private readonly record struct Position(DateTime Utc, string Channel, long RecordId) : IComparable<Position>
    {
        public int CompareTo(Position other) =>
            Utc.CompareTo(other.Utc) is not 0 and var byTime ? byTime
            : string.CompareOrdinal(Channel, other.Channel) is not 0 and var byChannel ? byChannel
            : RecordId.CompareTo(other.RecordId);
    }

    private sealed class Counter(EventHeader header, Position position)
    {
        public int Count { get; private set; } = 1;

        public Position First { get; private set; } = position;

        public DateTime FirstTime { get; private set; } = header.TimeCreated;

        public Position Last { get; private set; } = position;

        public EventEntry Latest { get; private set; } = header.ReadEntry();

        public void Add(EventHeader header, Position position)
        {
            Count++;
            if (position.CompareTo(First) < 0)
            {
                (First, FirstTime) = (position, header.TimeCreated);
            }

            // Las fechas pueden venir desordenadas: el primero leído no es siempre el más reciente.
            if (position.CompareTo(Last) > 0)
            {
                (Last, Latest) = (position, header.ReadEntry());
            }
        }
    }
}
