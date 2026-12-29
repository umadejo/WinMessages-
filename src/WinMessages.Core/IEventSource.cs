namespace WinMessages.Core;

/// <summary>Origen de eventos de solo lectura.</summary>
public interface IEventSource
{
    /// <summary>
    /// Lee los eventos de un canal que cumplen el filtro, salvo la búsqueda de texto, que aplica <see cref="Timeline"/>.
    /// No garantiza el orden y puede fallar al empezar o a mitad del recorrido.
    /// Se llama a la vez desde varios hilos, también para tramos distintos de un mismo canal.
    /// </summary>
    IEnumerable<EventEntry> Read(string channel, EventFilter filter);

    /// <summary>
    /// Como <see cref="Read"/>, pero sin generar los mensajes. Conviene que empiece por los eventos más recientes.
    /// </summary>
    IEnumerable<EventHeader> ReadHeaders(string channel, EventFilter filter) => Read(channel, filter).Select(EventHeader.From);

    /// <summary>
    /// Fecha aproximada del evento más antiguo, para repartir la lectura en tramos.
    /// <c>null</c> si el canal está vacío o conviene leerlo de una vez.
    /// </summary>
    DateTime? GetOldest(string channel) => null;
}
