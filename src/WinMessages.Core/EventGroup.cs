namespace WinMessages.Core;

/// <summary>Eventos repetidos: mismo canal, proveedor, ID y severidad.</summary>
/// <param name="Latest">Evento más reciente, que representa al grupo.</param>
public sealed record EventGroup(int Count, DateTime First, EventEntry Latest)
{
    /// <summary>Todos los eventos del grupo, de más antiguo a más reciente.</summary>
    public IReadOnlyList<EventEntry> Events { get; init; } = [];

    /// <summary>Agrupa una lista ya ordenada de más antiguo a más reciente. Los grupos salen por última aparición.</summary>
    public static IReadOnlyList<EventGroup> From(IReadOnlyList<EventEntry> events) =>
    [
        .. events
            .Select((entry, position) => (Entry: entry, Position: position))
            // Por severidad y no por nivel: el 0 y el 4 se muestran igual y parecerían grupos repetidos.
            .GroupBy(item => (item.Entry.Channel, item.Entry.Provider, item.Entry.EventId, item.Entry.Severity))
            .Select(group => (Items: group.ToList(), Last: group.Last()))
            .OrderBy(group => group.Last.Position)
            .Select(group => new EventGroup(group.Items.Count, group.Items[0].Entry.TimeCreated, group.Last.Entry)
            {
                Events = [.. group.Items.Select(item => item.Entry)],
            }),
    ];
}
