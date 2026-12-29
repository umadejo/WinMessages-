using WinMessages.Core;

namespace WinMessages.App;

/// <param name="Days">Días del historial, o <c>null</c> para ver solo lo leído con la pestaña abierta.</param>
public sealed record TemperaturePeriod(string Label, int? Days);

/// <param name="Recorder"><c>null</c> si no se ha podido preguntar a Windows.</param>
/// <param name="HistoryError">Por qué no se ha podido leer el historial, o vacío.</param>
public sealed record TemperatureSnapshot(DateTime Time, TemperatureSample Now, IReadOnlyList<TemperatureSample> History, RecorderState? Recorder, string HistoryError);

/// <summary>Fila de la tabla. Cambia por dentro con cada lectura, para que la lista no pierda la elección ni el teclado.</summary>
public sealed class TemperatureItem(TemperatureRow row) : Observable
{
    private TemperatureRow row = row;

    public TemperatureRow Row
    {
        get => row;
        set => Set(ref row, value);
    }
}

/// <summary>Temperatura actual, media, máxima y mínima de los componentes que la dan.</summary>
public sealed class TemperaturePanel : RecorderPanel<TemperatureSnapshot>
{
    // Un día entero con la pestaña abierta.
    private const int MaxSession = 17_280;

    private readonly ITemperatureReader reader;
    private readonly TimeSpan interval;
    private readonly List<TemperatureSample> session = [];
    private IReadOnlyList<TemperatureSample> samples = [];
    private TemperaturePeriod period;
    private bool hasChosenPeriod;
    private TemperatureItem? selectedItem;
    private string? component;
    private bool isRebuilding;
    private bool isSampling;
    private CancellationTokenSource? watching;

    /// <param name="interval">Cada cuánto se lee con la pestaña a la vista.</param>
    public TemperaturePanel(ITemperatureReader reader, IHistoryStore store, IRecorderTask task, bool isAllowed, TimeSpan interval)
        : base(() => Read(reader, store, task), snapshot => snapshot.Time, Tr("las temperaturas"), store, task, isAllowed)
    {
        this.reader = reader;
        this.interval = interval;
        period = Periods[0];
    }

    public IReadOnlyList<TemperaturePeriod> Periods { get; } =
        [new(Tr("Desde que abriste la pestaña"), null), new(Tr("Últimas 24 horas"), 1), new(Tr($"Últimos {ResourceHistory.Days} días"), ResourceHistory.Days)];

    public TemperaturePeriod Period
    {
        get => period;
        set
        {
            // La lista de opciones quita la elección al redibujarse.
            if (value is not null && value != period)
            {
                hasChosenPeriod = true;
                period = value;
                Build(Snapshot);
                Notify("");
            }
        }
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<TemperatureItem> Items { get; } = new([]);

    public TemperatureItem? SelectedItem
    {
        get => selectedItem;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide Build.
            if (!isRebuilding && value is not null)
            {
                component = value.Row.Name;
                Set(ref selectedItem, value);
                BuildPoints();
                NotifyChart();
            }
        }
    }

    /// <summary>Valores del componente elegido.</summary>
    public IReadOnlyList<SeriesPoint> Points { get; private set; } = [];

    public double? Limit => selectedItem?.Row.Limit;

    /// <summary>En UTC.</summary>
    public DateTime End => session.Count == 0 ? DateTime.UnixEpoch : session[^1].Time;

    /// <summary>Al principio se ven 5 minutos, para que la línea no se estire hasta llenar la gráfica.</summary>
    public DateTime Start => period.Days is { } days ? End.AddDays(-days)
        : session.Count > 0 && session[0].Time < End.AddMinutes(-5) ? session[0].Time
        : End.AddMinutes(-5);

    public TimeSpan MaxGap => period.Days is null ? TimeSpan.FromSeconds(30) : ResourceSample.MaxGap;

    public bool ShowsChart => Points.Count > 0;

    public string Title => session.Count == 0 ? "" : Tr($"{period.Label} · Última lectura: {End.ToLocalTime():HH:mm:ss}");

    public string ChartTitle => component is null || !ShowsChart ? "" : component;

    /// <summary>La gráfica en palabras, para los lectores de pantalla.</summary>
    public string ChartSummary => selectedItem?.Row is not { } row ? Tr("Gráfica de temperatura")
        : Tr($"Gráfica de temperatura de {row.Name}. {period.Label}: media {row.AverageText}, máxima {row.MaxText}, mínima {row.MinText}. Con las flechas se recorren las lecturas.");

