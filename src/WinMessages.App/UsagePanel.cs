using System.Collections.ObjectModel;
using WinMessages.Core;

namespace WinMessages.App;

/// <param name="Hours">Duración de cada barra, o 0 para ver el uso de ahora mismo.</param>
public sealed record UsagePeriod(string Label, int Hours, int Count);

public sealed record UsageSnapshot(DateTime Time, UsagePeriod Period, IReadOnlyList<TrafficSlice> Slices);

/// <summary>Fila de la lista. Cambia por dentro con cada medida, para que la lista no pierda la elección ni el teclado.</summary>
public sealed class TrafficItem(TrafficRow row) : Observable
{
    private TrafficRow row = row;

    public TrafficRow Row
    {
        get => row;
        set => Set(ref row, value);
    }
}

/// <summary>Cuánto usa la red cada proceso: ahora, con la pestaña a la vista, y en los últimos días, según Windows.</summary>
public sealed class UsagePanel : SnapshotPanel<UsageSnapshot>, IInputWarning
{
    // Sin permiso, Windows dice el uso por programas una vez por minuto.
    private const int ProgramsEvery = 20;

    private static readonly TimeSpan Shown = TimeSpan.FromMinutes(5);

    // Cada medida puede traer datos de la anterior: de una en una, los números bailarían.
    private static readonly TimeSpan Average = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(1);

    // El reparto de un minuto deja de ser «lo de ahora» si Windows no da otro.
    private static readonly TimeSpan ProgramsAge = TimeSpan.FromMinutes(3);

    // Al volver a la pestaña, lo último medido puede ser de hace un rato.
    private static readonly TimeSpan NowAge = TimeSpan.FromSeconds(10);

    private readonly IUsageReader reader;
    private readonly ITrafficReader counters;
    private readonly LiveProcesses processes;
    private readonly TimeSpan interval;
    private readonly Request request;
    private readonly List<TrafficSlice> live = [];
    private readonly List<TrafficSlice> livePrograms = [];
    private UsagePeriod period;
    private bool isVisible;
    private bool isRebuilding;
    private CancellationTokenSource? watching;
    private TrafficSlice? moment;
    private TrafficItem? selectedItem;
    private string? program;
    private string liveProblem = "";
    private string speedText = "";
    private string inputWarning = "";
    private long adapterSpeed;

    /// <param name="interval">Cada cuánto se mide la velocidad con la pestaña a la vista.</param>
    public UsagePanel(IUsageReader reader, ITrafficReader counters, LiveProcesses processes, TimeSpan interval)
        : this(reader, counters, processes, interval, new Request())
    {
    }

