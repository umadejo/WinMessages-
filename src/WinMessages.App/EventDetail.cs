using System.IO;
using System.Xml;
using System.Xml.Linq;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Panel de detalle del evento elegido.</summary>
public sealed class EventDetail(
    IEventXmlSource source, IForumClient? forums = null) : Observable
{
    public const int ExplanationTab = 1;
    public const int XmlTab = 3;

    private EventEntry? entry;
    private int tab;
    private string xml = "";
    private bool xmlRequested;
    private CancellationTokenSource? asking;
    private string forumStatus = "";
    private ForumAnswer? answer;

    public bool HasEvent => entry is not null;

    private bool IsText => entry is not null && TextLogSource.IsTextLog(entry.Channel);

    public string Title => entry is null
        ? Tr("Elige un evento para ver su detalle")
        : $"{LineFormatter.FormatSource(entry)} · {entry.Severity.ToLabel()} · "
            + $"{entry.TimeCreated:yyyy-MM-dd HH:mm:ss} · {LineFormatter.ToSingleLine(entry.Computer)} · "
            + $"{LineFormatter.ToSingleLine(entry.Channel)}, {(IsText ? Tr("línea") : Tr("registro"))} {entry.RecordId}";

    public string Message => entry switch
    {
        null => "",
        { Message: { } text } when !string.IsNullOrWhiteSpace(text) => LineFormatter.CleanMultiline(text),
        _ => Tr("Windows no puede generar el mensaje de este evento. Mira la pestaña Datos."),
    };

    public string Explanation => entry switch
    {
        null => "",
        _ when EventExplanations.Find(entry) is { } known => string.Join(Environment.NewLine, known.Lines),
        _ => Tr("No hay explicación para este evento. El programa solo explica los que están confirmados en la documentación de Microsoft."),
    };

    /// <summary>Búsqueda en internet, si el evento no tiene explicación.</summary>
    public Uri? Search => entry is null ? null : WebSearch.For(entry);

    public bool HasSearch => Search is not null;

    /// <summary>Se puede consultar a los foros y no se ha hecho todavía, o ha fallado.</summary>
    public bool CanAsk => HasSearch && forums is not null && asking is null && answer is null;

    /// <summary>Cómo va la consulta: en marcha, sin resultado o con error.</summary>
    public string ForumStatus
    {
        get => forumStatus;
        private set => Set(ref forumStatus, value);
    }

    public bool HasAnswer => answer is not null;

    public string AnswerTitle => answer?.Question ?? "";

    public string AnswerSource => answer is null ? "" : string.Join(" · ", new[]
    {
        answer.Forum.Name,
        answer.Score == 1 ? Tr("1 voto") : Tr($"{answer.Score} votos"),
        answer.IsAccepted ? Tr("aceptada por quien preguntó") : "",
        answer.Author.Length > 0 ? Tr($"de {answer.Author}") : "",
        answer.License,
    }.Where(part => part.Length > 0));

    public string AnswerText => answer?.Text ?? "";

    public Uri? AnswerAddress => answer?.Address;

    /// <summary>Consulta a los foros. Solo cuando el usuario pulsa el botón.</summary>
    public async Task AskAsync()
    {
        if (!CanAsk || entry is not { } requested)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        asking = cancellation;
        ForumStatus = Tr("Consultando…");
        Notify(nameof(CanAsk));
        var (found, result) = await TryAsync(
            () => forums!.AskAsync(requested, cancellation.Token),
            Tr("No se ha encontrado una respuesta clara en los foros. Prueba con la búsqueda en internet."),
            Tr("No se puede consultar"));

        // Mientras se consultaba puede haberse elegido otro evento.
        if (ReferenceEquals(asking, cancellation))
        {
            asking = null;
            answer = found;
            ForumStatus = result;
            NotifyForum();
        }
    }

    private static async Task<(T? Found, string Status)> TryAsync<T>(Func<Task<T?>> find, string nothing, string failure)
        where T : class
    {
        try
        {
            var found = await find();
            return (found, found is null ? nothing : "");
        }
        catch (OperationCanceledException)
        {
            return (null, "");
        }
        catch (IOException error)
        {
            return (null, $"{failure}: {error.Message}");
        }
        catch (Exception error)
        {
            return (null, Tr($"Error inesperado ({error.GetType().Name}): {error.Message}"));
        }
    }

    private void ResetForum()
    {
        asking?.Cancel();
        asking = null;
        answer = null;
        ForumStatus = "";
        NotifyForum();
    }

    private void NotifyForum()
    {
        Notify(nameof(CanAsk));
        Notify(nameof(HasAnswer));
        Notify(nameof(AnswerTitle));
        Notify(nameof(AnswerSource));
        Notify(nameof(AnswerText));
        Notify(nameof(AnswerAddress));
    }

    public string Data => entry switch
    {
        null => "",
        { Properties.Count: 0 } => Tr("El evento no tiene datos aparte del mensaje."),
        _ => string.Join(
            Environment.NewLine,
            entry.Properties.Select((value, index) => $"{index + 1}: {LineFormatter.CleanMultiline(value)}")),
    };

    public string Xml
    {
        get => xml;
        private set => Set(ref xml, value);
    }

    /// <summary>Pestaña a la vista: 0 mensaje, 1 explicación, 2 datos, 3 XML.</summary>
    public int Tab
    {
        get => tab;
        set
        {
            Set(ref tab, value);
            _ = LoadXmlAsync();
        }
    }

    public string VisibleText => Tab switch
    {
        0 => Message,
        1 when Search is { } search => Tr($"{Explanation}{Environment.NewLine}{Environment.NewLine}Búsqueda en Google: {search.AbsoluteUri}"),
        1 => Explanation,
        2 => Data,
        _ => Xml,
    };

    public Task ShowAsync(EventEntry? value)
    {
        entry = value;
        ResetForum();
        xmlRequested = false;
        Xml = "";
        Notify(nameof(HasEvent));
        Notify(nameof(Title));
        Notify(nameof(Message));
        Notify(nameof(Explanation));
        Notify(nameof(Search));
        Notify(nameof(HasSearch));
        Notify(nameof(Data));
        return LoadXmlAsync();
    }

    // Solo al abrir la pestaña, porque hay que volver a consultar el registro.
    private async Task LoadXmlAsync()
    {
        if (Tab != XmlTab || xmlRequested || entry is not { } requested)
        {
            return;
        }

        xmlRequested = true;
        if (IsText)
        {
            Xml = Tr("Este evento viene de un archivo de texto y no tiene XML.");
            return;
        }

        Xml = Tr("Leyendo…");
        string text;
        try
        {
            text = await Task.Run(() => source.ReadXml(requested) is { } original
                ? LineFormatter.CleanMultiline(Indent(original))
                : Tr("El evento ya no está en el registro."));
        }
        catch (Exception error) when (ChannelFailure.IsExpected(error))
        {
            text = Tr($"No se puede leer el XML: {ChannelFailure.From(requested.Channel, error).Reason}");
        }
        catch (Exception error)
        {
            text = Tr($"Error inesperado ({error.GetType().Name}): {error.Message}");
        }

        // Mientras se leía puede haberse elegido otro evento.
        if (ReferenceEquals(entry, requested))
        {
            Xml = text;
        }
    }

    private static string Indent(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text));
            return XDocument.Load(reader).ToString();
        }
        catch (XmlException)
        {
            return text;
        }
    }
}
