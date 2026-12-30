using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// La copia auxiliar que mira en qué archivos se escribe, aprobada por el usuario. Se ejecuta como administrador y sin ventana: suma los bytes
/// de cada proceso y archivo y se los pasa a la ventana cada segundo. No abre los archivos ni ve su contenido, no guarda nada y termina
/// cuando la ventana cierra el canal.
/// </summary>
public static class FileTrace
{
    private const string Session = "WinMessages-Archivos";
    private const int ConnectTimeout = 10_000;

    // Los nombres de los archivos (0x10) y las escrituras (0x200). Nada de lecturas ni de otras operaciones.
    private const ulong NamesAndWrites = 0x210;

    // Microsoft-Windows-Kernel-File.
    private static readonly Guid Provider = new("edd08927-9cc4-4e65-b970-c2560fb5c289");

    public static int Run(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return TrafficResult.NotElevated;
        }

        if (FileWriteCommand.Parse(arguments) is not { } name)
        {
            return TrafficResult.BadArguments;
        }

        try
        {
            // Identification: quien esté al otro lado no puede usar los permisos de esta copia.
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectTimeout);
            return Measure(pipe);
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

    private static int Measure(Stream pipe)
    {
        // Sin vaciarlo al cerrar: si la ventana ya no está, daría un error.
        var writer = new StreamWriter(pipe);
        var tally = new FileWriteTally();
        var drives = OpenFileNames.ReadDrives();

        // Tarda medio segundo o más: para entonces ya se escucha, y no se escapa ningún archivo abierto entre medias.
        var naming = new Thread(() => tally.AddOpenFiles(OpenFileNames.Read(_ => true))) { IsBackground = true };
        naming.Start();
        try
        {
            return Listen(writer, tally, drives);
        }
        finally
        {
            // A medias dejaría su seguimiento en marcha.
            naming.Join();
        }
    }

    private static int Listen(StreamWriter writer, FileWriteTally tally, List<(string Device, string Letter)> drives) =>
        new TraceSession(Session, Provider, NamesAndWrites).Run(
            record =>
            {
                if (TraceLayout.GetProvider(record) == Provider)
                {
                    tally.Add(TraceLayout.GetId(record), TraceLayout.GetVersion(record), TraceLayout.GetProcess(record), TraceLayout.GetData(record), TraceLayout.GetPointerSize(record));
                }
            },
            time =>
            {
                var files = tally.Take().Select(file => file with { Path = OpenFileNames.ToDrivePath(file.Path, drives) });
                foreach (var line in new FileWriteFrame(time, [.. files]).ToLines())
                {
                    writer.WriteLine(line);
                }

                writer.Flush();
            });
}
