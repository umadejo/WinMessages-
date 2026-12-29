namespace WinMessages.Core;

/// <summary>Eventos que no se quieren ver: un proveedor, un ID o, si están los dos, solo esa combinación.</summary>
/// <remarks>
/// No pasa a la consulta de Windows: con varias combinaciones, el servicio de registro de eventos
/// llega a ocupar gigabytes de memoria durante minutos.
/// </remarks>
public sealed record HiddenEvent(string? Provider, int? EventId)
{
    public bool Matches(string provider, int? eventId) =>
        (Provider is null || Provider.Equals(provider, StringComparison.OrdinalIgnoreCase))
        && (EventId is null || EventId == eventId);

    /// <summary>Como se escribe en el filtro, igual que en la lista: <c>Disk[153]</c>.</summary>
    public override string ToString() => Provider is null ? $"{EventId}" : EventId is null ? Provider : $"{Provider}[{EventId}]";
}
