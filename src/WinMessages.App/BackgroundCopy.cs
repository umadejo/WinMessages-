namespace WinMessages.App;

/// <summary>Una copia del programa sin ventana, que abre una tarea programada. Hay una por usuario de cada clase, y termina cuando se le pide.</summary>
/// <param name="name">La distingue de las demás. Solo la ve este usuario, en su sesión.</param>
public sealed class BackgroundCopy(string name)
{
    private readonly string runningName = $@"Local\WinMessages-{name}";
    private readonly string stopName = $@"Local\WinMessages-{name}-parar";

    /// <summary>Hay una en marcha, sea cual sea su versión.</summary>
    public bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(runningName, out var running))
            {
                return false;
            }

            running.Dispose();
            return true;
        }
    }

    /// <summary>Le pide que acabe lo que está haciendo y termine, y espera a que lo haga.</summary>
    public void Stop()
    {
        if (EventWaitHandle.TryOpenExisting(stopName, out var stop))
        {
            using (stop)
            {
                stop.Set();
            }
        }

        for (var wait = 0; IsRunning && wait < 100; wait++)
        {
            Thread.Sleep(100);
        }
    }

    /// <summary>Trabaja hasta que se le pide que pare. Devuelve 0 si ha terminado así, o si ya había otra.</summary>
    public int Run(Action<WaitHandle> work)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return 1;
        }

        using var running = new Mutex(initiallyOwned: false, runningName, out var isFirst);
        if (!isFirst)
        {
            return 0;
        }

        using var stop = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, stopName);
        work(stop);
        return 0;
    }
}
