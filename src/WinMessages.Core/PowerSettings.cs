using System.Globalization;

namespace WinMessages.Core;

/// <summary>Cómo se escribe el valor de un ajuste de energía.</summary>
public enum PowerUnit
{
    Percent,
    Seconds,
    Choice,
}

/// <summary>Ajuste de un plan de energía de Windows.</summary>
/// <param name="Key">Nombre fijo, que no depende del idioma.</param>
/// <param name="More">Qué supone darle un valor que favorece más la rapidez.</param>
/// <param name="Less">Qué supone darle un valor que ahorra más.</param>
/// <param name="Choices">Nombre de cada valor, si solo admite unos pocos.</param>
/// <param name="LowIsFast">En la mayoría, un valor más alto es más rápido; en este, al revés.</param>
public sealed record PowerSetting(string Key, Guid Group, Guid Id, PowerUnit Unit, string Name, string Meaning, string More, string Less, IReadOnlyList<string> Choices, bool LowIsFast = false)
{
    public string Format(uint? value) => value switch
    {
        null => Tr("No disponible"),
        _ when Unit == PowerUnit.Percent => $"{Write(value.Value)} %",
        _ when Unit == PowerUnit.Choice => value < Choices.Count ? Choices[(int)value.Value] : Tr($"Valor {Write(value.Value)}"),
        0 => Tr("Nunca"),
        _ when value % 3600 == 0 => $"{Write(value.Value / 3600)} h",
        _ when value % 60 == 0 => $"{Write(value.Value / 60)} min",
        _ => $"{Write(value.Value)} s",
    };

    /// <summary>Qué supone pasar de un valor a otro. Vacío si son iguales.</summary>
    public string DescribeChange(uint from, uint to) => Speed(to).CompareTo(Speed(from)) switch { > 0 => More, < 0 => Less, _ => "" };

    // En los tiempos, cero es «nunca»: lo que menos ahorra.
    private long Speed(uint value) => Unit == PowerUnit.Seconds && value == 0 ? long.MaxValue : LowIsFast ? -(long)value : value;

