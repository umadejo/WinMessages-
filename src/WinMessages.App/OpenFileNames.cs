using System.Runtime.InteropServices;
using System.Text;

namespace WinMessages.App;

/// <summary>
/// Nombres de los archivos que Windows tiene abiertos o en la caché, por su identificador. Exige ser administrador.
/// Lo usan las copias auxiliares de la caché y de quién escribe en el disco. No abre ningún archivo ni guarda nada.
/// </summary>
internal static class OpenFileNames
{
    private const string Session = "WinMessages-Cache";
    private const int PropertiesSize = 120;
    private const int NamesSize = 1024;
    private const uint StopSession = 1;
    private const int AlreadyExists = 183;

    // FileIo, con los nombres de los archivos abiertos: Name, FileCreate, FileDelete y FileRundown.
    private static readonly Guid FileEvents = new("90cbdc39-4a3e-11d1-84f4-0000f80464e3");

    private delegate void RecordCallback(nint record);

    /// <summary>Al parar un seguimiento, Windows da el nombre de todos los archivos que conoce. Sin nombres, la cuenta sirve igual.</summary>
    /// <param name="isWanted">Solo se guardan los nombres de estos.</param>
    public static Dictionary<ulong, string> Read(Func<ulong, bool> isWanted)
    {
        var names = new Dictionary<ulong, string>();
        if (!Start())
        {
            return names;
        }

        var listener = new Thread(() => Listen(isWanted, names)) { IsBackground = true };
        try
        {
            listener.Start();
            Thread.Sleep(500);
        }
        finally
        {
            Stop();
        }

        if (!listener.Join(TimeSpan.FromSeconds(20)))
        {
            return [];
        }

        var drives = ReadDrives();
        return names.ToDictionary(item => item.Key, item => ToDrivePath(item.Value, drives));
    }

    private static bool Start()
    {
        var result = StartTraceW(out _, Session, CreateProperties());
        if (result == AlreadyExists)
        {
            // Quedó de una copia que se cerró a la fuerza. El nombre es solo de este programa.
            Stop();
            result = StartTraceW(out _, Session, CreateProperties());
        }

        return result == 0;
    }

    private static void Stop() => _ = ControlTraceW(0, Session, CreateProperties(), StopSession);

    /// <summary>EVENT_TRACE_PROPERTIES, con sitio detrás para los nombres.</summary>
    private static byte[] CreateProperties()
    {
        var data = new byte[PropertiesSize + (2 * NamesSize)];
        void Write(int offset, int value) => BitConverter.TryWriteBytes(data.AsSpan(offset), value);
        Write(0, data.Length);
        Write(40, 1); // Reloj de precisión.
        Write(44, 0x20000); // WNODE_FLAG_TRACED_GUID
        Write(48, 256); // KB de cada bloque.
        Write(52, 64);
        Write(56, 512);
        Write(64, 0x02000100); // En directo, sin archivo, y con los avisos del sistema.
        Write(68, 1); // Entrega cada segundo.
        Write(72, 0x300); // Disco, con los nombres de los archivos.
        Write(TraceLayout.NameOffset, PropertiesSize);
        return data;
    }

    private static void Listen(Func<ulong, bool> isWanted, Dictionary<ulong, string> names)
    {
        // Windows guarda la dirección de esta función: no se puede liberar hasta que termine.
        RecordCallback callback = record => Add(record, isWanted, names);
        var name = Marshal.StringToHGlobalUni(Session);
        var data = Marshal.AllocHGlobal(TraceLayout.LogFileSize);
        try
        {
            TraceLayout.WriteLogFile(data, name, Marshal.GetFunctionPointerForDelegate(callback));
            var trace = OpenTraceW(data);
            if (!TraceLayout.IsInvalid(trace))
            {
                _ = ProcessTrace([trace], 1, 0, 0);
                _ = CloseTrace(trace);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(name);
            GC.KeepAlive(callback);
        }
    }

    private static void Add(nint record, Func<ulong, bool> isWanted, Dictionary<ulong, string> names)
    {
        if (TraceLayout.GetProvider(record) != FileEvents || TraceLayout.GetOpcode(record) is not (0 or 32 or 35 or 36))
        {
            return;
        }

        var data = TraceLayout.GetData(record);
        var size = TraceLayout.GetPointerSize(record);
        if (data.Length > size && (size == 8 ? BitConverter.ToUInt64(data) : BitConverter.ToUInt32(data)) is var key && isWanted(key))
        {
            names[key] = Encoding.Unicode.GetString(data, size, (data.Length - size) & ~1).TrimEnd('\0');
        }
    }

    /// <summary>Windows nombra las unidades como «\Device\HarddiskVolume3».</summary>
    public static List<(string Device, string Letter)> ReadDrives()
    {
        var drives = new List<(string, string)>();
        foreach (var drive in Environment.GetLogicalDrives())
        {
            var letter = drive.TrimEnd('\\');
            var target = new char[1024];
            if (QueryDosDeviceW(letter, target, target.Length) > 0)
            {
                drives.Add((new string(target, 0, Math.Max(0, Array.IndexOf(target, '\0'))), letter));
            }
        }

        return drives;
    }

    public static string ToDrivePath(string path, List<(string Device, string Letter)> drives)
    {
        var (device, letter) = drives.Find(drive => drive.Device.Length > 0 && path.StartsWith(drive.Device + '\\', StringComparison.OrdinalIgnoreCase));
        return device is null ? path.Replace(@"\Device\", "") : letter + path[device.Length..];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int QueryDosDeviceW(string device, [Out] char[] target, int size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StartTraceW(out ulong session, string name, [In, Out] byte[] properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ControlTraceW(ulong session, string name, [In, Out] byte[] properties, uint control);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern ulong OpenTraceW(nint logFile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int ProcessTrace(ulong[] traces, uint count, nint start, nint end);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int CloseTrace(ulong trace);
}
