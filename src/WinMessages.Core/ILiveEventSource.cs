using System.Diagnostics.Eventing.Reader;

namespace WinMessages.Core;

/// <summary>Origen de eventos que también avisa de los nuevos. Sigue siendo de solo lectura.</summary>
public interface ILiveEventSource : IEventSource
{
    /// <summary>Marca del último evento escrito en el canal, o <c>null</c> si está vacío.</summary>
    EventBookmark? GetPosition(string channel);

    /// <summary>
    /// Entrega los eventos escritos después de una posición (todos, si es <c>null</c>) y los que vayan llegando,
    /// hasta que se libera el resultado. Aplica el filtro salvo la búsqueda de texto.
    /// Los avisos pueden llegar desde otro hilo, o desde este mismo antes de volver.
    /// </summary>
    IDisposable Follow(
        string channel, EventFilter filter, EventBookmark? position, Action<EventEntry> onEvent, Action<Exception> onError);
}
