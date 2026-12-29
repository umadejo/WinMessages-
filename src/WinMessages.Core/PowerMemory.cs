namespace WinMessages.Core;

/// <summary>Lo que hay que recordar para deshacer un perfil.</summary>
/// <param name="Previous">Plan del usuario que estaba activo antes del de WinMessages.</param>
/// <param name="Own">Planes creados por WinMessages. Los demás no se tocan.</param>
public sealed record PowerMemory(Guid? Previous, IReadOnlyList<Guid> Own)
{
    /// <summary>Principio del nombre de los planes de WinMessages.</summary>
    public const string Prefix = "WinMessages: ";

    private const string PreviousMark = "anterior\t";
    private const string OwnMark = "propio\t";

    public static PowerMemory Empty { get; } = new(null, []);

    /// <summary>Un plan es de WinMessages si está anotado y conserva el principio de su nombre. Ante la duda, no lo es.</summary>
    public bool Owns(PowerPlan plan) => Own.Contains(plan.Id) && plan.Name.StartsWith(Prefix, StringComparison.Ordinal);

    public IReadOnlyList<string> Format() => [.. Previous is { } previous ? [$"{PreviousMark}{previous}"] : Array.Empty<string>(), .. Own.Select(plan => $"{OwnMark}{plan}")];

    /// <summary>Lo que no se entiende se ignora.</summary>
    public static PowerMemory Parse(IEnumerable<string> lines)
    {
        Guid? previous = null;
        var own = new List<Guid>();
        foreach (var line in lines)
        {
            if (line.StartsWith(PreviousMark, StringComparison.Ordinal) && Guid.TryParseExact(line[PreviousMark.Length..], "D", out var plan))
            {
                previous = plan;
            }
            else if (line.StartsWith(OwnMark, StringComparison.Ordinal) && Guid.TryParseExact(line[OwnMark.Length..], "D", out plan))
            {
                own.Add(plan);
            }
        }

        return new PowerMemory(previous, own);
    }
}
