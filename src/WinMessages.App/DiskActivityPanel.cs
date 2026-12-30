using WinMessages.Core;

namespace WinMessages.App;

/// <param name="ShowsFiles">Los archivos, en vez de los programas.</param>
public sealed record DiskActivityView(string Label, bool ShowsFiles);

/// <summary>Quién escribe en el disco, segundo a segundo. Solo se mide mientras el usuario lo ve, y no se guarda.</summary>
public sealed class DiskActivityPanel : Observable
{
    private static readonly TimeSpan Shown = TimeSpan.FromMinutes(5);

    // Los programas escriben a golpes: de una en una, las filas bailarían.
    private static readonly TimeSpan Average = TimeSpan.FromSeconds(3);

    private readonly IDiskActivityReader reader;
    private readonly TimeSpan interval;
    private readonly DiskActivityTracker tracker = new();
    private readonly List<TrafficSlice> slices = [];
    private CancellationTokenSource? watching;
    private bool isSampling;
    private DiskReading? last;
    private string problem = "";
    private TrafficSlice? moment;
    private LiveItem<DiskProgramRow>? selectedItem;
    private string? program;
    private DateTime since = DateTime.Now;
    private DiskActivityView view;
    private bool isVisible;

    public DiskActivityPanel(IDiskActivityReader reader, FileWritePanel files, TimeSpan interval)
    {
        Files = files;
        view = Views[0];
        files.Started += () => View = Views[1];
        (this.reader, this.interval) = (reader, interval);
        RefreshCommand = new Command(() => _ = SampleAsync(), () => true);
        ShowAllCommand = new Command(ShowAll, () => moment is not null || program is not null);
        ForgetCommand = new Command(Forget, () => tracker.Totals.Count > 0);
    }

    /// <summary>En qué archivos se escribe, si el usuario lo ha pedido.</summary>
    public FileWritePanel Files { get; }

    public IReadOnlyList<DiskActivityView> Views { get; } = [new(Tr("Programas"), false), new(Tr("Archivos"), true)];

    /// <summary>Qué enseña la lista.</summary>
    public DiskActivityView View
    {
        get => view;
        set
        {
            // La lista de opciones quita la elección al redibujarse.
            if (value is not null && value != view)
            {
                Set(ref view, value);
                Files.IsVisible = isVisible && value.ShowsFiles;
                Notify(nameof(ShowsPrograms));
                Notify(nameof(ShowsFiles));
            }
        }
    }

    public bool ShowsPrograms => !view.ShowsFiles;

    public bool ShowsFiles => view.ShowsFiles;

    public Command RefreshCommand { get; }

    /// <summary>Quita el momento y el programa elegidos.</summary>
    public Command ShowAllCommand { get; }

    /// <summary>Pone los totales a cero.</summary>
    public Command ForgetCommand { get; }

    /// <summary>Un tramo por segundo: lo recibido es lo leído y lo enviado, lo escrito.</summary>
    public IReadOnlyList<TrafficSlice> Slices { get; private set; } = [];

    /// <summary>En UTC.</summary>
    public DateTime End => Slices.Count == 0 ? DateTime.UnixEpoch : Slices[^1].End;

    public DateTime Start => Slices.Count == 0 ? DateTime.UnixEpoch : End - Shown;

    public bool ShowsChart => Slices.Count > 0;

    /// <summary>Segundo elegido en la gráfica: la lista muestra quién escribía entonces.</summary>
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

    public LiveList<DiskProgramRow> Items { get; } = new(row => row.Name);

