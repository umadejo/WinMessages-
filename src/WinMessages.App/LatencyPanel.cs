using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Mide la conexión mientras el usuario juega y dice hasta dónde iba bien en cada tirón. Nada se envía hasta que pulsa Empezar.</summary>
public sealed class LatencyPanel : Observable, IInputWarning
{
    public const string DefaultInternet = "1.1.1.1";

    private readonly INetworkProbe probe;
    private readonly ILanReader networks;
    private readonly IUsageReader usage;
    private readonly ITrafficReader counters;
    private readonly LiveProcesses processes;
    private readonly TimeSpan? interval;
    private readonly TimeSpan usageInterval;
    private List<LatencySample> samples = [];
    private List<TrafficSlice> slices = [];
    private IReadOnlyList<LatencyTarget> targets = [];
    private CancellationTokenSource? running;
    private CancellationTokenSource? watching;
    private LatencyReport? report;
    private LatencyIncident? selectedIncident;
    private string internetText = DefaultInternet;
    private string gameText = "";
    private string status = "";
    private string inputWarning = "";
    private bool isVisible;
    private bool isRebuilding;

    /// <param name="usageInterval">Cada cuánto se pregunta por el uso de cada programa.</param>
    public LatencyPanel(
        INetworkProbe probe, ILanReader networks, IUsageReader usage, ITrafficReader counters, LiveProcesses processes, bool isAllowed, TimeSpan usageInterval,
        TimeSpan? interval = null)
    {
        this.processes = processes;
        (this.probe, this.networks, this.usage, this.counters, this.usageInterval, this.interval) = (probe, networks, usage, counters, usageInterval, interval);
        IsAllowed = isAllowed;
        StartCommand = new Command(() => _ = RunAsync(), () => IsAllowed && !IsRunning);
        StopCommand = new Command(() => running?.Cancel(), () => IsRunning);
        if (!isAllowed)
        {
            status = Tr("Como administrador el programa no envía nada a la red. Para medir, abre WinMessages de la forma normal.");
        }
    }

    /// <summary>Con los procesos en directo se sabe quién usaba la red en el segundo del tirón, y no solo en ese minuto.</summary>
    public LiveProcesses Processes => processes;

    public Command StartCommand { get; }

    public Command StopCommand { get; }

    /// <summary>Falso en la ventana de administrador.</summary>
    public bool IsAllowed { get; }

    public bool IsRunning => running is not null;

    public bool CanEdit => IsAllowed && !IsRunning;

    public string InternetText
    {
        get => internetText;
        set => Set(ref internetText, value);
    }

    /// <summary>Opcional.</summary>
    public string GameText
    {
        get => gameText;
        set => Set(ref gameText, value);
    }

    public string InputWarning
    {
        get => inputWarning;
        set => Set(ref inputWarning, value);
    }

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    public bool HasResult => report is not null;

    public string Title => samples.Count == 0 ? ""
        : Tr($"{(IsRunning ? Tr("Midiendo desde") : Tr("Medido de"))} las {Start.ToLocalTime():HH:mm:ss}{(IsRunning ? "" : Tr($" a las {End.ToLocalTime():HH:mm:ss}"))}");

    public string Verdict => report?.Verdict ?? "";

    public bool IsWarning => report?.IsWarning ?? false;

    public IReadOnlyList<LatencyStat> Stats => report?.Stats ?? [];

    public IReadOnlyList<LatencySample> Samples { get; private set; } = [];

    /// <summary>En UTC.</summary>
    public DateTime Start => samples.Count == 0 ? DateTime.UnixEpoch : samples[0].Time;

    public DateTime End => samples.Count == 0 ? DateTime.UnixEpoch : samples[^1].Time;

    /// <summary>Al principio se ven 2 minutos, para que las líneas no se estiren.</summary>
    public DateTime ChartEnd => End < Start.AddMinutes(2) ? Start.AddMinutes(2) : End;

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<LatencyIncident> Incidents { get; } = new([]);

    /// <summary>Los mismos tirones, por orden, para la gráfica.</summary>
    public IReadOnlyList<LatencyIncident> Marks => report?.Incidents ?? [];

    public LatencyIncident? SelectedIncident
    {
        get => selectedIncident;
        set
        {
            if (!isRebuilding)
            {
                Set(ref selectedIncident, value);
            }
        }
    }

    public string ChartSummary => Tr($"Gráfica de latencia y tráfico. {Verdict} Con las flechas se recorren los segundos.");

    public string Empty => report is null ? Tr("Pulsa Empezar, juega con normalidad y pulsa Parar cuando hayas notado tirones.")
        : Incidents.Count == 0 ? Tr("Sin tirones por ahora.") : "";

    public string Text => report is null ? "" : LatencyReport.ToText(Title, report);

    /// <summary>Con la ventana minimizada se sigue midiendo, pero no se calcula ni se dibuja nada: el juego necesita el procesador.</summary>
    public void Watch(bool isVisible)
    {
        var appears = isVisible && !this.isVisible;
        this.isVisible = isVisible;
        if (appears && samples.Count > 0)
        {
            Build();
        }
    }

