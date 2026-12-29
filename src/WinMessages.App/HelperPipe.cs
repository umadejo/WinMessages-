using System.IO;
using System.IO.Pipes;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Abre una copia auxiliar como administrador y escucha lo que dice. La ventana sigue sin permisos.</summary>
public static class HelperPipe
{
    /// <param name="createArguments">Argumentos de la copia, a partir del identificador del canal.</param>
    /// <returns>El código de salida de la copia, o <c>null</c> si el usuario no da el permiso.</returns>
    public static async Task<int?> RunAsync(IAdminTask admin, Func<string, IReadOnlyList<string>> createArguments, Action<string> add, CancellationToken cancellation)
    {
        // El nombre no se puede adivinar, y los permisos por defecto solo dejan escribir en el canal a este usuario y a los administradores.
        var id = Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(
            TrafficCommand.PipeName(id), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var connected = pipe.WaitForConnectionAsync(waiting.Token);
        var helper = admin.RunAsync(createArguments(id));
        if (await Task.WhenAny(helper, connected) == helper)
        {
            waiting.Cancel();
            await connected.ContinueWith(_ => { }, TaskScheduler.Default);
            return await helper;
        }

        await connected;
        using var reader = new StreamReader(pipe);
        while (await reader.ReadLineAsync(cancellation) is { } line)
        {
            add(line);
        }

        return await helper;
    }
}
