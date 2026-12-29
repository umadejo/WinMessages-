using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Dispositivos con aviso, como en el Administrador de dispositivos.</summary>
public sealed class DevicePanel(IDeviceReader reader) : SnapshotPanel<DeviceSnapshot>(reader.Read, snapshot => snapshot.Time, Tr("la lista de dispositivos"))
{
    private DeviceReport? report;

    public IReadOnlyList<DeviceRow> Rows => report?.Rows ?? [];

    /// <summary>Qué decir en lugar de la lista cuando no hay avisos.</summary>
    public string Empty => report is { Rows.Count: 0 } ? Tr("Windows no marca ningún problema en los dispositivos conectados.") : "";

    public string Source => DeviceCodes.Source;

    public override string Text => report?.ToText() ?? "";

    protected override string Show(DeviceSnapshot next, DeviceSnapshot? previous)
    {
        report = DeviceReport.Create(next);
        return Tr($" · {next.Total} dispositivos revisados, {next.Problems.Count} con aviso");
    }
}
