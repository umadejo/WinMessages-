using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <summary>Controlador de un dispositivo conectado.</summary>
/// <param name="Class">Tipo de dispositivo según Windows, como <c>NET</c>.</param>
/// <param name="HardwareIds">Con los que Windows elige el controlador.</param>
public sealed record InstalledDriver(string Device, string Class, string Provider, string Version, DateTime? Date, IReadOnlyList<string> HardwareIds);

/// <summary>Controlador que ofrece Windows Update y no está instalado.</summary>
public sealed record OfferedDriver(string Title, DateTime? Date, IReadOnlyList<string> HardwareIds);

/// <param name="Offers"><c>null</c> si no se ha podido consultar a Windows Update.</param>
/// <param name="LastSearch">Última búsqueda de Windows Update, en hora local.</param>
/// <param name="ComputerMakers">Fabricante del equipo y, después, el de la placa.</param>
public sealed record DriverSnapshot(
    DateTime Time, IReadOnlyList<InstalledDriver> Drivers, IReadOnlyList<OfferedDriver>? Offers, DateTime? LastSearch, string Problem, IReadOnlyList<string> ComputerMakers);

/// <summary>Un controlador, con todos los dispositivos que lo usan.</summary>
public sealed record DriverRow(string Device, string Kind, string Maker, string Version, string DateText, string State, bool IsOffered, bool IsMicrosoft, string Detail, DriverPage? Page)
{
    /// <summary>Lo que lo distingue de una toma a otra, aunque cambie su versión.</summary>
    public string Key => $"{Kind}|{Maker}|{Device}";
}

/// <summary>
/// Compara los controladores instalados con lo que ofrece Windows Update. No dice que uno esté «actualizado»:
/// Windows suele ir por detrás del fabricante, y los fabricantes no dan una forma común de preguntarlo.
/// </summary>
public sealed record DriverReport(IReadOnlyList<DriverRow> Rows, DriverPage? Computer, string Notice)
{
    public static string Limits =>
        Tr("Windows suele ir por detrás del fabricante: que no ofrezca otro no asegura que tengas el último. Para salir de dudas, compara la versión con la de la página oficial.");

    private static readonly TimeSpan OldSearch = TimeSpan.FromDays(14);

    // Por lo que más se suele actualizar. Lo que no está aquí va detrás.
    private static readonly string[] Order = ["DISPLAY", "NET", "BLUETOOTH", "MEDIA", "SCSIADAPTER", "HDC", "USB", "SYSTEM", "CAMERA", "IMAGE", "PRINTER", "HIDCLASS", "KEYBOARD", "MOUSE", "MONITOR", "FIRMWARE"];

