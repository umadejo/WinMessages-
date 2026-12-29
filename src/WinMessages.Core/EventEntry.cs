namespace WinMessages.Core;

/// <summary>Copia inmutable de los datos de un evento, independiente de la API de Windows.</summary>
/// <param name="TimeCreated">Hora local, o <see cref="DateTime.MinValue"/> si el evento no la trae.</param>
/// <param name="EventId">Número de evento, o <c>null</c> en los archivos de texto, que no lo tienen.</param>
/// <param name="Level">Número de nivel original: 1 crítico, 2 error, 3 aviso, 4 información, 5 detallado, 0 sin definir.</param>
/// <param name="Message">Mensaje ya generado, o <c>null</c> si Windows no puede generarlo.</param>
public sealed record EventEntry(
    DateTime TimeCreated,
    string Channel,
    long RecordId,
    string Computer,
    string Provider,
    int? EventId,
    byte Level,
    string? Message)
{
    /// <summary>Valores del evento como texto, sin limpiar. Sirven para mostrarlo cuando no hay mensaje.</summary>
    public IReadOnlyList<string> Properties { get; init; } = [];

    /// <summary>Windows lo marcó como auditoría fallida, por ejemplo un inicio de sesión rechazado.</summary>
    public bool IsAuditFailure { get; init; }

    /// <summary>Severidad que se muestra, se agrupa y se exporta.</summary>
    public Severity Severity => Level.ToSeverity(IsAuditFailure);
}
