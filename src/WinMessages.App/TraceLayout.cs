using System.Runtime.InteropServices;

namespace WinMessages.App;

/// <summary>
/// Dónde está cada dato en las estructuras de los seguimientos de Windows (evntrace.h y evntcons.h). Llevan direcciones de memoria,
/// que ocupan 8 bytes en la versión de 64 bits del programa y 4 en la de 32.
/// </summary>
public static class TraceLayout
{
    private const int DirectWithRecords = 0x10000100;

    private static readonly bool Is64 = Environment.Is64BitProcess;

    /// <summary>EVENT_TRACE_PROPERTIES: dónde se dice en qué posición va el nombre del seguimiento.</summary>
    public static int NameOffset => Is64 ? 116 : 112;

    /// <summary>Tamaño de EVENT_TRACE_LOGFILEW.</summary>
    public static int LogFileSize => Is64 ? 448 : 416;

    private static int LogFileName => Is64 ? 8 : 4;

    private static int LogFileMode => Is64 ? 28 : 20;

    private static int LogFileCallback => Is64 ? 424 : 400;

    private static int RecordData => Is64 ? 96 : 92;

    /// <summary>Prepara EVENT_TRACE_LOGFILEW para escuchar en directo.</summary>
    /// <param name="name">Dirección del nombre del seguimiento.</param>
    public static void WriteLogFile(nint data, nint name, nint callback)
    {
        Marshal.Copy(new byte[LogFileSize], 0, data, LogFileSize);
        Marshal.WriteIntPtr(data, LogFileName, name);
        Marshal.WriteInt32(data, LogFileMode, DirectWithRecords);
        Marshal.WriteIntPtr(data, LogFileCallback, callback);
    }

    /// <summary>Si OpenTrace ha fallado. En 32 bits, algunas versiones de Windows solo rellenan la mitad del número.</summary>
    public static bool IsInvalid(ulong trace) => trace == ulong.MaxValue || (!Is64 && trace == uint.MaxValue);

    /// <summary>Lo que se usa de EVENT_RECORD.</summary>
    public static Guid GetProvider(nint record) => Marshal.PtrToStructure<Guid>(record + 24);

    public static int GetId(nint record) => (ushort)Marshal.ReadInt16(record, 40);

    /// <summary>La forma de los datos, que puede cambiar con la versión de Windows.</summary>
    public static int GetVersion(nint record) => Marshal.ReadByte(record, 42);

    /// <summary>El proceso que estaba en marcha al darse el aviso.</summary>
    public static int GetProcess(nint record) => Marshal.ReadInt32(record, 12);

    /// <summary>Lo que ocupan las direcciones que lleva el aviso: depende de Windows, no de este programa.</summary>
    public static int GetPointerSize(nint record) => (Marshal.ReadInt16(record, 4) & 0x20) != 0 ? 4 : 8;

    public static byte GetOpcode(nint record) => Marshal.ReadByte(record, 45);

    public static byte[] GetData(nint record)
    {
        var data = new byte[(ushort)Marshal.ReadInt16(record, 86)];
        if (data.Length > 0)
        {
            Marshal.Copy(Marshal.ReadIntPtr(record, RecordData), data, 0, data.Length);
        }

        return data;
    }
}
