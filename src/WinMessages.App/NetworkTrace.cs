using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// La copia auxiliar, que se ejecuta como administrador y sin ventana. Escucha los avisos de red de Windows, suma los bytes de cada proceso
/// y se los pasa a la ventana cada segundo. No cambia ajustes ni guarda nada, y termina cuando la ventana cierra el canal.
/// </summary>
public static class NetworkTrace
{
    private const string Session = "WinMessages-Red";
    private const ulong Ipv4AndIpv6 = 0x30;
    private const int ConnectTimeout = 10_000;

    // Microsoft-Windows-Kernel-Network.
    private static readonly Guid Provider = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    public static int Run(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return TrafficResult.NotElevated;
        }

        if (TrafficCommand.Parse(arguments) is not { } name)
        {
            return TrafficResult.BadArguments;
        }

        try
        {
            // Identification: quien esté al otro lado no puede usar los permisos de esta copia.
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectTimeout);
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            return Measure(line => writer.WriteLine(line));
        }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return TrafficResult.NoWindow;
        }
        catch (Win32Exception error)
        {
            return -error.NativeErrorCode;
        }
    }

    private static int Measure(Action<string> send)
    {
        var tally = new ProcessTally();
        return new TraceSession(Session, Provider, Ipv4AndIpv6).Run(record => Count(record, tally), time => send(new TrafficFrame(time, tally.Take()).ToString()));
    }

    private static void Count(nint record, ProcessTally tally)
    {
        // Lo primero que llega es la cabecera del seguimiento, de otro proveedor.
        if (TraceLayout.GetProvider(record) == Provider)
        {
            tally.Add(TraceLayout.GetId(record), TraceLayout.GetData(record));
        }
    }
}