    private static readonly string[] Buses = [@"PCI\", @"USB\", @"HDAUDIO\", @"ACPI\"];

    public static DriverReport Create(DriverSnapshot snapshot)
    {
        var computer = DriverPages.ForComputer(snapshot.ComputerMakers);
        var offers = snapshot.Offers ?? [];
        var found = snapshot.Drivers
            .Select(driver => (Driver: driver, Offer: offers.Where(offer => Fits(offer, driver)).MaxBy(offer => offer.Date)))
            // Los que no llevan controlador, como los volúmenes, solo interesan si Windows tiene uno para ellos.
            .Where(item => item.Driver.Provider.Length > 0 || item.Offer is not null)
            .GroupBy(item => (item.Driver.Class.ToUpperInvariant(), item.Driver.Provider.ToUpperInvariant(), item.Driver.Version, item.Offer))
            .Select(group => (Row: Describe([.. group.Select(item => item.Driver)], group.Key.Offer, snapshot, computer), Class: group.Key.Item1))
            .OrderByDescending(item => item.Row.IsOffered)
            .ThenBy(item => Array.IndexOf(Order, item.Class) is >= 0 and var place ? place : Order.Length)
            .ThenBy(item => item.Row.Device, StringComparer.CurrentCulture)
            .Select(item => item.Row);
        return new([.. found], computer, DescribeNotice(snapshot, offers));
    }

    public string ToText()
    {
        var text = new StringBuilder();
        foreach (var row in Rows)
        {
            text.AppendLine(row.Detail);
        }

        return text.AppendLine(Limits).ToString();
    }

    private static bool Fits(OfferedDriver offer, InstalledDriver driver) =>
        offer.HardwareIds.Any(id => driver.HardwareIds.Contains(id, StringComparer.OrdinalIgnoreCase));

    private static DriverRow Describe(IReadOnlyList<InstalledDriver> drivers, OfferedDriver? offer, DriverSnapshot snapshot, DriverPage? computer)
    {
        var driver = drivers.OrderBy(item => item.Device.Length == 0).First();
        var names = drivers.Select(item => Clean(item.Device, Tr("Dispositivo sin nombre"))).ToList();
        var maker = Clean(driver.Provider, "—");
        var isMicrosoft = driver.Provider.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
        var kind = DeviceReport.DescribeClass(driver.Class);
        var version = Clean(driver.Version, "—");
        var state = snapshot.Offers is null ? Tr("Sin comprobar")
            : offer is null ? Tr("Windows no ofrece otro")
            : driver.Version.Length == 0 ? Tr("Windows ofrece uno")
            : offer.Date > driver.Date ? Tr("Hay uno más nuevo")
            : Tr("Windows ofrece otro");
        var page = isMicrosoft && offer is null ? null : DriverPages.ForComponent(driver.Provider, driver.HardwareIds) ?? (IsPhysical(driver) ? computer : null);

        var text = new StringBuilder();
        text.AppendLine($"{names[0]} · {kind}");
        text.AppendLine(Tr($"Instalado: versión {version}{DescribePublic(driver)}, de {maker}, con fecha {FormatDate(driver.Date)}{(driver.Date?.Year < 2010 && !isMicrosoft ? Tr(". Algunos fabricantes ponen a propósito una fecha antigua: no significa que sea viejo") : "")}."));
        text.AppendLine(offer is null
            ? $"{state}{(snapshot.Offers is not null && snapshot.LastSearch is { } search ? Tr($", según su búsqueda del {search:yyyy-MM-dd HH:mm}") : "")}."
            : Tr($"{state}: {Clean(offer.Title, Tr("sin nombre"))}, con fecha {FormatDate(offer.Date)}. Se instala desde Windows Update; si no aparece ahí, mira en Opciones avanzadas, Actualizaciones opcionales."));
        if (isMicrosoft && offer is null)
        {
            text.AppendLine(Tr("Es de Microsoft y se actualiza con Windows: no hay que buscarlo aparte."));
        }
        else if (page is not null)
        {
            text.AppendLine(Tr($"Página oficial: {page.Maker}, {page.Address.AbsoluteUri}"));
        }

        if (names.Count > 1)
        {
            text.AppendLine(Tr($"Lo usan {names.Count} dispositivos: {string.Join(", ", names.Distinct())}."));
        }

        return new(names.Count > 1 ? Tr($"{names[0]} y {names.Count - 1} más") : names[0], kind, maker, version, FormatDate(driver.Date), state,
            offer is not null, isMicrosoft, text.ToString(), page);
    }

    // Los virtuales, como los de Xbox, no son cosa del fabricante del equipo.
    private static bool IsPhysical(InstalledDriver driver) => driver.HardwareIds.Any(id =>
        Buses.Any(bus => id.StartsWith(bus, StringComparison.OrdinalIgnoreCase)));

    // NVIDIA numera sus descargas con las cinco últimas cifras: 32.0.16.2147 es la 621.47. Comprobado con su propia herramienta.
    private static string DescribePublic(InstalledDriver driver)
    {
        var digits = string.Concat(driver.Version.Where(char.IsAsciiDigit));
        return driver.Class.Equals("DISPLAY", StringComparison.OrdinalIgnoreCase) && driver.Provider.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase) && digits.Length >= 8
            ? Tr($" (en la página de NVIDIA, {digits[^5..^2]}.{digits[^2..]})")
            : "";
    }

    private static string DescribeNotice(DriverSnapshot snapshot, IReadOnlyList<OfferedDriver> offers)
    {
        var parts = new List<string>();
        if (snapshot.Offers is null)
        {
            parts.Add(Tr($"No se puede consultar a Windows Update: {LineFormatter.ToSingleLine(snapshot.Problem)}"));
        }
        else if (snapshot.LastSearch is not { } search)
        {
            parts.Add(Tr("No consta que Windows Update haya buscado nunca: ábrelo y pulsa Buscar actualizaciones."));
        }
        else if (snapshot.Time - search > OldSearch)
        {
            parts.Add(Tr($"La última búsqueda de Windows Update es del {FormatDate(search)}: ábrelo y busca de nuevo para tener datos recientes."));
        }

        var absent = offers.Where(offer => !snapshot.Drivers.Any(driver => Fits(offer, driver))).Select(offer => Clean(offer.Title, Tr("sin nombre"))).ToList();
        if (absent.Count > 0)
        {
            parts.Add(Tr($"Windows ofrece además {(absent.Count == 1 ? Tr("un controlador") : Tr($"{absent.Count} controladores"))} para algo que ahora no está conectado: {string.Join("; ", absent)}. No le falta nada a este equipo."));
        }

        return string.Join(Environment.NewLine, parts);
    }

    private static string FormatDate(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? Tr("desconocida");

    private static string Clean(string text, string missing) => LineFormatter.ToSingleLine(text) is { Length: > 0 } clean ? clean : missing;
}
