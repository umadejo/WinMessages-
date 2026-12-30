namespace WinMessages.Core;

/// <summary>Ajuste de ahorro tal como lo da el controlador de la tarjeta.</summary>
/// <param name="Keyword">Nombre interno. Los que empiezan por * son iguales en todos los fabricantes.</param>
/// <param name="Label">Nombre que le pone el controlador.</param>
/// <param name="Default">Valor de fábrica, o vacío si no lo da.</param>
/// <param name="Valid">Valores que admite.</param>
public sealed record AdapterValue(string Keyword, string Label, string Value, string Default, IReadOnlyList<string> Valid)
{
    /// <summary>Solo se cambia lo que se enciende o se apaga.</summary>
    public bool IsSwitch => Value is "0" or "1" && Valid.Contains("0") && Valid.Contains("1");
}

/// <param name="CanTurnOff">Casilla de Windows «Permitir que el equipo apague este dispositivo». <c>null</c> si no la da.</param>
public sealed record NetworkCard(Guid Id, string Name, string Description, bool IsWifi, bool IsConnected, bool? CanTurnOff, IReadOnlyList<AdapterValue> Settings)
{
    /// <summary>Con qué nombre la conoce Windows. No se muestra.</summary>
    public string Device { get; init; } = "";

    /// <returns>Valor de ahora, o <c>null</c> si la tarjeta no tiene ese ajuste.</returns>
    public string? Find(string keyword) => keyword == AdapterSettings.TurnOff
        ? CanTurnOff switch { null => null, true => "1", false => "0" }
        : Settings.FirstOrDefault(setting => setting.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))?.Value;
}

public sealed record AdapterSnapshot(DateTime Time, IReadOnlyList<NetworkCard> Cards);

/// <summary>Un ajuste, como se muestra.</summary>
/// <param name="Before">Valor que tenía antes de cambiarlo con WinMessages, o vacío si es el de ahora.</param>
/// <param name="Turns">Valor al que se puede cambiar, o vacío si solo se mira.</param>
/// <param name="Previous">Valor al que se puede volver, o vacío.</param>
public sealed record AdapterRow(string Keyword, string Name, string Now, string Factory, string Before, string Kind, string Meaning, string Turns, string Previous);

/// <summary>Los ajustes de ahorro que se conocen. Los demás de la tarjeta no se enseñan ni se tocan.</summary>
public static class AdapterSettings
{
    public const string Source = "https://learn.microsoft.com/en-us/windows-hardware/drivers/network/standardized-inf-keywords-for-power-management";

    /// <summary>La casilla de Windows, que no es del controlador.</summary>
    public const string TurnOff = "apagar";

    private static readonly PerLanguage<Dictionary<string, (string Name, string Meaning)>> Standard = new(() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["*EEE"] = (Tr("Ethernet de bajo consumo (EEE)"), Tr("La tarjeta gasta menos cuando pasan pocos datos por el cable. El aparato del otro extremo también tiene que admitirlo.")),
        ["*SelectiveSuspend"] = (Tr("Reposo cuando no se usa"), Tr("La tarjeta entra en reposo cuando no hay tráfico y se despierta cuando vuelve a haberlo.")),
        ["*DeviceSleepOnDisconnect"] = (Tr("Reposo sin cable"), Tr("La tarjeta entra en reposo al desconectar el cable y se despierta al volver a conectarlo.")),
    });

    // Propios de Realtek e Intel. Sin página de Microsoft: se enseñan con el nombre que les da el controlador.
    private static readonly string[] Vendor =
        ["AdvancedEEE", "EnableGreenEthernet", "GigaLite", "PowerSavingMode", "EEELinkAdvertisement", "ReduceSpeedOnPowerDown", "SipsEnabled"];

    public static bool IsKnown(string keyword) => Standard.Value.ContainsKey(keyword) || Vendor.Contains(keyword, StringComparer.OrdinalIgnoreCase);

    /// <summary>Lo que se puede pedir a la copia elevada.</summary>
    public static bool CanChange(string keyword) => keyword == TurnOff || IsKnown(keyword);

    internal static (string Name, string Kind, string Meaning) Describe(NetworkCard card, string keyword) => keyword == TurnOff
        ? (Tr("Windows puede apagar la tarjeta"), Tr("De Windows"), Tr("Windows puede apagar la tarjeta para gastar menos, y la vuelve a encender cuando hace falta. Si la conexión se corta a ratos o no vuelve después de suspender el equipo, prueba a desactivarlo. Es la casilla «Permitir que el equipo apague este dispositivo para ahorrar energía» del Administrador de dispositivos."))
        : Describe(card.Settings.First(setting => setting.Keyword == keyword));

    internal static (string Name, string Kind, string Meaning) Describe(AdapterValue value)
    {
        if (Standard.Value.TryGetValue(value.Keyword, out var known))
        {
            return (known.Name, Tr("Común a todas las marcas"), known.Meaning);
        }

        var label = LineFormatter.ToSingleLine(value.Label);
        label = label.Length switch { 0 => value.Keyword, > 60 => label[..60] + "…", _ => label };
        return (label, Tr("Propio del fabricante"), Tr($"Es un ahorro propio del fabricante de la tarjeta, que lo llama «{label}». Microsoft no lo documenta: para saber qué hace exactamente, consulta al fabricante."));
    }
}

