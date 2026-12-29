using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <param name="Order">La dirección como número, para ordenar la columna.</param>
public sealed record LanRow(string Address, uint Order, string Name, string PhysicalAddress, string Role, string State, string Detail);

/// <summary>Textos de la búsqueda de dispositivos.</summary>
public sealed record LanReport(IReadOnlyList<LanRow> Rows, string Notice)
{
    public static string Limits =>
        Tr("No se puede saber quién va por wifi y quién por cable: eso solo lo sabe el router. Un dispositivo dormido, apagado o en la wifi de invitados puede no salir.");

    public static LanReport Create(LanSnapshot snapshot)
    {
        var shared = snapshot.Devices.Where(item => item.PhysicalAddress.Length > 0).CountBy(item => item.PhysicalAddress).ToDictionary();
        var notes = new List<string>();
        if (snapshot.Range.IsPartial)
        {
            notes.Add(Tr($"Tu red es muy grande: solo se ha mirado de {LanRange.ToAddress(snapshot.Range.First)} a {LanRange.ToAddress(snapshot.Range.Last)}."));
        }

        if (snapshot.Echoes > 0)
        {
            notes.Add(Tr($"El router contesta en nombre de {snapshot.Echoes} {(snapshot.Echoes == 1 ? Tr("dirección más") : Tr("direcciones más"))}. No se muestran, porque no se puede saber si hay un dispositivo detrás."));
        }

        return new([.. snapshot.Devices.Select(item => CreateRow(item, snapshot.Network, shared.GetValueOrDefault(item.PhysicalAddress)))], string.Join(Environment.NewLine, notes));
    }

    public static string ToText(IEnumerable<LanRow> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendLine(string.Join('\t', row.Address, row.Name, row.PhysicalAddress, row.Role, row.State));
        }

        return text.ToString();
    }

    /// <summary>Muchos móviles se inventan la dirección física. El segundo bit del primer byte lo indica.</summary>
    public static bool IsPrivate(string physicalAddress) =>
        physicalAddress.Length >= 2 && byte.TryParse(physicalAddress.AsSpan(0, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var first) && (first & 2) != 0;

    private static LanRow CreateRow(LanDevice item, LanNetwork network, int sharing)
    {
        var isComputer = item.Address == network.Address;
        var isRouter = item.Address == network.Gateway;
        var isPrivate = IsPrivate(item.PhysicalAddress);
        var state = isComputer ? Tr("Conectado") : item.Answer switch
        {
            LanAnswer.Ping => Tr("Contesta al ping"),
            LanAnswer.Present => Tr("Conectado, sin contestar al ping"),
            _ => Tr("Visto hace poco"),
        };
        var detail = new List<string>();
        if (isComputer)
        {
            detail.Add(Tr("Es este equipo."));
        }
        else if (isRouter)
        {
            detail.Add(Tr("Es la puerta de enlace: normalmente, el router por el que sales a internet. En su página de configuración suele verse quién está en la wifi."));
        }

        if (!isComputer)
        {
            detail.Add(item.Answer switch
            {
                LanAnswer.Ping => Tr("Está conectado y contesta al ping."),
                LanAnswer.Present => Tr("Está conectado, pero no contesta al ping. Es normal en móviles y en equipos con cortafuegos."),
                _ => Tr("Windows lo vio hace poco, pero ahora no se ha podido confirmar: puede haberse ido."),
            });
        }

        if (isPrivate && !isComputer)
        {
            detail.Add(Tr("Su MAC es privada: la elige el propio dispositivo y no dice quién lo fabrica. Es lo habitual en móviles y tabletas, así que no indica un intruso."));
        }

        if (sharing > 1)
        {
            detail.Add(Tr($"Hay {sharing} direcciones con esta misma MAC. Puede ser un equipo con varias IP o un repetidor de wifi con dispositivos detrás."));
        }

        if (item.Name.Length == 0 && !isComputer)
        {
            detail.Add(Tr("La red no da su nombre. Para saber cuál es, compara la MAC con la que sale en los ajustes de tus dispositivos."));
        }

        return new(
            item.Address,
            LanRange.ToNumber(item.Address) ?? 0,
            item.Name.Length > 0 ? item.Name : Tr("(sin nombre)"),
            item.PhysicalAddress.Length > 0 ? item.PhysicalAddress : Tr("(desconocida)"),
            isComputer ? Tr("Este equipo") : isRouter ? "Router" : isPrivate ? Tr("MAC privada") : "",
            state,
            string.Join(' ', detail));
    }
}
