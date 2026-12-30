namespace WinMessages.Core;

/// <summary>Cambio que hace la copia elevada del programa en una tarjeta de red. Viaja como argumentos y se comprueba de nuevo al llegar.</summary>
/// <param name="Value"><c>1</c> activa el ahorro y <c>0</c> lo desactiva.</param>
public sealed record AdapterCommand(Guid Card, string Keyword, string Value)
{
    /// <summary>Primer argumento, que distingue la copia elevada de la ventana normal.</summary>
    public const string Switch = "--adapter";

    public IReadOnlyList<string> ToArguments() => [Switch, Card.ToString("D"), Keyword, Value];

    /// <returns><c>null</c> con cualquier cosa que no haya podido escribir <see cref="ToArguments"/>, o con un ajuste que no sea de ahorro.</returns>
    public static AdapterCommand? Parse(IReadOnlyList<string> arguments) =>
        arguments is [Switch, var card, var keyword, "0" or "1"] && Guid.TryParseExact(card, "D", out var id) && AdapterSettings.CanChange(keyword)
            ? new(id, keyword, arguments[3])
            : null;
}

/// <summary>Resultado de la copia elevada, además de los errores de Windows, que son negativos.</summary>
public static class AdapterResult
{
    public const int Done = 0;
    public const int Invalid = 2;
    public const int NotFound = 3;
    public const int NotElevated = 4;
    public const int NotApplied = 5;
}

/// <summary>Valor que tenía cada ajuste antes de cambiarlo por primera vez con WinMessages.</summary>
public sealed record AdapterMemory(IReadOnlyList<AdapterCommand> Values)
{
    public static AdapterMemory Empty { get; } = new([]);

    public string? Find(Guid card, string keyword) => Values.FirstOrDefault(item => Is(item, card, keyword))?.Value;

    /// <summary>Anota el valor original. Si ya hay uno, es ese: el de ahora lo puso WinMessages.</summary>
    public AdapterMemory Remember(Guid card, string keyword, string value) => Find(card, keyword) is null ? new([.. Values, new(card, keyword, value)]) : this;

    /// <summary>Olvida un ajuste que ha vuelto a su valor.</summary>
    public AdapterMemory Forget(Guid card, string keyword) => new([.. Values.Where(item => !Is(item, card, keyword))]);

    public IReadOnlyList<string> Format() => [.. Values.Select(item => $"{item.Card:D}\t{item.Keyword}\t{item.Value}")];

    /// <summary>Lo que no se entiende se ignora.</summary>
    public static AdapterMemory Parse(IEnumerable<string> lines) => new(
        [.. lines.Select(line => AdapterCommand.Parse([AdapterCommand.Switch, .. line.Split('\t')])).OfType<AdapterCommand>().DistinctBy(item => (item.Card, item.Keyword.ToUpperInvariant()))]);

    private static bool Is(AdapterCommand item, Guid card, string keyword) => item.Card == card && item.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase);
}
