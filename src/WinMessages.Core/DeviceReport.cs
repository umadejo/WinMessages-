using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <summary>Dispositivo al que Windows ha puesto un aviso.</summary>
/// <param name="Class">Tipo de dispositivo según Windows, como <c>Net</c> o <c>Display</c>.</param>
public sealed record DeviceProblem(string Name, string Class, string Manufacturer, int Code);

/// <param name="Total">Dispositivos revisados, con aviso o sin él.</param>
public sealed record DeviceSnapshot(DateTime Time, int Total, IReadOnlyList<DeviceProblem> Problems);

/// <summary>Dispositivo tal como se muestra.</summary>
public sealed record DeviceRow(string Title, string Kind, string Code, string Attention, string Meaning, string Check, bool IsWarning);

/// <summary>Explica los dispositivos con aviso, con las averías primero.</summary>
public sealed record DeviceReport(IReadOnlyList<DeviceRow> Rows)
{
    public static DeviceReport Create(DeviceSnapshot snapshot) => new(
        [.. snapshot.Problems
            .Select(problem => (Problem: problem, Known: DeviceCodes.Find(problem.Code)))
            .OrderBy(item => item.Known?.Attention switch { Attention.Normal => 2, Attention.Depends => 1, _ => 0 })
            .ThenBy(item => item.Problem.Name, StringComparer.CurrentCulture)
            .Select(item => Describe(item.Problem, item.Known))]);

    public string ToText()
    {
        var text = new StringBuilder();
        foreach (var row in Rows)
        {
            text.AppendLine(row.Title).AppendLine($"  {row.Kind}").AppendLine($"  {row.Code}").AppendLine($"  {row.Attention}")
                .AppendLine($"  {row.Meaning}").AppendLine($"  {row.Check}").AppendLine();
        }

        return Rows.Count > 0 ? text.AppendLine(Tr($"Fuente: {DeviceCodes.Source}")).ToString() : Tr("Ningún dispositivo con aviso.");
    }

    private static DeviceRow Describe(DeviceProblem problem, DeviceCode? known)
    {
        string[] kind = [DescribeClass(problem.Class), LineFormatter.ToSingleLine(problem.Manufacturer)];
        var name = LineFormatter.ToSingleLine(problem.Name);
        var code = Tr($"Código {problem.Code.ToString(CultureInfo.InvariantCulture)}");
        return new DeviceRow(
            name.Length > 0 ? name : Tr("Dispositivo sin nombre"),
            string.Join(" · ", kind.Where(part => part.Length > 0)),
            known is null ? code : $"{code} ({known.Name})",
            (known?.Attention ?? Attention.Review) switch
            {
                Attention.Normal => Tr("No es una avería."),
                Attention.Depends => Tr("Depende del caso."),
                _ => Tr("Conviene revisarlo."),
            },
            known?.Meaning ?? Tr("Windows ha marcado un problema que este programa no conoce."),
            known?.Check ?? Tr("Búscalo por su código en el Administrador de dispositivos (devmgmt.msc)."),
            known?.Attention != Attention.Normal);
    }

    internal static string DescribeClass(string name) => name.ToUpperInvariant() switch
    {
        "" => Tr("Tipo desconocido"),
        "DISPLAY" => Tr("Tarjeta gráfica"),
        "MONITOR" => "Monitor",
        "NET" => Tr("Red"),
        "BLUETOOTH" => "Bluetooth",
        "MEDIA" or "AUDIOENDPOINT" => Tr("Sonido"),
        "CAMERA" or "IMAGE" => Tr("Cámara o escáner"),
        "DISKDRIVE" => Tr("Disco"),
        "SCSIADAPTER" or "HDC" => Tr("Controladora de discos"),
        "USB" or "USBDEVICE" => "USB",
        "HIDCLASS" => Tr("Dispositivo de entrada"),
        "KEYBOARD" => Tr("Teclado"),
        "MOUSE" => Tr("Ratón"),
        "PRINTER" or "PRINTQUEUE" => Tr("Impresora"),
        "PROCESSOR" => Tr("Procesador"),
        "FIRMWARE" => "Firmware",
        "SYSTEM" => Tr("Sistema"),
        "BATTERY" => Tr("Batería"),
        "BIOMETRIC" => Tr("Lector biométrico"),
        "SOFTWARECOMPONENT" => Tr("Complemento"),
        "AUDIOPROCESSINGOBJECT" => Tr("Efectos de sonido"),
        "PORTS" => Tr("Puerto serie o paralelo"),
        _ => LineFormatter.ToSingleLine(name),
    };
}