    public LiveItem<DiskProgramRow>? SelectedItem
    {
        get => selectedItem;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide Build.
            if (!Items.IsPlacing && value is not null && !ReferenceEquals(value, selectedItem))
            {
                Set(ref selectedItem, value);
                program = value.Row.Name;
                Files.Program = program;
                Notify(nameof(Program));
                Notify(nameof(ChartSummary));
                ShowAllCommand.Refresh();
            }
        }
    }

    public string Title
    {
        get
        {
            if (moment is not null)
            {
                var time = moment.End.ToLocalTime();
                return Tr($"{ResourceReport.Day(time)}, {time:HH:mm:ss} · El disco escribía {Rate(moment.Sent / moment.Seconds)} y leía {Rate(moment.Received / moment.Seconds)}");
            }

            var recent = Slices.Where(slice => slice.End > End - Average).ToList();
            var seconds = recent.Sum(slice => slice.Seconds);
            return recent.Count == 0 ? "" : Tr($"Ahora mismo · El disco escribe {Rate(recent.Sum(slice => slice.Sent) / seconds)} y lee {Rate(recent.Sum(slice => slice.Received) / seconds)}");
        }
    }

    /// <summary>La gráfica en palabras, para los lectores de pantalla.</summary>
    public string ChartSummary => Tr($"Gráfica de lo que escribe y lee el disco. {Title}{(program is null ? "" : Tr($". Programa destacado: {program}"))}. Con las flechas se elige un momento.");

    public string Status => Tr($"En vivo: se mide cada segundo. Totales desde las {since:HH:mm:ss}");

    public string Note => Tr("«Pide escribir» es lo que cada programa manda guardar, y puede sumar más de lo que escribe el disco: Windows retiene una parte en la memoria, y se cuenta también lo que unos programas se pasan a otros. No salen los archivos que un programa abre directamente en la memoria.");

    /// <summary>Lo que no se ha podido medir.</summary>
    public string Notice => problem.Length > 0 ? problem
        : last is null ? ""
        : last.Programs is null ? Tr("No se sabe qué programa escribe: esta versión de Windows no da el dato como se esperaba.")
        : last.Disk is null ? Tr("Windows no dice cuánto escribe el disco. Los programas sí se pueden ver.")
        : "";

    public string Empty => Items.Count > 0 || Notice.Length > 0 ? "" : Slices.Count == 0 ? Tr("Midiendo…") : Tr("Ningún programa ha escrito ni leído nada todavía.");

    public string Text => ShowsFiles ? Files.Text : DiskActivityReport.ToText(Title, Note, Items.Select(item => item.Row));

    /// <summary>Empieza o deja de medir.</summary>
    public void Watch(bool isVisible)
    {
        this.isVisible = isVisible;
        Files.IsVisible = isVisible && ShowsFiles;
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

    public async Task SampleAsync()
    {
        if (isSampling)
        {
            return;
        }

        isSampling = true;
        try
        {
            var isFirst = last is null;
            last = await Task.Run(reader.Read);
            problem = "";
            if (isFirst)
            {
                since = DateTime.Now;
            }

            if (tracker.Add(last) is { } slice)
            {
                slices.Add(slice);
            }

            slices.RemoveAll(item => item.End < last.Time - Shown);
        }
        catch (Exception error)
        {
            // Se reintenta en la siguiente.
            problem = Tr($"No se puede leer el uso del disco ({error.GetType().Name}): {LineFormatter.ToSingleLine(error.Message)}");
        }
        finally
        {
            isSampling = false;
        }

        Build();
    }

    private static string Rate(double bytesPerSecond) => DiskActivityReport.Rate(bytesPerSecond);

    private async Task WatchAsync(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                await SampleAsync();
                await Task.Delay(interval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // La pestaña ya no está a la vista.
        }
    }

    private void Build()
    {
        Slices = [.. slices];
        moment = moment is null ? null : Slices.FirstOrDefault(slice => slice.Start == moment.Start);
        Items.Place(moment is null ? DiskActivityReport.CreateNow(Slices, tracker.Totals, Average) : DiskActivityReport.CreateAt(moment, tracker.Totals));
        selectedItem = Items.Find(program);
        Notify("");
        ShowAllCommand.Refresh();
        ForgetCommand.Refresh();
    }

    private void ShowAll()
    {
        (moment, program) = (null, null);
        Files.Program = null;
        Build();
    }

    private void Forget()
    {
        Files.Forget();
        tracker.Forget();
        since = DateTime.Now;
        Build();
    }
}
