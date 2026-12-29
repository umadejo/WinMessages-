using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core;

/// <summary>Todo lo que se puede leer en este equipo: registros de eventos y archivos de texto de Windows.</summary>
public sealed class LocalSource : ILiveEventSource, IEventXmlSource
{
    private readonly WindowsEventSource windows = new();
    private readonly TextLogSource text = new();

    public IEnumerable<EventEntry> Read(string channel, EventFilter filter) =>
        TextLogSource.IsTextLog(channel) ? text.Read(channel, filter) : windows.Read(channel, filter);

    public IEnumerable<EventHeader> ReadHeaders(string channel, EventFilter filter) =>
        TextLogSource.IsTextLog(channel)
            ? text.Read(channel, filter).Select(EventHeader.From)
            : windows.ReadHeaders(channel, filter);

    // Un archivo de texto se recorre entero en cada lectura: partirlo sería más lento.
    public DateTime? GetOldest(string channel) => TextLogSource.IsTextLog(channel) ? null : windows.GetOldest(channel);

    // Los archivos de texto no tienen XML ni modo en vivo: la ventana y la consola lo avisan antes de llegar aquí.
    public string? ReadXml(EventEntry entry) => TextLogSource.IsTextLog(entry.Channel) ? null : windows.ReadXml(entry);

    public EventBookmark? GetPosition(string channel) => windows.GetPosition(channel);

    public IDisposable Follow(
        string channel, EventFilter filter, EventBookmark? position, Action<EventEntry> onEvent, Action<Exception> onError) =>
        windows.Follow(channel, filter, position, onEvent, onError);
}
