using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

public interface IPowerReader
{
    PowerSnapshot Read();
}

/// <summary>
/// Lee los planes de energía de Windows, aprobado por el usuario. Es el único archivo que usa esas funciones, y solo las que leen:
/// la misma biblioteca puede cambiar, activar y borrar planes.
/// </summary>
public sealed class PowerReader : IPowerReader
{
    private const uint AccessScheme = 16;
    private const int NoMoreItems = 259;
    private const int MaxPlans = 50;

    // El nombre viene en UTF-16. Más largo no cabría en la ventana.
    private const uint MaxName = 4096;

    public PowerSnapshot Read()
    {
        var active = ReadActive();
        var plans = new List<PowerPlan>();
        for (uint index = 0; index < MaxPlans; index++)
        {
            var size = 16u;
            var status = PowerEnumerate(0, 0, 0, AccessScheme, index, out var plan, ref size);
            if (status == NoMoreItems)
            {
                break;
            }

            if (status != 0)
            {
                throw new Win32Exception(status);
            }

            plans.Add(new PowerPlan(plan, ReadName(plan), plan == active, ReadValues(plan, onBattery: false), ReadValues(plan, onBattery: true)));
        }

        return new PowerSnapshot(DateTime.Now, HasBattery(), plans);
    }

    private static Guid? ReadActive()
    {
        if (PowerGetActiveScheme(0, out var address) != 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(address);
        }
        finally
        {
            // En Windows es LocalFree, lo que pide esa función.
            Marshal.FreeHGlobal(address);
        }
    }

    private static string ReadName(Guid plan)
    {
        var name = new byte[MaxName];
        var size = MaxName;
        return PowerReadFriendlyName(0, plan, 0, 0, name, ref size) == 0 ? Encoding.Unicode.GetString(name, 0, (int)Math.Min(size, MaxName)).TrimEnd('\0') : "";
    }

    // Un ajuste que este equipo no tiene se queda sin valor: no debe impedir ver los demás.
    private static Dictionary<string, uint> ReadValues(Guid plan, bool onBattery)
    {
        var values = new Dictionary<string, uint>();
        foreach (var setting in PowerSettings.All)
        {
            var status = onBattery
                ? PowerReadDCValueIndex(0, plan, setting.Group, setting.Id, out var value)
                : PowerReadACValueIndex(0, plan, setting.Group, setting.Id, out value);
            if (status == 0)
            {
                values[setting.Key] = value;
            }
        }

        return values;
    }

    private static bool HasBattery()
    {
        try
        {
            return WmiReader.Query(@"root\cimv2", "SELECT DeviceID FROM Win32_Battery", _ => true).Count > 0;
        }
        catch (Exception)
        {
            // Solo sirve para enseñar u ocultar los valores con batería.
            return false;
        }
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerGetActiveScheme(nint root, out nint plan);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerEnumerate(nint root, nint plan, nint group, uint access, uint index, out Guid item, ref uint size);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerReadFriendlyName(nint root, in Guid plan, nint group, nint setting, [Out] byte[] name, ref uint size);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerReadACValueIndex(nint root, in Guid plan, in Guid group, in Guid setting, out uint value);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerReadDCValueIndex(nint root, in Guid plan, in Guid group, in Guid setting, out uint value);
}
