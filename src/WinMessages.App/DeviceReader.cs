using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Pregunta a Windows qué dispositivos tienen un aviso.</summary>
public interface IDeviceReader
{
    DeviceSnapshot Read();
}

public sealed class DeviceReader : IDeviceReader
{
    public DeviceSnapshot Read()
    {
        // Todos, y no solo los que tienen aviso, para poder decir cuántos se han revisado.
        var devices = WmiReader.Query(
            @"root\cimv2",
            "SELECT Name, PNPClass, Manufacturer, ConfigManagerErrorCode FROM Win32_PnPEntity",
            item => new DeviceProblem(
                item("Name") as string ?? "",
                item("PNPClass") as string ?? "",
                item("Manufacturer") as string ?? "",
                Convert.ToInt32(item("ConfigManagerErrorCode") ?? 0)));
        return new DeviceSnapshot(DateTime.Now, devices.Count, [.. devices.Where(device => device.Code != 0)]);
    }
}