    private UsagePanel(IUsageReader reader, ITrafficReader counters, LiveProcesses processes, TimeSpan interval, Request request)
        : base(() => Read(reader, request.Period), snapshot => snapshot.Time, Tr("el uso de la red"))
    {
        (this.reader, this.counters, this.processes, this.interval, this.request) = (reader, counters, processes, interval, request);
        period = request.Period = Periods[0];
        ShowAllCommand = new Command(ShowAll, () => moment is not null || program is not null);
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(Status) or nameof(IsLive))
            {
                Notify(nameof(StatusLine));
            }
        };
        processes.PropertyChanged += (_, args) =>
        {
            // La lista cambia en cuanto llegan los procesos, y vuelve a la de cada minuto cuando se dejan de medir.
            if (IsLive && isVisible && args.PropertyName is nameof(LiveProcesses.Slices) or nameof(LiveProcesses.IsMeasuring))
            {
                Build();
            }
        };
    }

    public IReadOnlyList<UsagePeriod> Periods { get; } = [new(Tr("Ahora"), 0, 0), new(Tr("Últimas 24 horas"), 1, 24), new(Tr("Últimos 7 días"), 6, 28)];

    public LiveProcesses Processes => processes;

    /// <summary>Quita el momento y el programa elegidos.</summary>
    public Command ShowAllCommand { get; }

    public UsagePeriod Period
    {
        get => period;
        set
        {
            // La lista de opciones quita la elección al redibujarse.
            if (value is not null && value != period)
            {
                period = request.Period = value;
                moment = null;
                Build();
                Watch();
                if (value.Hours > 0 && Snapshot?.Period != value)
                {
                    _ = ChangeAsync();
                }
            }
        }
    }

    public bool IsLive => period.Hours == 0;

    /// <summary>En vivo, la hora de la última toma no viene a cuento.</summary>
    public string StatusLine => IsLive ? Tr("En vivo: se mide cada segundo") : Status;

    /// <summary>Lo que dibuja la gráfica: barras de una o varias horas o, en vivo, la velocidad de cada segundo.</summary>
    public IReadOnlyList<TrafficSlice> Slices { get; private set; } = [];

    /// <summary>Tramos con el reparto por programas. En vivo, uno por segundo o uno por minuto.</summary>
    public IReadOnlyList<TrafficSlice> Details { get; private set; } = [];

    /// <summary>En UTC.</summary>
    public DateTime End => Slices.Count == 0 ? DateTime.UnixEpoch : Slices[^1].End;

    public DateTime Start => Slices.Count == 0 ? DateTime.UnixEpoch : IsLive ? End - Shown : Slices[0].Start;

    public bool ShowsChart => Slices.Count > 0;

    /// <summary>Tramo elegido en la gráfica: la lista muestra quién usaba la red entonces.</summary>
    public TrafficSlice? Moment
    {
        get => moment;
        set
        {
            if (!ReferenceEquals(moment, value))
            {
                moment = value;
                Build();
            }
        }
    }

    public string? Program => program;

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public ObservableCollection<TrafficItem> Items { get; } = [];

    public TrafficItem? SelectedItem
    {
        get => selectedItem;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide Build.
            if (!isRebuilding && value is not null && !ReferenceEquals(value, selectedItem))
            {
                Set(ref selectedItem, value);
                program = value.Row.Name;
                Notify(nameof(Program));
                Notify(nameof(ChartSummary));
                ShowAllCommand.Refresh();
            }
        }
    }

    /// <summary>Con el ratón encima, las filas cambian de valor pero no de sitio: si no, se pulsaría en otra.</summary>
    public bool HoldsOrder { get; set; }

    /// <summary>Velocidad contratada de bajada, en megabits por segundo. Vacía, se usa la del adaptador.</summary>
    public string SpeedText
    {
        get => speedText;
        set
        {
            Set(ref speedText, value);
            Notify(nameof(Title));
        }
    }

    public string InputWarning
    {
        get => inputWarning;
        set => Set(ref inputWarning, value);
    }

    public string Title
    {
        get
        {
            if (moment is not null)
            {
                var (start, end) = (moment.Start.ToLocalTime(), moment.End.ToLocalTime());
                return moment.Seconds < 30
                    ? Tr($"{ResourceReport.Day(end)}, {end:HH:mm:ss} · Descarga {TrafficReport.Rate(moment.Received / moment.Seconds)}, subida {TrafficReport.Rate(moment.Sent / moment.Seconds)}")
                    : Tr($"{ResourceReport.Time(start)} a {end:HH:mm} · Descarga {TrafficReport.Size(moment.Received)}, subida {TrafficReport.Size(moment.Sent)}");
            }

            return Slices.Count == 0 ? ""
                : IsLive ? DescribeNow()
                : Tr($"{period.Label} · Descarga {TrafficReport.Size(Slices.Sum(item => item.Received))}, subida {TrafficReport.Size(Slices.Sum(item => item.Sent))}");
        }
    }

    /// <summary>La gráfica en palabras, para los lectores de pantalla.</summary>
    public string ChartSummary => Tr($"Gráfica de descarga y subida. {Title}{(program is null ? "" : Tr($". Proceso destacado: {program}"))}. Con las flechas se elige un momento.");

    public string Note => !IsLive
        ? Tr("Es lo que Windows ha anotado de tu conexión actual, por horas. No incluye el tráfico que no atribuye a ningún programa ni el de otros aparatos de la casa.")
        : (processes.IsMeasuring
            ? Tr("Velocidad media de los últimos 3 segundos. El porcentaje es la parte de cada proceso en todo lo que este equipo mueve por la red ahora.")
            : Tr("Los procesos son los del último minuto, porque Windows no lo dice antes sin permiso. Para verlos segundo a segundo, pulsa Ver procesos en directo."))
            + Tr(" El «resto» no es un programa: es lo que pasa por el cable o el wifi y Windows no asigna a ninguno, como las cabeceras de los paquetes, los pings o las máquinas virtuales.");

    public string Empty => liveProblem.Length > 0 && IsLive ? liveProblem
        : Items.Count > 0 ? ""
        : IsLive ? Tr("Pulsa Ver procesos en directo para verlos segundo a segundo. Windows pedirá permiso.\nSin él, la lista sale en uno o dos minutos y cambia una vez por minuto.")
        : Snapshot?.Period != period ? ""
        : Tr("Windows no ha anotado uso de la red en este periodo.");

    public override string Text => TrafficReport.ToText(Title, Items.Select(item => item.Row));

    /// <summary>En vivo solo se mide mientras el usuario lo ve.</summary>
    public void Watch(bool isVisible)
    {
        this.isVisible = isVisible;
        Watch();
    }

    protected override string Show(UsageSnapshot next, UsageSnapshot? previous)
    {
        // Se ha elegido otro periodo mientras se leía este: ChangeAsync vuelve a leer.
        if (!IsLive && next.Period == period)
        {
            moment = null;
            Build(next);
        }

        return $" · {next.Period.Label}";
    }

    private static UsageSnapshot Read(IUsageReader reader, UsagePeriod period)
    {
        var now = DateTime.Now;
        return new(now, period, period.Hours == 0 ? [] : reader.Read(TrafficReport.Split(now, period.Hours, period.Count), CancellationToken.None));
    }

    private async Task ChangeAsync()
    {
        // Si ya se estaba leyendo otro periodo, RefreshAsync solo espera a esa lectura.
        await RefreshAsync();
        if (!IsLive && Snapshot is { } current && current.Period != period)
        {
            await RefreshAsync();
        }
    }

    private void Watch()
    {
        var shouldWatch = isVisible && IsLive;
        if (shouldWatch == watching is not null)
        {
            return;
        }

        if (watching is { } current)
        {
            watching = null;
            current.Cancel();
            current.Dispose();
            return;
        }

        watching = new CancellationTokenSource();
        _ = WatchAsync(watching.Token);
    }

    private async Task WatchAsync(CancellationToken cancellation)
    {
        // Lo que pase con la pestaña cerrada no se ha medido: se empieza de nuevo y la gráfica deja el hueco.
        var tracker = new ProgramTracker();
        var start = DateTime.UtcNow.AddHours(-1);
        TrafficCounters? previous = null;
        string counterProblem = "", programProblem = "";

        // Windows puede tardar mucho en contestar a esto: la gráfica no lo espera.
        Task<IReadOnlyList<ProgramTraffic>>? asking = null;
        TrafficCounters asked = default;
        Forget(live);
        Forget(livePrograms);
        try
        {
            for (var index = 0; ; index++)
            {
                try
                {
                    var next = await Task.Run(counters.ReadTraffic, cancellation);
                    if (previous is { } before && TrafficSlice.Create(before, next) is { } slice)
                    {
                        Add(live, slice);
                    }

                    previous = next;
                    adapterSpeed = next.Speed;
                    counterProblem = "";
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    counterProblem = Describe(error);
                }

                if (index % ProgramsEvery == 0 && asking is null && previous is { } last && counterProblem.Length == 0 && !processes.IsMeasuring)
                {
                    asked = last;
                    asking = Task.Run(() => reader.Read([(start, last.Time)], cancellation)[0].Programs, cancellation);
                }
                else if (asking is { IsCompleted: true } done)
                {
                    asking = null;
                    try
                    {
                        if (tracker.Add(asked, await done) is { } programs)
                        {
                            Add(livePrograms, programs);
                        }

                        programProblem = "";
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        // El aviso se queda hasta la siguiente lectura, que es dentro de un rato.
                        programProblem = Describe(error);
                    }
                }

                cancellation.ThrowIfCancellationRequested();
                liveProblem = counterProblem.Length > 0 ? counterProblem : processes.IsMeasuring ? "" : programProblem;
                if (!processes.IsMeasuring || counterProblem.Length > 0)
                {
                    // Midiendo procesos, cada medida ya actualiza la pestaña.
                    Build();
                }

                await Task.Delay(interval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // La pestaña ya no está a la vista.
        }

        static void Add(List<TrafficSlice> list, TrafficSlice slice)
        {
            list.Add(slice);
            Forget(list);
        }

        static void Forget(List<TrafficSlice> list)
        {
            var limit = DateTime.UtcNow - Shown;
            list.RemoveAll(item => item.End < limit);
        }

        static string Describe(Exception error) => Tr($"No se puede leer el uso de la red ({error.GetType().Name}): {LineFormatter.ToSingleLine(error.Message)}");
    }

    private void Build() => Build(Snapshot);

    private void Build(UsageSnapshot? current)
    {
        Slices = IsLive ? [.. live] : current?.Period == period ? current.Slices : [];
        Details = !IsLive ? Slices
            : processes.IsMeasuring ? [.. processes.Slices.Where(slice => slice.End > DateTime.UtcNow - Shown)]
            : [.. livePrograms];
        moment = moment is null ? null : Details.FirstOrDefault(slice => slice.Start == moment.Start);
        Place(moment is not null ? TrafficReport.Create([moment])
            : !IsLive ? TrafficReport.Create(Details)
            : processes.IsMeasuring ? TrafficReport.CreateNow(Details, Average, Recent)
            : TrafficReport.CreateNow([.. Details.TakeLast(1).Where(slice => slice.End > DateTime.UtcNow - ProgramsAge)], Recent, Recent));
        Set(ref selectedItem, Items.FirstOrDefault(item => item.Row.Name.Equals(program, StringComparison.OrdinalIgnoreCase)), nameof(SelectedItem));
        foreach (var name in (string[])
        [
            nameof(Period), nameof(IsLive), nameof(Slices), nameof(Details), nameof(Start), nameof(End), nameof(ShowsChart), nameof(Moment), nameof(Program),
            nameof(Title), nameof(ChartSummary), nameof(Note), nameof(Empty),
        ])
        {
            Notify(name);
        }

        ShowAllCommand.Refresh();
    }

    /// <summary>Mueve las filas en vez de cambiarlas por otras.</summary>
    private void Place(IReadOnlyList<TrafficRow> rows)
    {
        isRebuilding = true;
        var names = rows.Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = Items.Count - 1; index >= 0; index--)
        {
            if (!names.Contains(Items[index].Row.Name))
            {
                Items.RemoveAt(index);
            }
        }

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var place = 0;
            while (place < Items.Count && !Items[place].Row.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase))
            {
                place++;
            }

            if (place == Items.Count)
            {
                Items.Insert(HoldsOrder ? place : index, new TrafficItem(row));
                continue;
            }

            if (Items[place].Row != row)
            {
                Items[place].Row = row;
            }

            if (place != index && !HoldsOrder)
            {
                Items.Move(place, index);
            }
        }

        isRebuilding = false;
    }

    private string DescribeNow()
    {
        if (DateTime.UtcNow - End > NowAge)
        {
            return Tr("Midiendo…");
        }

        var last = Slices.Where(slice => slice.End > End - Average).ToList();
        var seconds = last.Sum(slice => slice.Seconds);
        var (received, sent) = (last.Sum(slice => slice.Received) / seconds, last.Sum(slice => slice.Sent) / seconds);
        var written = TrafficReport.ParseSpeed(speedText);
        var speed = written * 1_000_000.0 ?? adapterSpeed;
        var share = speed <= 0 ? ""
            : Tr($" ({ResourceReport.Percent(Math.Min(100, 100 * received * 8 / speed))} de {(written is null ? Tr("tu adaptador") : Tr("tu conexión"))}, {TrafficReport.Rate(speed / 8)})");
        return Tr($"Ahora mismo · Descarga {TrafficReport.Rate(received)}{share}, subida {TrafficReport.Rate(sent)}");
    }

    private void ShowAll()
    {
        moment = null;
        program = null;
        Build();
    }

    // El periodo que debe leer la próxima toma, que se hace fuera del hilo de la ventana.
    private sealed class Request
    {
        public UsagePeriod Period { get; set; } = null!;
    }
}
