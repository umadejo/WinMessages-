using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Cambios en los planes de energía, de uno en uno. Quién puede pedirlos lo decide <see cref="PowerStore"/>.</summary>
public interface IPowerWriter
{
    /// <summary>Copia un plan. La copia no queda activa.</summary>
    Guid Duplicate(Guid plan);

    void Rename(Guid plan, string name);

    /// <summary>Cambia un ajuste con el equipo enchufado.</summary>
    void Write(Guid plan, PowerSetting setting, uint value);

    void Activate(Guid plan);

    void Delete(Guid plan);
}

/// <summary>
/// Único archivo que cambia los planes de energía de Windows, aprobado por el usuario. Solo lo usa <see cref="PowerStore"/>,
/// que se limita al plan propio de WinMessages.
/// </summary>
public sealed class PowerWriter : IPowerWriter
{
    public Guid Duplicate(Guid plan)
    {
        // Con cero, Windows elige el identificador y reserva su memoria.
        nint address = 0;
        Check(PowerDuplicateScheme(0, plan, ref address));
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

    public void Rename(Guid plan, string name)
    {
        var bytes = Encoding.Unicode.GetBytes(name + '\0');
        Check(PowerWriteFriendlyName(0, plan, 0, 0, bytes, (uint)bytes.Length));
    }

    public void Write(Guid plan, PowerSetting setting, uint value) => Check(PowerWriteACValueIndex(0, plan, setting.Group, setting.Id, value));

    public void Activate(Guid plan) => Check(PowerSetActiveScheme(0, plan));

    public void Delete(Guid plan) => Check(PowerDeleteScheme(0, plan));

    private static void Check(int status)
    {
        if (status != 0)
        {
            throw new Win32Exception(status);
        }
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerDuplicateScheme(nint root, in Guid source, ref nint copy);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerWriteFriendlyName(nint root, in Guid plan, nint group, nint setting, byte[] name, uint size);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerWriteACValueIndex(nint root, in Guid plan, in Guid group, in Guid setting, uint value);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerSetActiveScheme(nint root, in Guid plan);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerDeleteScheme(nint root, in Guid plan);
}
