using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <param name="Change">Diferencia con la toma anterior, o vacío.</param>
public sealed record NetworkRow(string Name, string Value, string Change = "", bool IsWarning = false);

public sealed record NetworkSection(string Title, IReadOnlyList<NetworkRow> Rows);

/// <summary>Convierte una toma de red en texto, la compara con la anterior y señala lo que se sale de lo normal.</summary>
public sealed record NetworkReport(IReadOnlyList<string> Warnings, IReadOnlyList<NetworkSection> Sections)
{
    // Umbrales orientativos: Windows no define cuánto es demasiado.
    private const double MaxResent = 0.02;
    private const double MaxErrors = 0.001;
    private const double MaxDiscards = 0.01;

    // Con menos paquetes, un porcentaje no dice nada.
    private const long MinPackets = 1000;

    // Una trama normal son 1500 bytes de datos y la cabecera; algunos controladores la cuentan.
    private const int MaxNormalFrame = 1522;
    private const int NormalMtu = 1500;

    // El mínimo que exige IPv6.
    private const int MinMtu = 1280;

    public static NetworkReport Create(NetworkSnapshot current, NetworkSnapshot? previous = null)
    {
        var warnings = new List<string>();
        List<NetworkSection> sections = [General(current, previous, warnings)];

        // Con otra conexión en marcha, un adaptador sin dirección suele ser virtual y no merece un aviso.
        var isOffline = current.Adapters.All(item => item.Gateways.Count == 0);
        foreach (var adapter in current.Adapters.OrderByDescending(item => item.Gateways.Count > 0))
        {
            sections.Add(Adapter(adapter, previous?.Adapters.FirstOrDefault(item => item.Id == adapter.Id), isOffline, warnings));
        }

        return new NetworkReport(warnings, sections);
    }

    /// <summary>Texto para copiar.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        foreach (var warning in Warnings)
        {
            text.AppendLine(Tr($"Revisar: {warning}"));
        }

        foreach (var section in Sections)
        {
            text.AppendLine(text.Length > 0 ? Environment.NewLine + section.Title : section.Title);
            foreach (var row in section.Rows)
            {
                text.AppendLine($"  {row.Name}: {row.Value}{(row.Change.Length > 0 ? $" ({row.Change})" : "")}");
            }
        }

