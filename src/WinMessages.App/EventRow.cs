using System.Globalization;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Fila de la lista: un evento, un grupo de repetidos o un evento dentro de un grupo desplegado.</summary>
/// <remarks>Los textos se calculan al mostrarlos: solo hacen falta los de las filas visibles.</remarks>
public sealed class EventRow(EventEntry entry, EventGroup? group = null, bool isChild = false) : Observable
{
    // Un mensaje puede tener miles de caracteres, y medirlos frena el desplazamiento.
    private const int MaxMessageLength = 500;

    private string? message;
    private bool isExpanded;

    /// <summary>Evento de la fila o, en un grupo, el más reciente.</summary>
    public EventEntry Entry { get; } = entry;

    public EventGroup? Group { get; } = group;

    public bool IsChild { get; } = isChild;

    public bool CanExpand => Group is { Count: > 1 };

    public bool IsExpanded
    {
        get => isExpanded;
        set => Set(ref isExpanded, value);
    }

    public string CountLabel => Group is null ? "" : Group.Count.ToString("N0", Languages.Current.Culture);

    public string Time => FormatTime(Entry.TimeCreated);

    public string FirstTime => Group is null ? "" : FormatTime(Group.First);

    public Severity Severity => Entry.Severity;

    public string SeverityLabel => Severity.ToLabel();

    public string Channel => LineFormatter.ToSingleLine(Entry.Channel);

    public string Provider => LineFormatter.ToSingleLine(Entry.Provider);

    public int? EventId => Entry.EventId;

    /// <summary>Los archivos de texto no tienen ID: ocultar uno ocultaría todo su proveedor.</summary>
    public bool HasEventId => EventId is not null;

    public string Message => message ??= Shorten(LineFormatter.FormatMessage(Entry));

    private static string FormatTime(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Shorten(string text) => text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "…";
}
