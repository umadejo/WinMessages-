using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Estado de la red. Cada toma se compara con la anterior.</summary>
public sealed class NetworkPanel(INetworkReader reader) : SnapshotPanel<NetworkSnapshot>(reader.Read, snapshot => snapshot.Time, Tr("la red"))
{
    private NetworkReport? report;

    public IReadOnlyList<NetworkSection> Sections => report?.Sections ?? [];

    /// <summary>Lo que se sale de lo normal, una cosa por línea. Vacío si no hay nada.</summary>
    public string Warnings => report is null ? "" : string.Join(Environment.NewLine, report.Warnings.Select(warning => $"• {warning}"));

    /// <summary>Puerta de enlace de la primera conexión que tenga una, o vacío.</summary>
    public string Gateway => Snapshot?.Adapters.SelectMany(adapter => adapter.Gateways).FirstOrDefault() ?? "";

    public override string Text => report?.ToText() ?? "";

    protected override string Show(NetworkSnapshot next, NetworkSnapshot? previous)
    {
        report = NetworkReport.Create(next, previous);
        return (previous is null ? "" : Tr($" · Cambios desde las {previous.Time:HH:mm:ss}"))
            + (report.Warnings.Count == 0 ? Tr(" · Nada fuera de lo normal") : "");
    }
}
