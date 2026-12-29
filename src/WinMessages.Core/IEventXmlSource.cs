namespace WinMessages.Core;

/// <summary>Lee el XML original de un evento, que no se guarda en <see cref="EventEntry"/> por su tamaño.</summary>
public interface IEventXmlSource
{
    /// <summary>XML del evento, o <c>null</c> si ya no está en el registro.</summary>
    string? ReadXml(EventEntry entry);
}
