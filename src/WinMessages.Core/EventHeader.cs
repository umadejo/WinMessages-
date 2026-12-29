namespace WinMessages.Core;

/// <summary>Lo mínimo de un evento, sin su mensaje, que es lo más lento de obtener.</summary>
/// <param name="ReadEntry">Evento completo. Solo se puede pedir antes de pasar al siguiente.</param>
public readonly record struct EventHeader(
    DateTime TimeCreated, long RecordId, string Provider, int? EventId, Severity Severity, Func<EventEntry> ReadEntry)
{
    public static EventHeader From(EventEntry entry) =>
        new(entry.TimeCreated, entry.RecordId, entry.Provider, entry.EventId, entry.Severity, () => entry);
}