    /// <summary>Al cerrar la ventana.</summary>
    public void Close()
    {
        running?.Cancel();
        watching?.Cancel();
    }

    public async Task RunAsync()
    {
        if (IsRunning || !IsAllowed)
        {
            return;
        }

        InputWarning = "";
        string internet;
        string? game;
        try
        {
            internet = ProbeRunner.ParseHost(InternetText);
            game = string.IsNullOrWhiteSpace(GameText) ? null : ProbeRunner.ParseHost(GameText);
        }
        catch (FormatException error)
        {
            Status = error.Message;
            return;
        }

        using var cancellation = new CancellationTokenSource();
        SetRunning(cancellation);
        Status = Tr("Buscando los equipos…");
        try
        {
            var token = cancellation.Token;
            var found = new List<LatencyTarget>();
            if (await FindRouterAsync(token) is { } router)
            {
                found.Add(new(LatencyRole.Router, router));
            }

            found.Add(new(LatencyRole.Internet, await probe.FindAsync(internet, token)));
            if (game is not null)
            {
                found.Add(new(LatencyRole.Game, await probe.FindAsync(game, token)));
            }

            // Desde aquí se pierde la medida anterior.
            watching?.Cancel();
            watching = new CancellationTokenSource();
            samples = [];
            slices = [];
            report = null;
            targets = found;
            _ = WatchProgramsAsync(watching.Token);
            Status = Tr($"Midiendo: un paquete por segundo a {string.Join(", ", found.Select(item => item.Target.Address))}. Puedes minimizar la ventana y jugar.");
            await new LatencyMonitor(probe, counters.ReadTraffic, interval).RunAsync(found, Add, token);
            Status = Tr($"La medida se ha parado sola al llegar a {LatencyMonitor.MaxDuration.TotalHours:0} horas.");
        }
        catch (OperationCanceledException)
        {
            Status = samples.Count == 0 ? Tr("Medida cancelada.") : "";
        }
        catch (ProbeException error)
        {
            Status = error.Message;
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede medir ({error.GetType().Name}): {LineFormatter.ToSingleLine(error.Message)}");
        }
        finally
        {
            SetRunning(null);
            Build();
        }
    }

    private async Task<ProbeTarget?> FindRouterAsync(CancellationToken cancellation)
    {
        try
        {
            var gateway = (await Task.Run(networks.ReadNetworks, cancellation)).Select(item => item.Gateway).FirstOrDefault();
            return string.IsNullOrEmpty(gateway) ? null : await probe.FindAsync(gateway, cancellation);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Sin router también se puede medir: el resultado lo dice.
            return null;
        }
    }

    // Sigue un poco después de parar, porque Windows da el uso de cada minuto cuando ha terminado. No envía nada.
    private async Task WatchProgramsAsync(CancellationToken cancellation)
    {
        var tracker = new ProgramTracker();
        var start = DateTime.UtcNow.AddHours(-1);
        try
        {
            while (IsRunning || slices.Count == 0 || slices[^1].End < End)
            {
                if (!IsRunning && DateTime.UtcNow - End > TimeSpan.FromMinutes(2))
                {
                    return;
                }

                try
                {
                    var (now, totals) = await Task.Run(() => (counters.ReadTraffic(), usage.Read([(start, DateTime.UtcNow)], cancellation)[0].Programs), cancellation);
                    if (!cancellation.IsCancellationRequested && tracker.Add(now, totals) is { } slice)
                    {
                        slices.Add(slice);
                        if (!IsRunning)
                        {
                            Build();
                        }
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Sin este dato, la medida vale igual. Se reintenta en la siguiente.
                }

                await Task.Delay(usageInterval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // Se ha empezado otra medida o se ha cerrado la ventana.
        }
    }

    private void Add(LatencySample sample)
    {
        samples.Add(sample);
        if (isVisible)
        {
            Build();
        }
    }

    private void Build()
    {
        if (samples.Count > 0)
        {
            Samples = [.. samples];
            report = LatencyReport.Create(targets, Samples, GetUses());
            if (!report.Incidents.SequenceEqual(Incidents))
            {
                var chosen = selectedIncident?.Start;
                isRebuilding = true;
                Incidents.Replace(report.Incidents);
                isRebuilding = false;
                Set(ref selectedIncident, Incidents.FirstOrDefault(item => item.Start == chosen), nameof(SelectedIncident));
            }
        }

        foreach (var name in (string[])
        [
            nameof(HasResult), nameof(Title), nameof(Verdict), nameof(IsWarning), nameof(Stats), nameof(Samples), nameof(Start), nameof(End), nameof(ChartEnd), nameof(Marks),
            nameof(ChartSummary), nameof(Empty),
        ])
        {
            Notify(name);
        }
    }

    private IReadOnlyList<TrafficSlice> GetUses() => [.. slices.Concat(processes.Slices.Where(slice => slice.End > Start)).OrderBy(slice => slice.Start)];

    private void SetRunning(CancellationTokenSource? value)
    {
        running = value;
        Notify(nameof(IsRunning));
        Notify(nameof(CanEdit));
        StartCommand.Refresh();
        StopCommand.Refresh();
    }
}