/// <summary>Reglas y textos de los ahorros de las tarjetas de red.</summary>
public static class AdapterReport
{
    /// <summary>Las conectadas, primero.</summary>
    public static IReadOnlyList<NetworkCard> Sort(IEnumerable<NetworkCard> cards) =>
        [.. cards.OrderByDescending(card => card.IsConnected).ThenByDescending(card => card.Settings.Count > 0).ThenBy(card => card.Name, StringComparer.CurrentCulture)];

    /// <summary>El nombre lo puede cambiar cualquiera: es texto no fiable.</summary>
    public static string NameOf(NetworkCard card) => Clean(card.Name) is { Length: > 0 } name ? name : Tr("Tarjeta sin nombre");

    public static string Describe(NetworkCard card) =>
        string.Join(" · ", new[] { Clean(card.Description), card.IsWifi ? "Wifi" : "", card.IsConnected ? Tr("conectada") : Tr("sin conexión") }.Where(part => part.Length > 0));

    public static IReadOnlyList<AdapterRow> CreateRows(NetworkCard card, AdapterMemory memory)
    {
        var rows = card.Settings.Where(value => AdapterSettings.IsKnown(value.Keyword)).Select(value =>
        {
            var (name, kind, meaning) = AdapterSettings.Describe(value);
            var before = memory.Find(card.Id, value.Keyword);
            return new AdapterRow(value.Keyword, name, Format(value.Value), Format(value.Default), before is null || before == value.Value ? "" : Format(before), kind, meaning,
                value.IsSwitch ? value.Value == "1" ? "0" : "1" : "",
                value.IsSwitch && before is not null && before != value.Value ? before : "");
        }).ToList();
        if (card.Find(AdapterSettings.TurnOff) is { } now)
        {
            var (name, kind, meaning) = AdapterSettings.Describe(card, AdapterSettings.TurnOff);
            var previous = memory.Find(card.Id, AdapterSettings.TurnOff) is { } before && before != now ? before : "";
            rows.Add(new(AdapterSettings.TurnOff, name, Format(now), "", Format(previous), kind, meaning, now == "1" ? "0" : "1", previous));
        }

        return rows;
    }

    public static string ToText(IEnumerable<NetworkCard> cards, AdapterMemory memory) => string.Join(Environment.NewLine, cards.SelectMany(card => new[] { NameOf(card), $"  {Describe(card)}" }
        .Concat(CreateRows(card, memory).Select(row => $"  {row.Name}: {row.Now}"))
        .Append("")));

    /// <summary>Pregunta antes de cambiar un ajuste.</summary>
    /// <param name="keyword">El nombre se busca otra vez, para que salga en el idioma de la pregunta.</param>
    public static (string Title, string Text) Ask(NetworkCard card, string keyword, string value)
    {
        var name = AdapterSettings.Describe(card, keyword).Name;
        return (Tr("Cambiar un ahorro de la tarjeta de red"),
            (value == "1" ? Tr($"Se activa «{name}» en la tarjeta {NameOf(card)}.") : Tr($"Se desactiva «{name}» en la tarjeta {NameOf(card)}."))
                + Tr("\n\nLa conexión de esa tarjeta puede cortarse unos segundos. Termina antes las descargas, las llamadas y las partidas.\n\nWindows pedirá permiso de administrador. WinMessages anota el valor de ahora para que puedas volver a él.\n\n¿Lo cambio?"));
    }

    public static string DescribeResult(int? code) => code switch
    {
        null => Tr("No se ha dado el permiso: no se ha cambiado nada."),
        AdapterResult.Done => Tr("Hecho."),
        AdapterResult.Invalid => Tr("La orden no es válida: no se ha cambiado nada."),
        AdapterResult.NotFound => Tr("Esa tarjeta ya no está o no admite ese cambio. Pulsa Actualizar."),
        AdapterResult.NotElevated => Tr("Windows no ha dado permisos de administrador: no se ha cambiado nada."),
        AdapterResult.NotApplied => Tr("La tarjeta no ha aceptado el cambio."),
        _ => Tr($"Windows no ha hecho el cambio (error 0x{code:X8})."),
    };

    private static string Format(string value) => value switch
    {
        "1" => Tr("Activado"),
        "0" => Tr("Desactivado"),
        "" => "",
        _ => Tr($"Valor {Clean(value)}"),
    };

    private static string Clean(string text) => LineFormatter.ToSingleLine(text) is var line && line.Length > 80 ? line[..80] + "…" : line;
}
