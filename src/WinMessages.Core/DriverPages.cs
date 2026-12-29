namespace WinMessages.Core;

/// <summary>Página oficial de un fabricante para buscar controladores.</summary>
public sealed record DriverPage(string Maker, Uri Spanish, Uri English)
{
    public Uri Address => Languages.Current == Languages.Spanish ? Spanish : English;
}

/// <summary>Páginas oficiales, comprobadas una a una. La dirección nunca sale de los datos del equipo: solo de esta lista.</summary>
public static class DriverPages
{
    private static readonly (DriverPage Page, string[] Names, string[] Ids)[] Components =
    [
        (Page("NVIDIA", "https://www.nvidia.com/es-es/drivers/", "https://www.nvidia.com/en-us/drivers/"), ["NVIDIA"], ["VEN_10DE", "VID_0955"]),
        (Page("AMD", "https://www.amd.com/es/support/download/drivers.html", "https://www.amd.com/en/support/download/drivers.html"), ["AMD", "Advanced Micro Devices", "ATI Technologies"], ["VEN_1002", "VEN_1022"]),
        (Page("Intel", "https://www.intel.com/content/www/us/en/download-center/home.html"), ["Intel"], ["VEN_8086", "VID_8087", "VEN_INTC"]),
        (Page("Realtek", "https://www.realtek.com/Download/Index"), ["Realtek"], ["VEN_10EC", "VID_0BDA"]),
        (Page("Broadcom", "https://www.broadcom.com/support/download-search"), ["Broadcom"], ["VEN_14E4", "VID_0A5C"]),
        (Page("Samsung", "https://semiconductor.samsung.com/consumer-storage/support/tools/"), ["Samsung"], ["VEN_144D"]),
        (Page("Logitech", "https://support.logi.com/hc/es", "https://support.logi.com/hc/en-us"), ["Logitech"], ["VID_046D"]),
        (Page("Corsair", "https://www.corsair.com/es/es/s/downloads", "https://www.corsair.com/us/en/s/downloads"), ["Corsair"], ["VID_1B1C"]),
        (Page("HyperX", "https://hyperx.com/pages/ngenuity"), ["HyperX"], []),
        (Page("Razer", "https://www.razer.com/synapse"), ["Razer"], ["VID_1532"]),
        (Page("SteelSeries", "https://steelseries.com/gg"), ["SteelSeries"], ["VID_1038"]),
        (Page("Creative", "https://support.creative.com/"), ["Creative"], ["VEN_1102", "VID_041E"]),
        (Page("Wacom", "https://www.wacom.com/es-es/support/product-support/drivers", "https://www.wacom.com/en-us/support/product-support/drivers"), ["Wacom"], ["VID_056A"]),
        (Page("TP-Link", "https://www.tp-link.com/es/support/download/", "https://www.tp-link.com/en/support/download/"), ["TP-Link"], ["VID_2357"]),
        (Page("Epson", "https://www.epson.es/es_ES/support", "https://www.epson.eu/en_EU/support"), ["Epson", "Seiko Epson"], ["VID_04B8"]),
        (Page("Brother", "https://support.brother.com/"), ["Brother"], ["VID_04F9"]),
    ];

    private static readonly (DriverPage Page, string[] Names)[] Computers =
    [
        (Page("ASUS", "https://www.asus.com/es/support/download-center/", "https://www.asus.com/support/download-center/"), ["ASUS"]),
        (Page("MSI", "https://www.msi.com/support"), ["Micro-Star", "MSI"]),
        (Page("Gigabyte", "https://www.gigabyte.com/"), ["Gigabyte"]),
        (Page("ASRock", "https://www.asrock.com/support/index.asp"), ["ASRock"]),
        (Page("Dell", "https://www.dell.com/support/contents/es-es/article/product-support/self-support-knowledgebase/software-and-downloads/download-center/drivers-and-downloads/drivers-help"), ["Dell", "Alienware"]),
        (Page("HP", "https://support.hp.com/es-es/drivers", "https://support.hp.com/us-en/drivers"), ["HP", "Hewlett-Packard"]),
        (Page("Lenovo", "https://support.lenovo.com/es/es/solutions/ht117260"), ["Lenovo"]),
        (Page("Acer", "https://www.acer.com/us-en/support/drivers-and-manuals"), ["Acer", "Gateway", "Packard Bell"]),
        (Page("Dynabook", "https://support.dynabook.com/"), ["Dynabook", "Toshiba"]),
        (Page("Huawei", "https://consumer.huawei.com/es/support/", "https://consumer.huawei.com/en/support/"), ["Huawei"]),
    ];

    public static IEnumerable<DriverPage> All => Components.Select(item => item.Page).Concat(Computers.Select(item => item.Page));

    /// <summary>Por quien firma el controlador o, si no se conoce, por el fabricante que lleva el identificador del dispositivo.</summary>
    public static DriverPage? ForComponent(string provider, IEnumerable<string> hardwareIds)
    {
        var known = Components.FirstOrDefault(item => item.Names.Any(name => IsMaker(provider, name))).Page;
        return known ?? hardwareIds
            .Select(id => Components.FirstOrDefault(item => item.Ids.Any(part => HasId(id, part))).Page)
            .FirstOrDefault(page => page is not null);
    }

    /// <summary>Fabricante del equipo o, si es montado por piezas, de la placa.</summary>
    public static DriverPage? ForComputer(params IEnumerable<string> makers) =>
        makers.Select(maker => Computers.FirstOrDefault(item => item.Names.Any(name => IsMaker(maker, name))).Page).FirstOrDefault(page => page is not null);

    // El nombre entero o seguido de otra cosa: «Intel(R)» sí, «Intelbras» no.
    private static bool IsMaker(string text, string name) =>
        text.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (text.Length == name.Length || !char.IsLetterOrDigit(text[name.Length]))
        || name == "ASUS" && text.StartsWith("ASUSTeK", StringComparison.OrdinalIgnoreCase);

    // PCI\VEN_10DE&DEV_… : el número no puede ser el principio de otro más largo.
    private static bool HasId(string id, string part)
    {
        var start = id.IndexOf(part, StringComparison.OrdinalIgnoreCase);
        var end = start + part.Length;
        return start > 0 && (id[start - 1] is '\\' or '&') && (end == id.Length || !char.IsLetterOrDigit(id[end]));
    }

    // Sin dirección en inglés, solo hay una o la inglesa no se ha podido comprobar (Dell y Lenovo).
    private static DriverPage Page(string maker, string address, string? english = null) => new(maker, new Uri(address), new Uri(english ?? address));
}
