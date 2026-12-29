using WinMessages.Core;

namespace WinMessages.App;

/// <param name="Days">Días del historial, o <c>null</c> para ver el consumo de ahora.</param>
public sealed record ResourcePeriod(string Label, int? Days);

/// <param name="Recorder"><c>null</c> si no se ha podido preguntar a Windows.</param>
/// <param name="HistoryError">Por qué no se ha podido leer el historial, o vacío.</param>
public sealed record ResourceSnapshot(DateTime Time, ResourceSample Now, IReadOnlyList<ResourceSample> History, RecorderState? Recorder, string HistoryError);

/// <summary>Programas que más procesador y memoria usan, ahora y en los últimos días.</summary>
public sealed class ResourcePanel : RecorderPanel<ResourceSnapshot>
{
    private ResourcePeriod period;
    private bool isVisible;
    private IReadOnlyList<ResourceSample> samples = [];
    private ResourceSample? moment;
    private ResourceRow? selectedRow;
    private string? program;
    private bool isRebuilding;

    /// <param name="live">Barras en directo de «Ahora».</param>
    /// <param name="wait">Separación entre las dos lecturas con las que se mide el consumo de ahora.</param>
    public ResourcePanel(IResourceReader reader, IHistoryStore store, IRecorderTask task, LoadPanel live, CachePanel cache, bool isAllowed, TimeSpan wait)
        : base(() => Read(reader, store, task, wait), snapshot => snapshot.Time, Tr("el uso de recursos"), store, task, isAllowed)
    {
        Live = live;
        Cache = cache;
        cache.PropertyChanged += (_, _) =>
        {
            Notify(nameof(ShowsCache));
            Notify(nameof(ShowsPrograms));
        };
        period = Periods[0];
        ShowAllCommand = new Command(ShowAll, () => moment is not null || program is not null);
    }

    public IReadOnlyList<ResourcePeriod> Periods { get; } =
        [new(Tr("Ahora"), null), new(Tr("Últimas 24 horas"), 1), new(Tr($"Últimos {ResourceHistory.Days} días"), ResourceHistory.Days)];

    public LoadPanel Live { get; }

    public CachePanel Cache { get; }

    public bool ShowsLive => period.Days is null;

    /// <summary>La lista de la caché ocupa el sitio de la de programas.</summary>
    public bool ShowsCache => ShowsLive && Cache.IsShown;

    public bool ShowsPrograms => !ShowsCache;

    /// <summary>Quita el momento y el programa elegidos.</summary>
    public Command ShowAllCommand { get; }

    public ResourcePeriod Period
    {
        get => period;
        set
        {
            // La lista de opciones quita la elección al redibujarse.
            if (value is not null && value != period)
            {
                period = value;
                moment = null;
                Build(Snapshot);
                Notify("");
                Watch(isVisible);
            }
        }
    }

    /// <summary>Muestras de la gráfica.</summary>
    public IReadOnlyList<ResourceSample> Samples => samples;

    public DateTime Start => End.AddDays(-(period.Days ?? 1));

    /// <summary>En UTC.</summary>
    public DateTime End => Snapshot?.Now.Time ?? DateTime.UnixEpoch;

    public bool ShowsChart => period.Days is not null && samples.Count > 0;

    /// <summary>La lista resume un periodo, y no un solo momento.</summary>
    public bool ShowsPeriod => ShowsChart && moment is null;

    /// <summary>Momento elegido en la gráfica: la lista muestra quién consumía entonces.</summary>
    public ResourceSample? Moment
    {
        get => moment;
        set
        {
            if (!ReferenceEquals(moment, value))
            {
                moment = value;
                BuildRows(Snapshot);
                Notify("");
                ShowAllCommand.Refresh();
            }
        }
    }

    /// <summary>Programa que se destaca en la gráfica, aunque no esté en la lista del momento elegido.</summary>
    public string? Program => program;

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<ResourceRow> Rows { get; } = new([]);

