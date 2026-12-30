using System.Globalization;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Anota el consumo del equipo hasta que se le pide que pare. Lo abre la tarea programada, sin ventana, y solo hay uno por usuario.
/// </summary>
public sealed class JournalRecorder(IJournalReader reader, JournalStore store, Action<Action> runAside, Action? recordHistory = null, Func<TrafficSlice?>? readNetwork = null)
{
    /// <summary>Primer argumento de la copia que abre la tarea.</summary>
    public const string Switch = "--log";

    public static readonly BackgroundCopy Copy = new("Registro");

    // Lo que se pierde, como mucho, si se corta la luz.
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ChunkInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TemperatureInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HistoryInterval = TimeSpan.FromMinutes(5);

    // Windows lo cuenta una vez por minuto.
    private static readonly TimeSpan NetworkInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CopyInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(10);

    private const int MaxPending = 4 << 20;

    private readonly StringBuilder pending = new();
    private JournalSettings settings = JournalSettings.Default;
    private JournalTracker? tracker;
    private JournalWriter? writer;
    private DateTime day;
    private DateTime saved;
    private DateTime chunk;
    private DateTime temperatures;
    private DateTime history;
    private DateTime nextCopy;
    private DateTime network;
    private volatile bool isCopying;
    private volatile bool isAskingNetwork;
    private TrafficSlice? programs;

    /// <summary>Anota hasta que se le pide que pare.</summary>
    public static int Run() => Copy.Run(stop =>
    {
        // Los avisos que deja escritos los lee el usuario en la ventana.
        Languages.Use(Languages.Choose(CultureInfo.CurrentUICulture));
        new JournalRecorder(new JournalReader(), new JournalStore(), work => Task.Run(work), () => ResourceRecorder.Run(), new ProgramNetworkRecorder(new UsageReader(), new NetworkReader()).Read).Run(stop);
    });

    public void Run(WaitHandle stop)
    {
        // Lo que dejó a medias la vez anterior.
        Try(store.Close);
        while (!stop.WaitOne(Wait(DateTime.UtcNow)))
        {
            Try(() => Step(DateTime.UtcNow));
        }

        Try(Save);
        Try(store.Close);
    }

    /// <summary>Toma una muestra y guarda lo que toque.</summary>
    public void Step(DateTime now)
    {
        // Lo que falla no debe repetirse cada segundo: las horas se apuntan antes de empezar.
        if (IsDue(now, saved, SaveInterval))
        {
            saved = now;
            Try(Save);
            if (pending.Length == 0)
            {
                LoadSettings();
            }
        }

        if (writer is null || IsDue(now, chunk, ChunkInterval) || now.ToLocalTime().Date != day)
        {
            // Con el disco lleno se sigue anotando en el mismo trozo: lo pendiente solo se entiende con lo que ya está escrito.
            Try(Save);
            if (pending.Length == 0)
            {
                // Si no se puede comprimir o borrar ahora, se sigue anotando y se intenta en el siguiente trozo.
                Try(store.Close);
                writer = new(reader.ReadHeader(settings.Interval));
                (chunk, day) = (now, now.ToLocalTime().Date);
                Try(() => store.RemoveOld(day));
            }
        }

        if (IsDue(now, history, HistoryInterval) && recordHistory is not null)
        {
            history = now;
            runAside(recordHistory);
        }

        if (settings.Folder.Length > 0 && !isCopying && now >= nextCopy)
        {
            isCopying = true;
            var folder = settings.Folder;
            runAside(() => CopyTo(folder, now));
        }

        if (IsDue(now, network, NetworkInterval) && readNetwork is not null && !isAskingNetwork)
        {
            // Puede tardar: la muestra de este segundo no lo espera.
            (network, isAskingNetwork) = (now, true);
            runAside(ReadNetwork);
        }

        var asks = IsDue(now, temperatures, TemperatureInterval);
        temperatures = asks ? now : temperatures;
        if (tracker!.Add(reader.Read(asks)) is { } sample)
        {
            pending.Append(writer!.Write(sample with { Network = Interlocked.Exchange(ref programs, null) }));
        }
    }

    private void ReadNetwork()
    {
        try
        {
            if (readNetwork!() is { } found)
            {
                Interlocked.Exchange(ref programs, found);
            }
        }
        catch (Exception)
        {
            // Sin conexión no hay nada que anotar. Se vuelve a preguntar en la siguiente.
        }
        finally
        {
            isAskingNetwork = false;
        }
    }

    // En segundos exactos, para que los registros de dos equipos se puedan comparar.
    private TimeSpan Wait(DateTime now) => TimeSpan.FromTicks(settings.Interval.Ticks - (now.Ticks % settings.Interval.Ticks));

    // Si el reloj se atrasa, no hay que esperar a que vuelva a esa hora.
    private static bool IsDue(DateTime now, DateTime last, TimeSpan interval) => now - last >= interval || now < last;

    private void LoadSettings()
    {
        var next = store.LoadSettings();
        if (next.Folder != settings.Folder)
        {
            nextCopy = default;
        }

        if (tracker is null || next.Interval != settings.Interval)
        {
            tracker = new(next.Interval);
            writer = null;
        }

        settings = next;
    }

    private void Save()
    {
        if (pending.Length > 0)
        {
            // Si no se puede escribir, se guarda para la siguiente vez, sin llenar la memoria.
            if (pending.Length > MaxPending)
            {
                pending.Length = 0;
                writer = null;
                return;
            }

            store.Append(day, pending.ToString());
            pending.Length = 0;
        }
    }

    private void CopyTo(string folder, DateTime now)
    {
        var wait = CopyInterval;
        try
        {
            store.Copy(folder, now.ToLocalTime());
            store.SaveCopyState(new(now, ""));
        }
        catch (Exception error)
        {
            // Si el NAS está apagado, se sigue anotando aquí y se vuelve a intentar.
            wait = RetryInterval;
            Try(() => store.SaveCopyState(new(store.LoadCopyState()?.Copied, JournalFolder.DescribeError(error))));
        }
        finally
        {
            // Si entre tanto se ha elegido otra, no hay que esperar.
            nextCopy = folder == settings.Folder ? now + wait : default;
            isCopying = false;
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Nadie lo ve: se pierde una muestra, no el resto del día.
        }
    }
}
