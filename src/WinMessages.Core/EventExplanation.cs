namespace WinMessages.Core;

public enum Attention
{
    Normal,
    Depends,
    Review,
}

/// <summary>Explicación de un evento conocido, escrita a partir de la página de Microsoft que se indica.</summary>
/// <param name="Checks">Qué mirar. Nunca pasos que cambien la configuración, reparen o borren.</param>
/// <param name="Source">Dirección que se muestra como texto: el programa no la abre.</param>
public sealed record EventExplanation(
    string Provider,
    int EventId,
    Attention Attention,
    string Meaning,
    IReadOnlyList<string> Checks,
    string Source)
{
    public string Title => $"{Provider}[{EventId}]";

    /// <summary>Líneas para mostrar, sin el título.</summary>
    public IEnumerable<string> Lines =>
    [
        Meaning,
        "",
        Attention switch
        {
            Attention.Normal => Tr("Es normal: no hace falta hacer nada."),
            Attention.Depends => Tr("Depende del caso."),
            _ => Tr("Conviene revisarlo."),
        },
        .. Checks.Select(check => $"- {check}"),
        "",
        Tr($"Fuente: {Source}"),
    ];
}