    private static string Write(uint value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Los ajustes que se enseñan, con lo que dice de ellos la documentación de Microsoft.</summary>
public static class PowerSettings
{
    public const string Source = "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-power-settings";
    public const string MinSpeed = "procesador-minimo";
    public const string MaxSpeed = "procesador-maximo";
    public const string Preference = "preferencia";
    public const string Disk = "disco";
    public const string PciExpress = "pci";
    public const string Usb = "usb";
    public const string Wifi = "wifi";
    public const string Display = "pantalla";
    public const string Sleep = "suspension";

    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");

    private static readonly PerLanguage<PowerSetting[]> Table = new(() =>
    [
        new(MinSpeed, Processor, new("893dee8e-2bef-41e0-89c6-b55d0929964c"), PowerUnit.Percent, Tr("Procesador: mínimo"),
            Tr("Hasta dónde puede bajar el ritmo del procesador cuando hay poco trabajo. Es un porcentaje de su máximo."),
            Tr("El procesador baja menos el ritmo en reposo: puede gastar y calentarse más."),
            Tr("El procesador puede bajar más el ritmo en reposo: menos consumo y menos calor."), []),
        new(MaxSpeed, Processor, new("bc5038f7-23e0-4960-96da-33abaf5935ec"), PowerUnit.Percent, Tr("Procesador: máximo"),
            Tr("Hasta dónde puede subir el ritmo del procesador cuando hay mucho trabajo. Con menos del 100 %, no llega a dar todo lo que puede."),
            Tr("El procesador puede ir más rápido con mucho trabajo, con más calor y más ruido."),
            Tr("Menos calor y ruido con mucho trabajo, a cambio de que el equipo vaya más lento."), []),
        new(Preference, Processor, new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"), PowerUnit.Percent, Tr("Procesador: rapidez o ahorro"),
            Tr("Qué prefiere el procesador al elegir su ritmo: 0 % es rapidez y 100 %, ahorro. Solo cuenta en los procesadores que lo admiten."),
            Tr("El procesador da más importancia a la rapidez."),
            Tr("El procesador da más importancia al ahorro."), [], LowIsFast: true),
        new(Disk, new("0012ee47-9041-4b5d-9b77-535fba8b1442"), new("6738e2c4-e8a5-4a42-b16a-e040e769756e"), PowerUnit.Seconds, Tr("Apagar el disco tras"),
            Tr("Tiempo que pasa un disco sin usarse antes de apagarse. Uno mecánico tarda unos segundos en volver a arrancar."),
            Tr("El disco sigue encendido más tiempo: menos esperas al volver a usarlo."),
            Tr("El disco se apaga antes: menos consumo y ruido, y una espera al volver a usarlo."), []),
        new(PciExpress, new("501a4d13-42af-4429-9fd1-a8218c268e20"), new("ee12f906-d277-404b-b6da-e5fa1a576df5"), PowerUnit.Choice, Tr("Ahorro de las tarjetas (PCI Express)"),
            Tr("Ahorro en la conexión de la gráfica, los discos rápidos y otras tarjetas cuando no se está usando."),
            Tr("La conexión de las tarjetas ahorra menos: está lista antes y gasta algo más."),
            Tr("La conexión de las tarjetas ahorra más: puede tardar algo más en estar lista."), [Tr("Sin ahorro"), Tr("Moderado"), Tr("Máximo")], LowIsFast: true),
        new(Usb, new("2a737441-1930-4402-8d77-b2bebba308a3"), new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"), PowerUnit.Choice, Tr("Ahorro de los aparatos USB"),
            Tr("Deja en reposo cada aparato USB que no se usa, sin afectar a los demás. Microsoft aconseja no desactivarlo."),
            Tr("Los aparatos USB dejan de ponerse en reposo: gastan más."),
            Tr("Los aparatos USB pueden ponerse en reposo cuando no se usan."), [Tr("Desactivado"), Tr("Activado")], LowIsFast: true),
        new(Display, new("7516b95f-f776-4464-8c53-06167f40cc99"), new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"), PowerUnit.Seconds, Tr("Apagar la pantalla tras"),
            Tr("Tiempo sin usar el equipo antes de que se apague la pantalla. Los programas siguen funcionando."),
            Tr("La pantalla sigue encendida más tiempo."),
            Tr("La pantalla se apaga antes."), []),
        new(Sleep, new("238c9fa8-0aad-41ed-83f4-97be242c8f20"), new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"), PowerUnit.Seconds, Tr("Suspender el equipo tras"),
            Tr("Tiempo sin usar el equipo antes de que se suspenda. Suspendido, se detiene casi todo, también las descargas y el registro de WinMessages."),
            Tr("El equipo tarda más en suspenderse, o no lo hace."),
            Tr("El equipo se suspende antes, y con él lo que esté en marcha."), []),
        new(Wifi, new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1"), new("12bbebe6-58d6-4636-95bb-3217ef867c1a"), PowerUnit.Choice, Tr("Ahorro de la wifi"),
            Tr("Cuánto ahorra la tarjeta wifi. Al ahorrar, puede contestar más despacio. Si usas el cable, no cambia nada."),
            Tr("La wifi ahorra menos: puede contestar antes y gasta más."),
            Tr("La wifi ahorra más: gasta menos y puede contestar más despacio."), [Tr("Sin ahorro"), Tr("Bajo"), Tr("Medio"), Tr("Máximo")], LowIsFast: true),
    ]);

    public static IReadOnlyList<PowerSetting> All => Table.Value;
}

/// <summary>Conjunto de ajustes preparado para un uso.</summary>
/// <param name="Values">Lo que no está aquí no se cambia.</param>
public sealed record PowerProfile(string Key, string Label, string Purpose, IReadOnlyDictionary<string, uint> Values)
{
    private static readonly PerLanguage<PowerProfile[]> Table = new(() =>
    [
        new("silencioso", Tr("Silencioso"), Tr("Menos calor y ruido, a cambio de que el equipo vaya más lento con mucho trabajo. Para leer, escribir o ver vídeos."), new Dictionary<string, uint>
        {
            [PowerSettings.MinSpeed] = 5,
            [PowerSettings.MaxSpeed] = 80,
            [PowerSettings.Preference] = 60,
            [PowerSettings.Disk] = 600,
            [PowerSettings.PciExpress] = 2,
            [PowerSettings.Usb] = 1,
            [PowerSettings.Display] = 300,
            [PowerSettings.Wifi] = 2,
        }),
        new("equilibrado", Tr("Equilibrado"), Tr("Rápido cuando hace falta y tranquilo el resto del tiempo. Para el uso de cada día."), new Dictionary<string, uint>
        {
            [PowerSettings.MinSpeed] = 5,
            [PowerSettings.MaxSpeed] = 100,
            [PowerSettings.Preference] = 33,
            [PowerSettings.Disk] = 1200,
            [PowerSettings.PciExpress] = 1,
            [PowerSettings.Usb] = 1,
            [PowerSettings.Display] = 600,
            [PowerSettings.Wifi] = 0,
        }),
        new("juego", Tr("Juego"), Tr("Da preferencia a la rapidez y evita que el equipo se suspenda a mitad de partida. Gasta y calienta más, y no garantiza más fotogramas."), new Dictionary<string, uint>
        {
            [PowerSettings.MinSpeed] = 100,
            [PowerSettings.MaxSpeed] = 100,
            [PowerSettings.Preference] = 0,
            [PowerSettings.Disk] = 0,
            [PowerSettings.PciExpress] = 0,
            [PowerSettings.Display] = 1800,
            [PowerSettings.Sleep] = 0,
            [PowerSettings.Wifi] = 0,
        }),
    ]);

    public static IReadOnlyList<PowerProfile> All => Table.Value;
}
