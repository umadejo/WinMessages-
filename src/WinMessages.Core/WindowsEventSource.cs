using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace WinMessages.Core;

/// <summary>Lee los registros de eventos de este equipo. Nunca los modifica.</summary>
public sealed class WindowsEventSource : ILiveEventSource, IEventXmlSource
{
    public IEnumerable<EventEntry> Read(string channel, EventFilter filter)
    {
        var query = new EventLogQuery(channel, PathType.LogName, EventQuery.Build(filter));

        using var reader = new EventLogReader(query);
        while (reader.ReadEvent() is { } record)
        {
            EventEntry entry;
            using (record)
            {
                if (IsExcluded(record, filter))
                {
                    continue;
                }

                entry = Convert(record, channel);
            }

            yield return entry;
        }
    }

    public IEnumerable<EventHeader> ReadHeaders(string channel, EventFilter filter)
    {
        var query = new EventLogQuery(channel, PathType.LogName, EventQuery.Build(filter)) { ReverseDirection = true };

        using var reader = new EventLogReader(query);
        while (reader.ReadEvent() is { } record)
        {
            // Se libera al pedir el siguiente.
            using (record)
            {
                if (!IsExcluded(record, filter))
                {
                    yield return new(
                        record.TimeCreated ?? DateTime.MinValue,
                        record.RecordId ?? 0,
                        record.ProviderName ?? "",
                        record.Id,
                        (record.Level ?? 0).ToSeverity(IsAuditFailure(record)),
                        () => Convert(record, channel));
                }
            }
        }
    }

    // El primero escrito: puede haber alguno con fecha anterior, y por eso es aproximada.
    public DateTime? GetOldest(string channel)
    {
        using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName));
        using var first = reader.ReadEvent();
        return first?.TimeCreated;
    }

    public string? ReadXml(EventEntry entry)
    {
        var id = entry.RecordId.ToString(CultureInfo.InvariantCulture);
        using var reader = new EventLogReader(
            new EventLogQuery(entry.Channel, PathType.LogName, $"*[System[EventRecordID={id}]]"));
        while (reader.ReadEvent() is { } record)
        {
            using (record)
            {
                // El número se reutiliza si se vacía el registro.
                if ((record.TimeCreated ?? DateTime.MinValue) == entry.TimeCreated)
                {
                    return record.ToXml();
                }
            }
        }

        return null;
    }

    public EventBookmark? GetPosition(string channel)
    {
        using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName) { ReverseDirection = true });
        using var last = reader.ReadEvent();
        return last?.Bookmark;
    }

    public IDisposable Follow(
        string channel, EventFilter filter, EventBookmark? position, Action<EventEntry> onEvent, Action<Exception> onError)
    {
        var query = new EventLogQuery(channel, PathType.LogName, EventQuery.Build(filter));
        var watcher = new EventLogWatcher(query, position, readExistingEvents: position is null);
        watcher.EventRecordWritten += (_, args) =>
        {
            if (args.EventException is { } problem)
            {
                onError(problem);
                return;
            }

            try
            {
                using var record = args.EventRecord;
                if (!IsExcluded(record, filter))
                {
                    onEvent(Convert(record, channel));
                }
            }
            catch (Exception error) when (ChannelFailure.IsExpected(error))
            {
                onError(error);
            }
        };

        try
        {
            watcher.Enabled = true;
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    // Lo que la consulta no puede excluir. Se comprueba antes de generar el mensaje.
    private static bool IsExcluded(EventRecord record, EventFilter filter) =>
        (filter.Levels.Count > 0 && !filter.MatchesLevel((record.Level ?? 0).ToSeverity(IsAuditFailure(record))))
        || (filter.Hidden.Count > 0 && filter.IsHidden(record.ProviderName ?? "", record.Id));

    private static bool IsAuditFailure(EventRecord record) =>
        ((record.Keywords ?? 0) & EventQuery.AuditFailure) != 0;

    /// <summary>Copia los datos de un evento. Si Windows no deja leer su texto o sus valores, el evento sale sin ellos.</summary>
    public static EventEntry Convert(EventRecord record, string channel) => new(
        record.TimeCreated ?? DateTime.MinValue,
        channel,
        record.RecordId ?? 0,
        record.MachineName ?? "",
        record.ProviderName ?? "",
        record.Id,
        record.Level ?? 0,
        ReadMessage(record))
    {
        Properties = ReadProperties(record),
        IsAuditFailure = IsAuditFailure(record),
    };

    private static string? ReadMessage(EventRecord record)
    {
        try
        {
            return record.FormatDescription();
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            return null;
        }
    }

    private static string[] ReadProperties(EventRecord record)
    {
        try
        {
            return [.. record.Properties.Select(property => ToText(property.Value))];
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            return [];
        }
    }

    private static string ToText(object? value) => value switch
    {
        null => "",
        byte[] { Length: 0 } => "",
        byte[] bytes => "0x" + System.Convert.ToHexString(bytes),
        Array items => string.Join(", ", items.Cast<object?>().Select(ToText)),
        _ => System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };
}
