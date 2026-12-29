using System.Management;
using WinMessages.Core;

namespace WinMessages.App;

public interface IAdapterReader
{
    AdapterSnapshot Read();
}

/// <summary>
/// Lee los ajustes de ahorro de las tarjetas de red y cambia uno, aprobado por el usuario. Es el único archivo que los cambia, con la clase de
/// Windows que usa <c>Set-NetAdapterAdvancedProperty</c>. El cambio solo lo hace la copia elevada, tras confirmarlo, y solo en los de la lista.
/// </summary>
public sealed class AdapterStore : IAdapterReader
{
    private const string Scope = @"root\StandardCimv2";
    private const string PropertyClass = "MSFT_NetAdapterAdvancedPropertySettingData";
    private const string ValueColumn = "RegistryValue";
    private const string LabelColumn = "DisplayValue";
    private const string ValidValues = "ValidRegistryValues";
    private const string ValidLabels = "ValidDisplayValues";
    private const uint Wifi = 9;
    private const uint Connected = 1;

    // Una tarjeta tarda unos segundos en volver después de reiniciarse.
    private static readonly TimeSpan ApplyTime = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PutTime = TimeSpan.FromSeconds(30);

    public AdapterSnapshot Read()
    {
        var settings = ReadSettings();
        var canTurnOff = ReadTurnOff();
        var cards = WmiReader.Query(Scope, "SELECT DeviceID, Name, InterfaceDescription, NdisPhysicalMedium, MediaConnectState, PnPDeviceID FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE", get =>
        {
            var id = Guid.TryParse(get("DeviceID") as string, out var found) ? found : Guid.Empty;
            var device = get("PnPDeviceID") as string ?? "";
            return new NetworkCard(
                id,
                get("Name") as string ?? "",
                get("InterfaceDescription") as string ?? "",
                Convert.ToUInt32(get("NdisPhysicalMedium") ?? 0u) == Wifi,
                Convert.ToUInt32(get("MediaConnectState") ?? 0u) == Connected,
                device.Length > 0 && canTurnOff.TryGetValue(device + "_0", out var enabled) ? enabled : null,
                [.. settings.Where(item => item.Card == id).Select(item => item.Value)]);
        });
        return new(DateTime.Now, AdapterReport.Sort(cards.Where(card => card.Id != Guid.Empty)));
    }

    /// <summary>Hace un solo cambio y devuelve un código de <see cref="AdapterResult"/> o el error de Windows. Solo en la copia elevada.</summary>
    public static int Apply(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return AdapterResult.NotElevated;
        }

        if (AdapterCommand.Parse(arguments) is not { } command)
        {
            return AdapterResult.Invalid;
        }

        try
        {
            // Solo tarjetas de verdad, y solo lo que su controlador deja encender y apagar.
            var card = new AdapterStore().Read().Cards.FirstOrDefault(card => card.Id == command.Card);
            if (card?.Settings.FirstOrDefault(setting => Matches(setting.Keyword, command)) is not { IsSwitch: true } setting)
            {
                return AdapterResult.NotFound;
            }

            if (setting.Value == command.Value)
            {
                return AdapterResult.Done;
            }

            // Windows guarda el valor y su nombre: se cambian los dos. Si no lo acepta así, se deja que ponga él el nombre.
            return Change(command, withLabel: true) || Change(command, withLabel: false) ? AdapterResult.Done : AdapterResult.NotApplied;
        }
        catch (ManagementException error)
        {
            return (int)error.ErrorCode;
        }
        catch (Exception error)
        {
            return error.HResult;
        }
    }

    // El nombre de la otra columna haría saltar la prueba que prohíbe el Registro: el nombre interno sale de InstanceID.
    private static List<(Guid Card, AdapterValue Value)> ReadSettings() => [.. WmiReader.Query(Scope, $"SELECT InstanceID, DisplayName, {ValueColumn}, DefaultRegistryValue, {ValidValues} FROM {PropertyClass}", get =>
    {
        var (card, keyword) = Split(get("InstanceID") as string);
        return (Card: card, Value: new AdapterValue(
            keyword,
            get("DisplayName") as string ?? "",
            (get(ValueColumn) as string[])?.FirstOrDefault() ?? "",
            get("DefaultRegistryValue") as string ?? "",
            get(ValidValues) as string[] ?? []));
    }).Where(item => AdapterSettings.IsKnown(item.Value.Keyword))];

    private static bool Change(AdapterCommand command, bool withLabel)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, $"SELECT * FROM {PropertyClass}");
            using var results = searcher.Get();
            foreach (var item in results.Cast<ManagementObject>())
            {
                using (item)
                {
                    if (Split(item["InstanceID"] as string) is var key && key.Card == command.Card && Matches(key.Keyword, command))
                    {
                        item[ValueColumn] = new[] { command.Value };
                        item[LabelColumn] = withLabel ? FindLabel(item, command.Value) : null;
                        item.Put(new PutOptions(null, PutTime, useAmendedQualifiers: false, PutType.UpdateOnly));
                        break;
                    }
                }
            }
        }
        catch (ManagementException) when (withLabel)
        {
            // Queda la otra forma.
        }

        return Wait(command);
    }

    // La tarjeta se reinicia: hasta que vuelve, puede no estar en la lista o fallar la lectura. Solo se leen los ajustes.
    private static bool Wait(AdapterCommand command)
    {
        for (var end = DateTime.UtcNow + ApplyTime; DateTime.UtcNow < end; Thread.Sleep(500))
        {
            try
            {
                if (ReadSettings().Exists(item => item.Card == command.Card && Matches(item.Value.Keyword, command) && item.Value.Value == command.Value))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // Se vuelve a mirar.
            }
        }

        return false;
    }

    private static string? FindLabel(ManagementObject item, string value) =>
        item[ValidValues] is string[] values && item[ValidLabels] is string[] labels && Array.IndexOf(values, value) is >= 0 and var index && index < labels.Length ? labels[index] : null;

    private static bool Matches(string keyword, AdapterCommand command) => keyword.Equals(command.Keyword, StringComparison.OrdinalIgnoreCase);

    // Como {identificador de la tarjeta}::*EEE.
    private static (Guid Card, string Keyword) Split(string? id) =>
        id?.Split("::", 2) is [var card, var keyword] && Guid.TryParse(card, out var found) ? (found, keyword) : (Guid.Empty, "");

    // No todas las tarjetas la tienen, y sin ella se ve lo demás.
    private static Dictionary<string, bool> ReadTurnOff()
    {
        try
        {
            return WmiReader.Query(@"root\wmi", "SELECT InstanceName, Enable FROM MSPower_DeviceEnable", get => (Name: get("InstanceName") as string ?? "", IsOn: get("Enable") is true))
                .DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(item => item.Name, item => item.IsOn, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return [];
        }
    }
}
