using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Uso de la red por proceso, segundo a segundo.</summary>
public interface IProcessTraffic
{
    /// <summary>Avisa de cada medida hasta que se cancela.</summary>
    /// <returns>Un código de <see cref="TrafficResult"/>, o <c>null</c> si el usuario no da el permiso.</returns>
    Task<int?> RunAsync(Action<TrafficFrame> add, CancellationToken cancellation);

    /// <summary>Nombre de cada proceso, por su número.</summary>
    IReadOnlyDictionary<int, string> ReadNames();
}

/// <summary>Abre la copia auxiliar y escucha lo que mide. La ventana sigue sin permisos.</summary>
public sealed class ProcessTrafficClient(IAdminTask admin) : IProcessTraffic
{
    public Task<int?> RunAsync(Action<TrafficFrame> add, CancellationToken cancellation) => HelperPipe.RunAsync(
        admin,
        TrafficCommand.Create,
        line =>
        {
            if (TrafficFrame.Parse(line) is { } frame)
            {
                add(frame);
            }
        },
        cancellation);

    public IReadOnlyDictionary<int, string> ReadNames() => WmiReader.Query(
        @"root\cimv2", "SELECT ProcessId, Name FROM Win32_Process", item => (Id: Convert.ToInt32(item("ProcessId")), Name: item("Name") as string))
        .ToDictionary(item => item.Id, item => TrafficReport.NameOf(item.Name));
}

/// <summary>Medida de los procesos en directo. La comparten Uso y Latencia, y sigue en marcha al cambiar de pestaña.</summary>
public sealed class LiveProcesses : Observable
{
    // Lo que puede durar una medida de latencia.
    private static readonly TimeSpan MaxHistory = LatencyMonitor.MaxDuration;
    private static readonly TimeSpan NamesInterval = TimeSpan.FromSeconds(5);

    // Windows vuelve a usar el número de un proceso cerrado para otro: el nombre no vale para siempre.
    private static readonly TimeSpan NamesDuration = TimeSpan.FromSeconds(30);

    private readonly IProcessTraffic source;
    private readonly ITrafficReader counters;
    private readonly Queue<TrafficSlice> slices = new();
    private IReadOnlyDictionary<int, string> names = new Dictionary<int, string>();
    private DateTime namesTime;
    private TrafficCounters? previous;
    private CancellationTokenSource? running;
    private string message = "";

    public LiveProcesses(IProcessTraffic source, ITrafficReader counters)
    {
        (this.source, this.counters) = (source, counters);
        StartCommand = new Command(() => _ = RunAsync(), () => !IsRunning);
        StopCommand = new Command(() => running?.Cancel(), () => IsRunning);
    }

    public Command StartCommand { get; }

    public Command StopCommand { get; }

    public bool IsRunning => running is not null;

    /// <summary>Ha llegado al menos una medida.</summary>
    public bool IsMeasuring { get; private set; }

    /// <summary>Por qué no se puede medir, o cómo va.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    /// <summary>Un tramo por segundo, por orden, del más antiguo al más nuevo.</summary>
    public IReadOnlyCollection<TrafficSlice> Slices => slices;

    public async Task RunAsync()
    {
        if (IsRunning)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        SetRunning(cancellation);
        previous = null;
        Message = Tr("Windows va a pedir permiso para medir los procesos…");
        try
        {
            // Las medidas llegan en este hilo, de una en una.
            var frames = System.Threading.Channels.Channel.CreateUnbounded<TrafficFrame>();
            var measuring = CompleteAsync();
            var waiting = new List<TrafficFrame>();
            await foreach (var frame in frames.Reader.ReadAllAsync(cancellation.Token))
            {
                // Los que se han acumulado van juntos: el tiempo se cuenta entre dos lecturas del adaptador, y por separado darían velocidades falsas.
                waiting.Add(frame);
                if (!frames.Reader.TryPeek(out _) && await AddAsync(TrafficFrame.Merge(waiting)))
                {
                    waiting = [];
                }
            }

            Message = TrafficResult.Describe(await measuring);

            async Task<int?> CompleteAsync()
            {
                try
                {
                    return await source.RunAsync(frame => frames.Writer.TryWrite(frame), cancellation.Token);
                }
                finally
                {
                    frames.Writer.TryComplete();
                }
            }
        }
        catch (OperationCanceledException)
        {
            Message = "";
        }
        catch (Exception error)
        {
            Message = Tr($"No se pueden medir los procesos: {LineFormatter.ToSingleLine(error.Message)}");
        }
        finally
        {
            IsMeasuring = false;
            SetRunning(null);
        }
    }

    /// <returns><c>false</c> si no se ha podido leer el adaptador: se reintenta con la siguiente medida, sin perder esta.</returns>
    private async Task<bool> AddAsync(TrafficFrame frame)
    {
        var age = DateTime.UtcNow - namesTime;
        var needsNames = age > NamesDuration || (age > NamesInterval && frame.Processes.Any(item => !names.ContainsKey(item.Id)));
        TrafficCounters now;
        IReadOnlyDictionary<int, string>? found;
        try
        {
            (now, found) = await Task.Run(() => (counters.ReadTraffic(), needsNames ? ReadNames() : null));
        }
        catch (Exception)
        {
            return false;
        }

        if (found is not null)
        {
            // Un programa que se acaba de cerrar aún puede tener tráfico en la cuenta.
            names = names.Concat(found.Where(item => !names.ContainsKey(item.Key))).Where(item => found.ContainsKey(item.Key) || frame.Processes.Any(use => use.Id == item.Key))
                .Select(item => KeyValuePair.Create(item.Key, found.GetValueOrDefault(item.Key, item.Value))).ToDictionary();
            namesTime = DateTime.UtcNow;
        }

        if (previous is { } before && TrafficSlice.Create(before, now) is { } whole)
        {
            slices.Enqueue(frame.ToSlice(whole, id => names.GetValueOrDefault(id, TrafficReport.Unknown)));
            while (slices.Peek().End < now.Time - MaxHistory)
            {
                slices.Dequeue();
            }

            if (!IsMeasuring)
            {
                IsMeasuring = true;
                Message = "";
                Notify(nameof(IsMeasuring));
            }

            Notify(nameof(Slices));
        }

        previous = now;
        return true;
    }

    private IReadOnlyDictionary<int, string>? ReadNames()
    {
        try
        {
            return source.ReadNames();
        }
        catch (Exception)
        {
            // Sin nombre, el tráfico cuenta igual. Se reintenta en la siguiente.
            return null;
        }
    }

    private void SetRunning(CancellationTokenSource? value)
    {
        running = value;
        Notify(nameof(IsRunning));
        Notify(nameof(IsMeasuring));
        StartCommand.Refresh();
        StopCommand.Refresh();
    }
}
