using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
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
    private const int PropertiesSize = 120;
    private const int NamesSize = 1024;
    private const uint StopSession = 1;
    private const uint EnableProvider = 1;
    private const byte Information = 4;
    private const ulong Ipv4AndIpv6 = 0x30;
    private const int AlreadyExists = 183;
    private const int ConnectTimeout = 10_000;

    // Microsoft-Windows-Kernel-Network.
    private static readonly Guid Provider = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    private delegate void RecordCallback(nint record);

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
        var session = Start();
        var isOwn = true;
        try
        {
            Check(EnableTraceEx2(session, Provider, EnableProvider, Information, Ipv4AndIpv6, 0, 0, 0));
            using var ended = new ManualResetEventSlim();
            var hasListened = false;
            var listener = new Thread(() =>
            {
                hasListened = Listen(tally);
                ended.Set();
            }) { IsBackground = true };
            listener.Start();

            var watch = Stopwatch.StartNew();
            while (!ended.Wait(TimeSpan.FromSeconds(1)))
            {
                var frame = new TrafficFrame(Math.Clamp((int)watch.ElapsedMilliseconds, 1, 60_000), tally.Take());
                watch.Restart();
                try
                {
                    send(frame.ToString());
                }
                catch (IOException)
                {
                    // La ventana se ha cerrado o el usuario ha pulsado Parar.
                    return TrafficResult.Done;
                }
            }

            // Lo ha parado otro. Si es la copia de otra ventana, el seguimiento que hay ahora con ese nombre es el suyo.
            // Si no se ha llegado a escuchar, es el propio, y hay que pararlo: seguiría en marcha hasta apagar el equipo.
            isOwn = !hasListened;
            return TrafficResult.Interrupted;
        }
        finally
        {
            if (isOwn)
            {
                Stop();
            }
        }
    }

    private static ulong Start()
    {
        var result = StartTraceW(out var session, Session, CreateProperties());
        if (result == AlreadyExists)
        {
            // Quedó de una copia que se cerró a la fuerza. El nombre es solo de este programa.
            Stop();
            result = StartTraceW(out session, Session, CreateProperties());
        }

        Check(result);
        return session;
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
        Write(48, 64); // KB de cada bloque.
        Write(52, 16);
        Write(56, 128);
        Write(64, 0x100); // En directo, sin archivo.
        Write(68, 1); // Entrega cada segundo.
        Write(TraceLayout.NameOffset, PropertiesSize);
        return data;
    }

    /// <summary>Se queda escuchando hasta que se para el seguimiento.</summary>
    /// <returns><c>false</c> si no se ha podido escuchar.</returns>
    private static bool Listen(ProcessTally tally)
    {
        // Windows guarda la dirección de esta función: no se puede liberar hasta que termine.
        RecordCallback callback = record => Count(record, tally);
        var name = Marshal.StringToHGlobalUni(Session);
        var data = Marshal.AllocHGlobal(TraceLayout.LogFileSize);
        try
        {
            TraceLayout.WriteLogFile(data, name, Marshal.GetFunctionPointerForDelegate(callback));
            var trace = OpenTraceW(data);
            if (TraceLayout.IsInvalid(trace))
            {
                return false;
            }

            var result = ProcessTrace([trace], 1, 0, 0);
            _ = CloseTrace(trace);
            return result == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(name);
            GC.KeepAlive(callback);
        }
    }

    private static void Count(nint record, ProcessTally tally)
    {
        // Lo primero que llega es la cabecera del seguimiento, de otro proveedor.
        if (TraceLayout.GetProvider(record) == Provider)
        {
            tally.Add(TraceLayout.GetId(record), TraceLayout.GetData(record));
        }
    }

    private static void Check(int result)
    {
        if (result != 0)
        {
            throw new Win32Exception(result);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StartTraceW(out ulong session, string name, [In, Out] byte[] properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ControlTraceW(ulong session, string name, [In, Out] byte[] properties, uint control);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int EnableTraceEx2(ulong session, in Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, nint parameters);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern ulong OpenTraceW(nint logFile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int ProcessTrace(ulong[] traces, uint count, nint start, nint end);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int CloseTrace(ulong trace);
}
