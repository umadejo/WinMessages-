using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

public interface IQuotaReader
{
    /// <summary>Los programas del usuario que se pueden limitar.</summary>
    QuotaReading Read();
}

/// <summary>
/// Único archivo que limita otros programas, aprobado por el usuario: solo el que él elige, y nunca como administrador.
/// Usa los grupos de procesos de Windows (job objects), y de ellos solo los topes de procesador, de memoria y de subida a la red. No cierra ningún programa.
/// </summary>
public sealed class QuotaJobs : IQuotaReader, IQuotaJobs
{
    private const int CpuKind = 15;
    private const int BasicKind = 9;
    private const int NetworkKind = 32;

    // Lo que Windows exige para meter un proceso en un grupo, y saber cuál es.
    private const uint Access = 0x0100 | 0x0001 | 0x1000;

    // Tope común a todo el grupo. Lo que abra el programa queda fuera: si es otro programa, no se ha elegido; si es él mismo, entra en la siguiente revisión.
    private const uint MemoryLimit = 0x0200;
    private const uint ChildrenStayOut = 0x1000;

    // Encendido y con tope fijo: ni aunque sobre procesador puede pasarse.
    private const uint HardCap = 0x1 | 0x4;

    // Encendido y con un máximo. Las etiquetas de los paquetes no se tocan.
    private const uint NetworkCap = 0x1 | 0x2;

    // Los grupos con tope de subida. A los demás ni se les pregunta: Windows lo rechaza si el programa ya está en otro grupo que lo lleva.
    private readonly HashSet<nint> networkJobs = [];

    private readonly PagingReader list = new();
    private readonly string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly string own = Environment.ProcessPath ?? "";

    // Preguntar la ruta de cada uno en cada lectura gastaría procesador para nada. Vacía, no se puede limitar.
    private Dictionary<(int, long), string> paths = [];

    public QuotaReading Read()
    {
        var clock = DateTime.UtcNow.ToFileTimeUtc();
        var counters = list.Read() ?? throw new InvalidDataException(Tr("esta versión de Windows no da la lista de procesos como se esperaba."));
        var next = new Dictionary<(int, long), string>();
        var found = new List<QuotaProcess>();
        foreach (var item in counters)
        {
            var key = (item.Id, item.Start);
            next[key] = paths.TryGetValue(key, out var known) ? known : FindPath(item.Id, item.Start);
            if (next[key] is { Length: > 0 } path)
            {
                found.Add(new(item.Id, item.Start, path, item.Cpu, item.Memory, item.Commit));
            }
        }

        paths = next;
        return new(clock, found);
    }

    public nint Create()
    {
        ThrowIfElevated();
        var job = CreateJobObjectW(0, 0);
        return job != 0 ? job : throw new Win32Exception();
    }

    public bool Add(nint job, QuotaProcess process)
    {
        ThrowIfElevated();
        var handle = OpenProcess(Access, false, process.Id);
        if (handle == 0)
        {
            return false;
        }

        try
        {
            // Entre la lectura y este momento, el número puede haber pasado a otro programa.
            return GetPath(handle, process.Start) == process.Path && AssignProcessToJobObject(job, handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public void Limit(nint job, int? cpu, long? memory, long? upload)
    {
        ThrowIfElevated();
        var basic = new BasicLimits { Flags = ChildrenStayOut | (memory is null ? 0 : MemoryLimit), JobMemory = (nuint)Math.Min((ulong)(memory ?? 0), nuint.MaxValue) };
        var rate = new CpuLimit { Flags = cpu is null ? 0 : HardCap, Rate = (uint)(cpu ?? 0) };

        // Aunque falle uno, que se intente el otro: al quitar los topes importan los dos.
        var isDone = SetInformationJobObject(job, BasicKind, ref basic, Marshal.SizeOf<BasicLimits>());
        var problem = isDone ? 0 : Marshal.GetLastPInvokeError();
        if (!SetInformationJobObject(job, CpuKind, ref rate, Marshal.SizeOf<CpuLimit>()))
        {
            problem = Marshal.GetLastPInvokeError();
        }

        if (upload is not null || networkJobs.Contains(job))
        {
            var network = new NetworkLimit { Flags = upload is null ? 0 : NetworkCap, Bytes = (ulong)(upload ?? 0) };
            networkJobs.Add(job);
            if (!SetInformationJobObject(job, NetworkKind, ref network, Marshal.SizeOf<NetworkLimit>()))
            {
                problem = Marshal.GetLastPInvokeError();
            }
        }

        if (problem != 0)
        {
            throw new Win32Exception(problem);
        }
    }

    public void Close(nint job)
    {
        networkJobs.Remove(job);
        CloseHandle(job);
    }

    private string FindPath(int id, long start)
    {
        // Los de Windows, los de otro usuario y los que tienen permisos de administrador no se dejan abrir así.
        var handle = OpenProcess(Access, false, id);
        if (handle == 0)
        {
            return "";
        }

        try
        {
            return GetPath(handle, start);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <returns>Vacía si no es el proceso que empezó entonces, o no se debe limitar.</returns>
    private string GetPath(nint handle, long start)
    {
        var text = new StringBuilder(2048);
        var length = text.Capacity;
        return GetProcessTimes(handle, out var began, out _, out _, out _) && began == start
            && QueryFullProcessImageNameW(handle, 0, text, ref length) && QuotaGuard.Allows(text.ToString(), windows, own) ? text.ToString() : "";
    }

    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se ponen cuotas."));
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherits, int id);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetProcessTimes(nint process, out long start, out long end, out long system, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint format, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateJobObjectW(nint security, nint name);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, ref BasicLimits limits, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, ref CpuLimit limit, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, ref NetworkLimit limit, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    // JOBOBJECT_CPU_RATE_CONTROL_INFORMATION.
    [StructLayout(LayoutKind.Sequential)]
    private struct CpuLimit
    {
        public uint Flags;
        public uint Rate;
    }

    // JOBOBJECT_NET_RATE_CONTROL_INFORMATION.
    [StructLayout(LayoutKind.Sequential)]
    private struct NetworkLimit
    {
        public ulong Bytes;
        public uint Flags;
        public byte Tag;
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION: solo se usan Flags y JobMemory.
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong Reads;
        public ulong Writes;
        public ulong Others;
        public ulong ReadBytes;
        public ulong WrittenBytes;
        public ulong OtherBytes;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }
}
