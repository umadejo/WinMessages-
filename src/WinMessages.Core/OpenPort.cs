namespace WinMessages.Core;

/// <summary>Puerto que espera conexiones, con el programa que lo tiene. Junta sus entradas de IPv4 e IPv6.</summary>
/// <param name="InUse">Conexiones en curso, o <c>null</c> en UDP, que no tiene conexiones.</param>
/// <param name="IsLocal">Solo admite conexiones de este mismo equipo.</param>
/// <param name="Rule">Lo que hacen las reglas de WinMessages con ese puerto.</param>
public sealed record OpenPort(int Port, bool IsTcp, string Program, string Path, int? InUse, bool IsLocal, string Rule = "")
{
    public string Protocol => IsTcp ? "TCP" : "UDP";

    public string State => (IsLocal ? Tr("Solo para este equipo") : Tr("Abierto")) + InUse switch
    {
        null => "",
        0 => Tr(", sin uso ahora"),
        1 => Tr(", en uso: 1 conexión"),
        _ => Tr($", en uso: {InUse} conexiones"),
    };

    /// <summary>Para ordenar la columna.</summary>
    public int Order => InUse ?? -1;

    public static IReadOnlyList<OpenPort> Create(ConnectionSnapshot snapshot, IReadOnlyList<OwnRule> rules)
    {
        var rows = ConnectionReport.Create(snapshot);
        var active = rows.Where(row => row.Connection is { IsTcp: true, State: not TcpState.Listening }).ToLookup(row => (row.LocalPortNumber, row.ProcessId));
        return
        [
            .. rows.Where(row => row.Matches(ConnectionFilter.Open, ""))
                .GroupBy(row => (row.LocalPortNumber, row.Connection.IsTcp, row.Program, row.Path))
                .Select(group => new OpenPort(
                    group.Key.LocalPortNumber,
                    group.Key.IsTcp,
                    group.Key.Program,
                    group.Key.Path,
                    group.Key.IsTcp ? group.Select(row => row.ProcessId).Distinct().Sum(process => active[(group.Key.LocalPortNumber, process)].Count()) : null,
                    group.All(row => IsLoopback(row.LocalAddress)),
                    Describe(group.Key.LocalPortNumber, group.Key.IsTcp, group.Key.Path, rules)))
                .OrderBy(port => port.Port).ThenBy(port => port.IsTcp ? 0 : 1).ThenBy(port => port.Program, StringComparer.OrdinalIgnoreCase),
        ];
    }

    public static bool IsLoopback(string address) => address.StartsWith("127.", StringComparison.Ordinal) || address == "::1";

    // Si una permite y otra bloquea, gana la que bloquea.
    private static string Describe(int port, bool isTcp, string path, IReadOnlyList<OwnRule> rules)
    {
        var found = rules.Where(rule => rule.IsEnabled && rule.Request.Covers(port, isTcp, path)).OrderBy(rule => rule.Request.Allows).FirstOrDefault()?.Request;
        return found is null ? "" : (found.Allows ? Tr("Permitido") : Tr("Bloqueado")) + (found.IsLocalOnly ? Tr(" a tu red") : Tr(" a todos"));
    }
}