    public ResourceRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide BuildRows.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                if (value is not null)
                {
                    program = value.Name;
                    Notify(nameof(Program));
                    Notify(nameof(ChartSummary));
                    ShowAllCommand.Refresh();
                }
            }
        }
    }

    /// <summary>Qué muestra la lista.</summary>
    public string Title => Snapshot is null ? ""
        : moment is not null ? $"{FormatTime(moment.Time)} · {ResourceReport.Describe(moment)}"
        : period.Days is null ? Tr($"Programas a las {Snapshot.Time:HH:mm:ss} · {ResourceReport.Describe(Snapshot.Now)}")
        : samples.Count == 0 ? ""
        : Tr($"{period.Label} · Media: CPU {ResourceReport.Percent(samples.Average(sample => sample.Cpu))}, memoria RAM {ResourceReport.Size(samples.Average(sample => (double)sample.UsedMemory))}"
            + $" de {ResourceReport.Size(samples[^1].TotalMemory)}");

    /// <summary>La gráfica en palabras, para los lectores de pantalla.</summary>
    public string ChartSummary => Tr($"Gráfica de CPU y memoria RAM. {Title}{(program is null ? "" : Tr($". Programa destacado: {program}"))}. Con las flechas se elige un momento.");

    public string Empty => Snapshot is null || period.Days is null || samples.Count > 0 ? ""
        : Snapshot.Recorder == RecorderState.On ? Tr("Todavía no hay anotaciones de este periodo.\nPulsa Actualizar recursos dentro de unos minutos.")
        : Tr("No hay anotaciones de este periodo.\nWindows no guarda este dato: la gráfica empieza cuando pulses Activar registro.");

    public override string Text => ShowsLive && Live.Text.Length > 0
        ? string.Join(Environment.NewLine, Live.Text, "", ShowsCache ? Cache.Text : ResourceReport.ToText(Title, Rows))
        : ResourceReport.ToText(Title, Rows);

    protected override RecorderState? Recorder => Snapshot?.Recorder;

    protected override string HistoryError => Snapshot?.HistoryError ?? "";

    protected override int StoredCount => Snapshot?.History.Count ?? 0;

    /// <summary>La pestaña se ve o ha dejado de verse. Las barras solo se leen a la vista.</summary>
    public void Watch(bool isVisible)
    {
        this.isVisible = isVisible;
        Live.Watch(isVisible && ShowsLive);
    }

    protected override string Show(ResourceSnapshot next, ResourceSnapshot? previous)
    {
        ForgetResult();
        Build(next);
        return next.History.Count == 0 ? "" : Tr($" · Anotaciones guardadas: {next.History.Count}");
    }

    private static ResourceSnapshot Read(IResourceReader reader, IHistoryStore store, IRecorderTask task, TimeSpan wait)
    {
        var first = reader.Read();
        Thread.Sleep(wait);
        var now = ResourceSample.Create(first, reader.Read());

        var (history, state, error) = ReadStored(() => store.Load(now.Time.AddDays(-ResourceHistory.Days)), task);
        return new(DateTime.Now, now, history, state, error);
    }

    private static string FormatTime(DateTime time) => ResourceReport.Time(time.ToLocalTime());

    private void Build(ResourceSnapshot? current)
    {
        samples = current is null || period.Days is not { } days ? []
            : [.. current.History.Where(sample => sample.Time >= current.Now.Time.AddDays(-days) && sample.Time <= current.Now.Time)];

        // El momento elegido se conserva si sigue en el periodo.
        moment = moment is null ? null : samples.FirstOrDefault(sample => sample.Time == moment.Time);
        BuildRows(current);
        RefreshButtons();
    }

    private void BuildRows(ResourceSnapshot? current)
    {
        isRebuilding = true;
        Rows.Replace(moment is not null ? ResourceReport.Create(moment)
            : period.Days is not null ? ResourceReport.Create(samples)
            : current is not null ? ResourceReport.Create(current.Now).Select(row => row with { Paging = Live.GetPagingTotal(row.Name) })
            : []);
        isRebuilding = false;
        Set(ref selectedRow, Rows.FirstOrDefault(row => row.Name.Equals(program, StringComparison.OrdinalIgnoreCase)), nameof(SelectedRow));
    }

    private void ShowAll()
    {
        moment = null;
        program = null;
        BuildRows(Snapshot);
        Notify("");
        ShowAllCommand.Refresh();
    }

    protected override void RefreshButtons()
    {
        base.RefreshButtons();
        ShowAllCommand.Refresh();
    }
}
