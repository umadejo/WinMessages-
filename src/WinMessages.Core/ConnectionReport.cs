using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <param name="Path">Vacía si Windows no la da: pasa con los programas del sistema si no se es administrador.</param>
/// <param name="Services">Servicios de Windows que se ejecutan dentro.</param>
public sealed record ProcessDetail(string Name, string Path, IReadOnlyList<string> Services);

/// <param name="Processes">Programas en marcha, por su número. <c>null</c> si no se han podido leer.</param>
public sealed record ConnectionSnapshot(DateTime Time, IReadOnlyList<Connection> Connections, IReadOnlyDictionary<int, ProcessDetail>? Processes);

public enum ConnectionFilter
{
    All,

    /// <summary>Puertos que esperan a que alguien se conecte o envíe algo.</summary>
    Open,

    /// <summary>TCP con otro lado, aunque se esté abriendo o cerrando.</summary>
    Active,
}

/// <summary>Puerto en uso tal como se muestra.</summary>
public sealed record ConnectionRow(
    Connection Connection, string Program, string Path, string Protocol, string LocalPort, string RemotePort, string State, string Explanation)
{
    public int ProcessId => Connection.ProcessId;

    public string LocalAddress => Connection.LocalAddress;

    public int LocalPortNumber => Connection.LocalPort;

    public string RemoteAddress => Connection.RemoteAddress;

    public int RemotePortNumber => Connection.RemotePort;

    /// <summary>Un número busca un puerto o un proceso exactos; lo demás, una parte de cualquier texto.</summary>
    public bool Matches(ConnectionFilter filter, string search)
    {
        var isActive = Connection.IsTcp && Connection.State != TcpState.Listening;
        if ((filter == ConnectionFilter.Open && isActive) || (filter == ConnectionFilter.Active && !isActive))
        {
            return false;
        }

        search = search.Trim();
        if (search.Length == 0)
        {
            return true;
        }

        if (search.All(char.IsAsciiDigit))
        {
            return int.TryParse(search, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
                && (number == LocalPortNumber || number == RemotePortNumber || number == ProcessId);
        }

        string[] texts = [Program, Path, Protocol, LocalAddress, LocalPort, RemoteAddress, RemotePort, State];
        return texts.Any(text => text.Contains(search, StringComparison.CurrentCultureIgnoreCase));
    }
}

/// <summary>Explica las conexiones del equipo, ordenadas por programa y con las ya cerradas al final.</summary>
public static class ConnectionReport
{
    // Usos habituales. El puerto no asegura qué programa hay detrás: por eso se dice "normalmente".
    private static readonly PerLanguage<Dictionary<int, string>> KnownPortsTable = new(() => new()
    {
        [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP", [53] = "DNS", [67] = "DHCP", [68] = "DHCP", [80] = "HTTP",
        [110] = "POP3", [123] = "NTP", [135] = "RPC", [137] = "NetBIOS", [138] = "NetBIOS", [139] = "NetBIOS", [143] = "IMAP",
        [443] = "HTTPS", [445] = "SMB", [465] = "SMTPS", [500] = "IPsec", [546] = "DHCPv6", [587] = "SMTP", [993] = "IMAPS", [995] = "POP3S",
        [1433] = "SQL Server", [1900] = "SSDP", [3306] = "MySQL", [3389] = Tr("Escritorio remoto"), [3702] = "WS-Discovery",
        [4500] = "IPsec", [5353] = "mDNS", [5355] = "LLMNR", [5432] = "PostgreSQL",
    });

    private static Dictionary<int, string> KnownPorts => KnownPortsTable.Value;

    public static IReadOnlyList<ConnectionRow> Create(ConnectionSnapshot snapshot) =>
    [
        .. snapshot.Connections
            .Select(connection => Describe(connection, snapshot.Processes))
            .OrderBy(row => row.ProcessId == 0)
            .ThenBy(row => row.Program, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.ProcessId)
            .ThenByDescending(row => row.Protocol, StringComparer.Ordinal)
            .ThenBy(row => row.LocalPortNumber)
            .ThenBy(row => row.LocalAddress, StringComparer.Ordinal),
    ];

    public static string ToText(IEnumerable<ConnectionRow> rows)
    {
        var text = new StringBuilder().AppendLine(Tr("Programa\tPID\tProtocolo\tDirección local\tPuerto local\tEquipo remoto\tPuerto remoto\tEstado"));
        foreach (var row in rows)
        {
            text.AppendLine(string.Join('\t', row.Program, row.ProcessId.ToString(CultureInfo.InvariantCulture), row.Protocol,
                row.LocalAddress, row.LocalPort, row.RemoteAddress, row.RemotePort, row.State));
        }

        return text.ToString();
    }

    private static ConnectionRow Describe(Connection connection, IReadOnlyDictionary<int, ProcessDetail>? processes)
    {
        var process = processes?.GetValueOrDefault(connection.ProcessId);
        var name = LineFormatter.ToSingleLine(process?.Name ?? "");
        var services = string.Join(", ", process?.Services.Select(LineFormatter.ToSingleLine) ?? []);
        var program = connection.ProcessId == 0 ? Tr("(ninguno)")
            : name.Length > 0 ? services.Length > 0 ? $"{name} · {services}" : name
            : processes is null ? Tr("(no se ha podido leer)") : Tr("(programa ya cerrado)");
        var path = LineFormatter.ToSingleLine(process?.Path ?? "");
        var (state, meaning) = DescribeState(connection);

        var explanation = new StringBuilder();
        explanation.Append(connection.ProcessId switch
        {
            0 => Tr("La conexión ya no es de ningún programa. "),
            4 => Tr("Es del propio Windows (System). "),
            _ when path.Length > 0 => $"{path}. ",
            _ => Tr("Windows no da la ruta de este programa; suele pasar con los del sistema si no se es administrador. "),
        });
        if (services.Length > 0)
        {
            explanation.Append(Tr($"Servicios de Windows que hay dentro: {services}. "));
        }

        explanation.Append(meaning);
        var port = connection.RemotePort > 0 && KnownPorts.ContainsKey(connection.RemotePort) ? connection.RemotePort : connection.LocalPort;
        if (KnownPorts.TryGetValue(port, out var use))
        {
            explanation.Append(Tr($" El puerto {port} es normalmente de {use}."));
        }

        return new(connection, program, path, connection.IsTcp ? "TCP" : "UDP", DescribePort(connection.LocalPort), DescribePort(connection.RemotePort), state, explanation.ToString());
    }

    private static string DescribePort(int port) =>
        port == 0 ? "" : KnownPorts.TryGetValue(port, out var use) ? $"{port} ({use})" : port.ToString(CultureInfo.InvariantCulture);

    // Entre paréntesis, el nombre que usa netstat.
    private static (string State, string Meaning) DescribeState(Connection connection)
    {
        if (!connection.IsTcp)
        {
            return (Tr("Abierto"), Tr($"Puede recibir paquetes {DescribeReach(connection.LocalAddress)}. UDP no mantiene conexiones, y este programa no muestra con quién habla."));
        }

        return connection.State switch
        {
            TcpState.Listening => (Tr("Esperando (LISTENING)"), Tr($"Espera conexiones {DescribeReach(connection.LocalAddress)}.")),
            TcpState.Established => (Tr("Conectado (ESTABLISHED)"), IsLocal(connection.RemoteAddress)
                ? Tr("Conexión abierta entre dos programas de este equipo.")
                : Tr("Conexión abierta con otro equipo.")),
            TcpState.SynSent => (Tr("Conectando (SYN_SENT)"), Tr("Ha pedido conexión y espera respuesta. Si se queda así, el otro equipo no contesta.")),
            TcpState.SynReceived => (Tr("Conectando (SYN_RECEIVED)"), Tr("Ha recibido una petición de conexión y la está completando.")),
            TcpState.FinWait1 => (Tr("Cerrando (FIN_WAIT_1)"), Tr("Este equipo ha pedido cerrar y espera que el otro lo confirme.")),
            TcpState.FinWait2 => (Tr("Cerrando (FIN_WAIT_2)"), Tr("Este equipo ya ha cerrado y espera a que cierre el otro.")),
            TcpState.CloseWait => (Tr("Por cerrar (CLOSE_WAIT)"), Tr("El otro equipo ha cerrado y falta que lo haga este programa. Muchas así durante mucho tiempo suelen ser un fallo del programa.")),
            TcpState.Closing => (Tr("Cerrando (CLOSING)"), Tr("Los dos lados están cerrando a la vez.")),
            TcpState.LastAck => (Tr("Cerrando (LAST_ACK)"), Tr("Falta la última confirmación para terminar de cerrar.")),
            TcpState.TimeWait => (Tr("Cerrada (TIME_WAIT)"), Tr("Ya se ha cerrado. Windows la recuerda un rato por si llega algún paquete atrasado: es normal.")),
            TcpState.Closed => (Tr("Cerrada (CLOSED)"), Tr("La conexión está cerrada.")),
            TcpState.DeleteTcb => (Tr("Cerrada (DELETE_TCB)"), Tr("Windows la está eliminando.")),
            _ => (Tr($"Desconocido ({(int)connection.State})"), Tr("Windows da un estado que este programa no conoce.")),
        };
    }

    private static string DescribeReach(string address) =>
        IsLocal(address) ? Tr("solo de este equipo")
        : address is "0.0.0.0" or "::" ? Tr("de otros equipos por cualquier red, si el cortafuegos lo permite")
        : Tr($"de otros equipos que lleguen a la dirección {address}, si el cortafuegos lo permite");

    private static bool IsLocal(string address) =>
        address.StartsWith("127.", StringComparison.Ordinal) || address == "::1" || address.StartsWith("::ffff:127.", StringComparison.Ordinal);
}
