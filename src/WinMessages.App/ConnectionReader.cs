using System.ComponentModel;
using System.Runtime.InteropServices;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Pregunta a Windows qué puertos están en uso y por qué programa.</summary>
public interface IConnectionReader
{
    ConnectionSnapshot Read();
}

/// <summary>Solo consulta: no abre, cierra ni envía nada. WMI no sirve para los puertos, porque pierde los que comparten varios programas.</summary>
public sealed class ConnectionReader : IConnectionReader
{
    private const int V4 = 2;
    private const int V6 = 23;
    private const int TcpWithProcess = 5;
    private const int UdpWithProcess = 1;
    private const int TooSmall = 122;

    private delegate int TableCall(byte[]? table, ref int size, bool order, int family, int kind, int reserved);

    public ConnectionSnapshot Read()
    {
        var time = DateTime.Now;
        List<Connection> connections =
        [
            .. ConnectionTable.Parse(ReadTable(GetExtendedTcpTable, V4, TcpWithProcess), isTcp: true, isV6: false),
            .. ConnectionTable.Parse(ReadTable(GetExtendedTcpTable, V6, TcpWithProcess), isTcp: true, isV6: true),
            .. ConnectionTable.Parse(ReadTable(GetExtendedUdpTable, V4, UdpWithProcess), isTcp: false, isV6: false),
            .. ConnectionTable.Parse(ReadTable(GetExtendedUdpTable, V6, UdpWithProcess), isTcp: false, isV6: true),
        ];

        // Después de los puertos: así no falta el programa que se acaba de abrir.
        return new(time, connections, ReadProcesses());
    }

    // Sin los nombres, los puertos siguen siendo útiles.
    private static Dictionary<int, ProcessDetail>? ReadProcesses()
    {
        try
        {
            var services = Task.Run(ReadServices);
            var processes = WmiReader.Query(
                @"root\cimv2",
                "SELECT ProcessId, Name, ExecutablePath FROM Win32_Process",
                item => (Id: Convert.ToInt32(item("ProcessId")), Name: item("Name") as string ?? "", Path: item("ExecutablePath") as string ?? ""));
            var found = services.GetAwaiter().GetResult();
            return processes.ToDictionary(item => item.Id, item => new ProcessDetail(item.Name, item.Path, [.. found[item.Id]]));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ILookup<int, string> ReadServices()
    {
        try
        {
            return WmiReader.Query(
                @"root\cimv2",
                "SELECT ProcessId, DisplayName FROM Win32_Service WHERE ProcessId > 0",
                item => (Id: Convert.ToInt32(item("ProcessId")), Name: item("DisplayName") as string ?? "")).ToLookup(item => item.Id, item => item.Name);
        }
        catch (Exception)
        {
            return Array.Empty<(int Id, string Name)>().ToLookup(item => item.Id, item => item.Name);
        }
    }

    private static byte[] ReadTable(TableCall call, int family, int kind)
    {
        // La tabla puede crecer entre que se pregunta el tamaño y se lee.
        byte[]? table = null;
        var size = 0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var result = call(table, ref size, false, family, kind, 0);
            if (result == 0)
            {
                return table ?? [];
            }

            if (result != TooSmall)
            {
                throw new Win32Exception(result);
            }

            size += 1024;
            table = new byte[size];
        }

        throw new Win32Exception(TooSmall);
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetExtendedTcpTable([Out] byte[]? table, ref int size, bool order, int family, int kind, int reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetExtendedUdpTable([Out] byte[]? table, ref int size, bool order, int family, int kind, int reserved);
}
