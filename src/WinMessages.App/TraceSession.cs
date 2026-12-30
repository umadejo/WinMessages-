using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Un seguimiento de Windows en directo, sin archivo, que exige ser administrador. Escucha a un solo proveedor y solo maneja el suyo:
/// si queda uno con su nombre de una copia cerrada a la fuerza, lo para antes de empezar.
/// </summary>
/// <param name="keywords">Qué avisos del proveedor. Los demás ni se generan.</param>
internal sealed class TraceSession(string session, Guid provider, ulong keywords)
{
    private const int PropertiesSize = 120;
    private const int NamesSize = 1024;
    private const uint StopSession = 1;
    private const uint EnableProvider = 1;
    private const byte Information = 4;
    private const int AlreadyExists = 183;

    private delegate void RecordCallback(nint record);

    /// <param name="add">Recibe cada aviso, en otro hilo. Lo primero que llega es la cabecera, de otro proveedor.</param>
    /// <param name="send">Cada segundo, con los milisegundos que han pasado. Se deja de medir cuando lanza <see cref="IOException"/>.</param>
    /// <returns>Un código de <see cref="TrafficResult"/>.</returns>
    /// <exception cref="Win32Exception">Windows no deja empezar.</exception>
    public int Run(Action<nint> add, Action<int> send)
    {
        var handle = Start();
        var isOwn = true;
        try
        {
            Check(EnableTraceEx2(handle, provider, EnableProvider, Information, keywords, 0, 0, 0));
            using var ended = new ManualResetEventSlim();
            var hasListened = false;
            var listener = new Thread(() =>
            {
                hasListened = Listen(add);
                ended.Set();
            }) { IsBackground = true };
            listener.Start();

            var watch = Stopwatch.StartNew();
            while (!ended.Wait(TimeSpan.FromSeconds(1)))
            {
                var time = Math.Clamp((int)watch.ElapsedMilliseconds, 1, 60_000);
                watch.Restart();
                try
                {
                    send(time);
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

    private ulong Start()
    {
        var result = StartTraceW(out var handle, session, CreateProperties());
        if (result == AlreadyExists)
        {
            // Quedó de una copia que se cerró a la fuerza. El nombre es solo de este programa.
            Stop();
            result = StartTraceW(out handle, session, CreateProperties());
        }

        Check(result);
        return handle;
    }

    private void Stop() => _ = ControlTraceW(0, session, CreateProperties(), StopSession);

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
    private bool Listen(Action<nint> add)
    {
        // Windows guarda la dirección de esta función: no se puede liberar hasta que termine.
        RecordCallback callback = record => add(record);
        var name = Marshal.StringToHGlobalUni(session);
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
