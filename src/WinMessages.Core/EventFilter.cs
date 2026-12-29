namespace WinMessages.Core;

/// <summary>Criterios de lectura. Una lista vacía no filtra; entre criterios distintos deben cumplirse todos.</summary>
public sealed record EventFilter(DateTime Since)
{
    public DateTime? Until { get; init; }

    public IReadOnlyList<Severity> Levels { get; init; } = [];

    public bool MatchesLevel(Severity severity) => Levels.Count == 0 || Levels.Contains(severity);

    /// <summary>Nombres exactos, sin distinguir mayúsculas.</summary>
    public IReadOnlyList<string> Providers { get; init; } = [];

    public IReadOnlyList<int> Ids { get; init; } = [];

    /// <summary>Lo que no se muestra, aunque cumpla los demás criterios.</summary>
    public IReadOnlyList<HiddenEvent> Hidden { get; init; } = [];

    /// <summary>Se comprueba con lo mínimo, antes de generar el mensaje, que es lo más lento.</summary>
    public bool IsHidden(string provider, int? eventId) => Hidden.Any(hidden => hidden.Matches(provider, eventId));

    /// <summary>Texto que se busca en el mensaje tal como se muestra, sin distinguir mayúsculas.</summary>
    public string? Search { get; init; }

    /// <summary>Aplica solo la búsqueda de texto; el resto de criterios los aplica el origen de eventos.</summary>
    public bool MatchesSearch(EventEntry entry) =>
        string.IsNullOrEmpty(Search)
        || LineFormatter.FormatMessage(entry).Contains(Search, StringComparison.OrdinalIgnoreCase);
}