        return text.ToString();
    }

    private static NetworkSection General(NetworkSnapshot current, NetworkSnapshot? previous, List<string> warnings)
    {
        List<NetworkRow> rows = [Text(Tr("Nombre"), current.Computer, previous?.Computer)];
        if (current.Adapters.Count == 0)
        {
            rows.Add(new(Tr("Adaptadores"), Tr("Ninguno conectado"), IsWarning: true));
            warnings.Add(Tr("No hay ningún adaptador de red conectado."));
        }

        if (current.Tcp is { } tcp)
        {
            var (warns, isRecent) = IsHigh(tcp.Resent, tcp.Sent, previous?.Tcp?.Resent, previous?.Tcp?.Sent, MaxResent);
            rows.Add(new(Tr("Paquetes TCP enviados"), Number(tcp.Sent), Difference(tcp.Sent, previous?.Tcp?.Sent)));
            rows.Add(new(Tr("Paquetes TCP reenviados"), WithShare(tcp.Resent, tcp.Sent), Difference(tcp.Resent, previous?.Tcp?.Resent), warns));
            if (warns)
            {
                warnings.Add(Tr($"Se reenvían muchos paquetes TCP{Since(isRecent)}: es señal de que algunos se pierden por el camino."));
            }
        }

        if (current.Window is { } window)
        {
            var warns = window != TcpWindow.Normal;
            rows.Add(Text(Tr("Ventana TCP (ajuste automático)"), window.ToString(), previous?.Window?.ToString(), warns));
            if (warns)
            {
                warnings.Add(window switch
                {
                    TcpWindow.Disabled => Tr("El ajuste automático de la ventana TCP está desactivado, y lo normal es Normal. Puede limitar la velocidad de descarga, sobre todo con servidores lejanos."),
                    TcpWindow.Experimental => Tr("La ventana TCP está en Experimental, que es para pruebas extremas. Lo normal es Normal."),
                    _ => Tr($"La ventana TCP está en {window}, y lo normal es Normal. Puede limitar la velocidad de descarga, sobre todo con servidores lejanos."),
                });
            }
        }

        rows.AddRange(current.Problems.Select(problem => new NetworkRow(Tr("Sin leer"), problem)));
        return new NetworkSection(Tr("Este equipo"), rows);
    }

    private static NetworkSection Adapter(NetworkAdapter now, NetworkAdapter? before, bool isOffline, List<string> warnings)
    {
        List<NetworkRow> rows = [new(Tr("Adaptador"), $"{now.Description} ({now.Kind})")];

        // Windows se asigna una dirección 169.254 cuando no recibe otra.
        var isUnassigned = now.Addresses.Any(item => item.IsV4) && now.Addresses.Where(item => item.IsV4).All(item => IsAutomatic(item.Address));
        rows.Add(Text(Tr("Dirección IPv4"), Addresses(now, isV4: true), before is null ? null : Addresses(before, isV4: true), isUnassigned && isOffline));
        if (isUnassigned)
        {
            rows.Add(new(Tr("Nota"), Tr("La dirección 169.254 la ha puesto Windows, porque el adaptador no ha recibido ninguna de la red.")));
        }

        rows.Add(Text(Tr("Máscara"), Masks(now), before is null ? null : Masks(before)));
        rows.Add(Text(Tr("Puerta de enlace"), List(now.Gateways), before is null ? null : List(before.Gateways)));
        rows.Add(Text(Tr("Servidores DNS"), List(now.DnsServers), before is null ? null : List(before.DnsServers)));
        rows.Add(Text("DHCP", Dhcp(now), before is null ? null : Dhcp(before)));
        rows.Add(Text(Tr("Direcciones IPv6"), Addresses(now, isV4: false), before is null ? null : Addresses(before, isV4: false)));
        rows.Add(Text(Tr("Dirección física (MAC)"), now.PhysicalAddress.Length > 0 ? now.PhysicalAddress : Tr("No tiene"), before?.PhysicalAddress));
        rows.Add(Text(Tr("Velocidad"), Speed(now.Speed), before is null ? null : Speed(before.Speed)));
        if (isUnassigned && isOffline)
        {
            warnings.Add(Tr($"{now.Name}: no ha recibido dirección de la red. La que empieza por 169.254 se la ha puesto Windows."));
        }

        AddSizes(rows, now, before, warnings);
        AddCounters(rows, now, before, warnings);
        return new NetworkSection(now.Name, rows);
    }

    private static void AddSizes(List<NetworkRow> rows, NetworkAdapter now, NetworkAdapter? before, List<string> warnings)
    {
        var hasJumbo = now.JumboPacket > MaxNormalFrame;
        var isSmall = now.Mtu < MinMtu;
        var isMismatched = now.JumboPacket is not null && now.Mtu is not null && hasJumbo != now.Mtu > NormalMtu;
        rows.Add(Text(Tr("Tamaño máximo (MTU)"), Size(now.Mtu), before is null ? null : Size(before.Mtu), isSmall || isMismatched));
        rows.Add(Text(Tr("Jumbo frames"), Jumbo(now), before is null ? null : Jumbo(before), isMismatched));
        if (isSmall)
        {
            warnings.Add(Tr($"{now.Name}: el tamaño máximo (MTU) es menor de {MinMtu} bytes, el mínimo para IPv6."));
        }

        if (isMismatched)
        {
            warnings.Add(hasJumbo
                ? Tr($"{now.Name}: los jumbo frames están activados en el adaptador, pero Windows usa un tamaño máximo (MTU) de {now.Mtu}.")
                : Tr($"{now.Name}: Windows usa un tamaño máximo (MTU) de {now.Mtu}, pero los jumbo frames están desactivados en el adaptador."));
        }
        else if (hasJumbo)
        {
            rows.Add(new(Tr("Nota"), Tr("Los jumbo frames solo funcionan si los admiten todos los equipos de esa red, también el router o switch.")));
        }
    }

    private static void AddCounters(List<NetworkRow> rows, NetworkAdapter now, NetworkAdapter? before, List<string> warnings)
    {
        if (now.Counters is not { } count)
        {
            rows.Add(new(Tr("Paquetes"), Tr("No se pueden leer")));
            return;
        }

        var old = before?.Counters;
        rows.Add(new(Tr("Paquetes recibidos"), Number(count.PacketsReceived), Difference(count.PacketsReceived, old?.PacketsReceived)));
        rows.Add(new(Tr("Paquetes enviados"), Number(count.PacketsSent), Difference(count.PacketsSent, old?.PacketsSent)));
        Add(Tr("Recibidos con error"), count.ReceivedErrors, old?.ReceivedErrors, count.PacketsReceived, old?.PacketsReceived, MaxErrors,
            Tr("llegan paquetes con errores. Suele apuntar al cable, al puerto o a la señal wifi"));
        Add(Tr("Enviados con error"), count.SentErrors, old?.SentErrors, count.PacketsSent, old?.PacketsSent, MaxErrors,
            Tr("hay errores al enviar. Suele apuntar al cable, al puerto o al controlador del adaptador"));
        Add(Tr("Recibidos y descartados"), count.ReceivedDiscards, old?.ReceivedDiscards, count.PacketsReceived, old?.PacketsReceived, MaxDiscards,
            Tr("se descartan muchos paquetes recibidos"));
        Add(Tr("Descartados al enviar"), count.SentDiscards, old?.SentDiscards, count.PacketsSent, old?.PacketsSent, MaxDiscards,
            Tr("se descartan muchos paquetes al enviar"));

        void Add(string name, long value, long? oldValue, long total, long? oldTotal, double limit, string warning)
        {
            // Los paquetes malos no entran en el total de los buenos.
            var (warns, isRecent) = IsHigh(value, total + value, oldValue, oldTotal + oldValue, limit);
            rows.Add(new(name, WithShare(value, total + value), Difference(value, oldValue), warns));
            if (warns)
            {
                warnings.Add($"{now.Name}: {warning}{Since(isRecent)}.");
            }
        }
    }

    // Si hay tráfico suficiente desde la toma anterior, cuenta lo de ahora y no lo que pasó hace días.
    private static (bool IsHigh, bool IsRecent) IsHigh(long part, long total, long? oldPart, long? oldTotal, double limit) =>
        oldPart is { } before && oldTotal is { } start && part >= before && total - start >= MinPackets
            ? (IsOver(part - before, total - start, limit), true)
            : (total >= MinPackets && IsOver(part, total, limit), false);

    private static bool IsOver(long part, long total, double limit) => part > total * limit;

    private static string Since(bool isRecent) => isRecent ? Tr(" desde la toma anterior") : Tr(" desde que arrancó el equipo o el adaptador");

    private static NetworkRow Text(string name, string value, string? old, bool isWarning = false) =>
        new(name, value, old is null || old == value ? "" : Tr($"antes: {(old.Length > 0 ? old : Tr("nada"))}"), isWarning);

    // Un contador que baja es que ha vuelto a empezar.
    private static string Difference(long value, long? old) => old switch
    {
        null => "",
        _ when value < old => Tr("ha vuelto a empezar"),
        _ when value == old => Tr("sin cambios"),
        _ => $"+{Number(value - old.Value)}",
    };

    private static string Number(long value) => value.ToString("N0", Languages.Current.Culture);

    private static string WithShare(long part, long total) => part == 0 || total <= 0
        ? Number(part)
        : part < total * 0.0001
            ? Tr($"{Number(part)} (menos del {0.01.ToString("0.##", Languages.Current.Culture)} %)")
            : $"{Number(part)} ({(100.0 * part / total).ToString("0.##", Languages.Current.Culture)} %)";

    private static string List(IReadOnlyList<string> items) => items.Count > 0 ? string.Join(", ", items) : Tr("No tiene");

    private static string Addresses(NetworkAdapter adapter, bool isV4) => List(
        [.. adapter.Addresses.Where(item => item.IsV4 == isV4).Select(item => isV4 ? item.Address : $"{item.Address}/{item.Mask}")]);

    private static string Masks(NetworkAdapter adapter) => List([.. adapter.Addresses.Where(item => item.IsV4).Select(item => item.Mask)]);

    private static bool IsAutomatic(string address) => address.StartsWith("169.254.", StringComparison.Ordinal);

    private static string Dhcp(NetworkAdapter adapter) => adapter.UsesDhcp switch
    {
        null => Tr("No se conoce"),
        false => Tr("No: dirección fija"),
        true => adapter.DhcpServers.Count > 0 ? Tr($"Sí, de {List(adapter.DhcpServers)}") : Tr("Sí"),
    };

    private static string Speed(long? bits) => bits switch
    {
        null => Tr("No se conoce"),
        >= 1_000_000_000 and var speed => $"{(speed / 1e9).ToString("0.##", Languages.Current.Culture)} Gbps",
        { } speed => $"{(speed / 1e6).ToString("0.##", Languages.Current.Culture)} Mbps",
    };

    private static string Size(int? bytes) => bytes is null ? Tr("No se conoce") : $"{bytes} bytes";

    private static string Jumbo(NetworkAdapter adapter) => adapter.JumboPacket switch
    {
        null => Tr("Este adaptador no tiene ese ajuste"),
        > MaxNormalFrame => Tr($"Activados ({adapter.JumboPacket} bytes)"),
        _ => Tr("Desactivados"),
    };
}
