using System.Globalization;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Pregunta a Windows qué controladores hay y cuáles ofrece Windows Update.</summary>
public interface IDriverReader
{
    DriverSnapshot Read();
}

public sealed class DriverReader : IDriverReader
{
    private const string Scope = @"root\cimv2";

    public DriverSnapshot Read()
    {
        var time = DateTime.Now;
        var ids = Task.Run(ReadHardwareIds);
        var updates = Task.Run(ReadUpdates);
        var makers = Task.Run(ReadMakers);
        var drivers = WmiReader.Query(
            Scope,
            "SELECT DeviceID, DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver",
            item => (
                Id: item("DeviceID") as string ?? "",
                Driver: new InstalledDriver(
                    item("DeviceName") as string ?? "",
                    item("DeviceClass") as string ?? "",
                    item("DriverProviderName") as string ?? "",
                    item("DriverVersion") as string ?? "",
                    ParseDate(item("DriverDate") as string),
                    [])));

        var known = ids.GetAwaiter().GetResult();
        var (offers, lastSearch, problem) = updates.GetAwaiter().GetResult();
        return new(
            time,
            [.. drivers.Select(item => known.TryGetValue(item.Id, out var device)
                ? item.Driver with { HardwareIds = device.Ids, Device = item.Driver.Device.Length > 0 ? item.Driver.Device : device.Name }
                : item.Driver)],
            offers, lastSearch, problem, makers.GetAwaiter().GetResult());
    }

    private static (List<OfferedDriver>? Offers, DateTime? LastSearch, string Problem) ReadUpdates()
    {
        try
        {
            var (offers, lastSearch) = UpdateReader.Read();
            return (offers, lastSearch, "");
        }
        catch (Exception error)
        {
            // Lo instalado sigue siendo útil. Windows Update puede estar desactivado.
            return (null, null, $"{error.GetType().Name}: {error.Message}");
        }
    }

    private static Dictionary<string, (string Name, string[] Ids)> ReadHardwareIds() => WmiReader.Query(
        Scope,
        "SELECT DeviceID, Name, HardwareID, CompatibleID FROM Win32_PnPEntity",
        item => (
            Id: item("DeviceID") as string ?? "",
            Name: item("Name") as string ?? "",
            Ids: (string[])[.. item("HardwareID") as string[] ?? [], .. item("CompatibleID") as string[] ?? []]))
        .DistinctBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(item => item.Id, item => (item.Name, item.Ids), StringComparer.OrdinalIgnoreCase);

    // Un equipo montado por piezas no tiene fabricante, pero su placa sí.
    private static List<string> ReadMakers()
    {
        try
        {
            return
            [
                .. WmiReader.Query(Scope, "SELECT Manufacturer FROM Win32_ComputerSystem", item => item("Manufacturer") as string ?? ""),
                .. WmiReader.Query(Scope, "SELECT Manufacturer FROM Win32_BaseBoard", item => item("Manufacturer") as string ?? ""),
            ];
        }
        catch (Exception)
        {
            return [];
        }
    }

    // WMI da la fecha como 20260115000000.000000+000. La hora no significa nada.
    private static DateTime? ParseDate(string? text) =>
        text is { Length: >= 8 } && DateTime.TryParseExact(text.AsSpan(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}