    public string Note => TemperatureReport.Missing;

    public string Empty => session.Count == 0 || Items.Count > 0 ? "" : Tr("Ningún componente de este equipo da su temperatura a Windows.");

    public override string Text => TemperatureReport.ToText(Title, Items.Select(item => item.Row));

    protected override RecorderState? Recorder => Snapshot?.Recorder;

    protected override string HistoryError => Snapshot?.HistoryError ?? "";

    protected override int StoredCount => Snapshot?.History.Count ?? 0;

    /// <summary>Empieza o deja de leer cada pocos segundos. Solo se lee mientras el usuario lo ve.</summary>
    public void Watch(bool isVisible)
    {
        if (isVisible == watching is not null)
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

    /// <summary>Lee solo las temperaturas, sin volver a abrir el historial.</summary>
    public async Task SampleAsync()
    {
        if (isSampling || IsReading || !HasReport)
        {
            return;
        }

        isSampling = true;
        try
        {
            var next = await Task.Run(reader.Read);

            // Una toma completa terminada entre medias puede ser más reciente.
            if (next.Time > End)
            {
                Add(next);
                Build(Snapshot);
                NotifyChart();
                Notify(nameof(Title));
            }
        }
        catch (Exception)
        {
            // Se reintenta en la siguiente. La hora de la última lectura está a la vista.
        }
        finally
        {
            isSampling = false;
        }
    }

    protected override string Show(TemperatureSnapshot next, TemperatureSnapshot? previous)
    {
        if (!hasChosenPeriod)
        {
            // Con historial, la media y la máxima dicen más que las de un momento.
            period = Periods[next.History.Count > 1 ? 1 : 0];
        }

        ForgetResult();
        Add(next.Now);
        Build(next);
        return Tr($" · Con la pestaña a la vista se lee cada {interval.TotalSeconds:0} segundos{(next.History.Count == 0 ? "" : Tr($" · Anotaciones guardadas: {next.History.Count}"))}");
    }

    private static TemperatureSnapshot Read(ITemperatureReader reader, IHistoryStore store, IRecorderTask task)
    {
        var now = reader.Read();
        var (history, state, error) = ReadStored(() => store.LoadTemperatures(now.Time.AddDays(-ResourceHistory.Days)), task);
        return new(DateTime.Now, now, history, state, error);
    }

    private async Task WatchAsync(CancellationToken cancellation)
    {
        try
        {
            await SampleAsync();
            while (true)
            {
                await Task.Delay(interval, cancellation);
                await SampleAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // La pestaña ya no está a la vista.
        }
    }

    private void Add(TemperatureSample sample)
    {
        if (session.Count > 0 && sample.Time <= End)
        {
            return;
        }

        session.Add(sample);
        if (session.Count > MaxSession)
        {
            session.RemoveAt(0);
        }
    }

    private void Build(TemperatureSnapshot? current)
    {
        if (current is null || session.Count == 0)
        {
            return;
        }

        samples = period.Days is not { } days ? [.. session]
            : [.. current.History.Concat(session).Where(sample => sample.Time >= End.AddDays(-days) && sample.Time <= End).OrderBy(sample => sample.Time)];
        var rows = TemperatureReport.Create(samples, session[^1]);
        if (rows.Select(row => row.Name).SequenceEqual(Items.Select(item => item.Row.Name)))
        {
            for (var index = 0; index < rows.Count; index++)
            {
                Items[index].Row = rows[index];
            }
        }
        else
        {
            isRebuilding = true;
            Items.Replace(rows.Select(row => new TemperatureItem(row)));
            isRebuilding = false;
        }

        Set(ref selectedItem, Items.FirstOrDefault(item => item.Row.Name.Equals(component, StringComparison.OrdinalIgnoreCase)) ?? Items.FirstOrDefault(), nameof(SelectedItem));
        component = selectedItem?.Row.Name ?? component;
        BuildPoints();
    }

    private void BuildPoints() => Points = TemperatureReport.GetPoints(samples, component);

    private void NotifyChart()
    {
        foreach (var name in (string[])[nameof(Points), nameof(Limit), nameof(Start), nameof(End), nameof(MaxGap), nameof(ShowsChart), nameof(ChartTitle), nameof(ChartSummary), nameof(Empty)])
        {
            Notify(name);
        }
    }
}
