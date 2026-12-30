using System.Collections.ObjectModel;
using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Día de la lista.</summary>
public sealed record JournalDayOption(JournalFile? File, string Label)
{
    public string Path => File?.Path ?? "";
}

/// <summary>Gráfica que se puede poner y quitar.</summary>
public sealed class JournalChartOption(JournalChartKind kind, bool isOn, Action changed) : Observable
{
    private bool isOn = isOn;

    public JournalChartKind Kind => kind;

    public string Label => JournalReport.NameOf(kind);

    public bool IsOn
    {
        get => isOn;
        set
        {
            Set(ref isOn, value);
            changed();
        }
    }
}

/// <summary>Núcleo que se puede ver en grande.</summary>
/// <param name="Index">Desde 0, o <see cref="JournalPanel.AllCores"/>.</param>
public sealed record JournalCoreOption(int Index, string Label);

/// <summary>Botón que enseña un rato de una duración fija.</summary>
public sealed record JournalLengthOption(TimeSpan Length, string Label, Command Command);

/// <summary>Registros detallados: ver un día, ampliarlo y saber qué programas trabajaban en cada momento.</summary>
public sealed class JournalPanel : Observable
{
    /// <summary>Lo menos que se puede ver: unas pocas muestras.</summary>
    private static readonly TimeSpan MinRange = TimeSpan.FromSeconds(10);

    /// <summary>Todos los núcleos, cada uno en su gráfica.</summary>
    public const int AllCores = -1;

    /// <summary>Pestaña del registro y la carpeta. Antes van el resumen y una por cada <see cref="JournalChartKind"/>.</summary>
    public static readonly int SetupTab = Enum.GetValues<JournalChartKind>().Length + 1;

    /// <summary>Pestaña del disco, que lleva dentro también lo de ahora y lo que ocupa.</summary>
    public const int DiskTab = (int)JournalChartKind.Disk + 1;

    // Un NAS apagado puede tardar mucho en no contestar.
    private static readonly TimeSpan CopiesTimeout = TimeSpan.FromSeconds(10);

    private readonly IJournalStore store;
    private readonly bool isAllowed;
    private CancellationTokenSource? reading;
    private CancellationTokenSource? counting;
    private Task current = Task.CompletedTask;
    private ObservableCollection<JournalDayOption> days = [];
    private JournalDayOption? selectedDay;
    private JournalDay? day;
    private DateTime start = DateTime.UnixEpoch;
    private DateTime end = DateTime.UnixEpoch;
    private DateTime? moment;
    private string? program;
    private JournalRow? selectedRow;
    private bool isRebuilding;
    private bool isListed;
    private int tab;
    private int core = AllCores;
    private bool showsPrograms = true;
    private IReadOnlyList<JournalProgram> programs = [];
    private bool isCountedMoment;
    private JournalColumns columns = JournalRows.GetColumns(JournalChartKind.Cpu, isMoment: false);
    private IReadOnlyList<JournalCoreOption> coreOptions = [];
    private string status = "";
    private string copies = "";
    private string notice = "";
    private string shownPath = "";

    public JournalPanel(IJournalStore store, IRecorderTask task, INetworkProbe probe, IBrowser browser, bool isAllowed)
    {
        this.store = store;
        this.isAllowed = isAllowed;
        Setup = new JournalSetup(store, task, probe, browser, isAllowed);
        Setup.Changed += () => _ = RefreshAsync();
        Charts = [.. Enum.GetValues<JournalChartKind>().Select(kind => new JournalChartOption(kind, kind is not (JournalChartKind.Cores or JournalChartKind.Paging or JournalChartKind.Temperatures), OnChartsChanged))];
        RefreshCommand = new Command(() => _ = RefreshAsync(), () => !IsReading);
        CancelCommand = new Command(() => reading?.Cancel(), () => IsReading);
        ZoomInCommand = new Command(() => Zoom(Center, 0.5), () => day is not null && end - start > MinRange);
        ZoomOutCommand = new Command(() => Zoom(Center, 2), () => IsZoomed);
        ShowAllCommand = new Command(ShowAll, () => IsZoomed);
        BackCommand = new Command(() => Move(-0.5), () => day is not null && start > Limits.Start);
        ForwardCommand = new Command(() => Move(0.5), () => day is not null && end < Limits.End);
        Lengths =
        [
            CreateLength(TimeSpan.FromMinutes(1), Tr("1 minuto")), CreateLength(TimeSpan.FromMinutes(10), Tr("10 minutos")),
            CreateLength(TimeSpan.FromHours(1), Tr("1 hora")), CreateLength(TimeSpan.FromHours(6), Tr("6 horas")),
        ];
        AllCoresCommand = new Command(() => Core = AllCores, () => Core != AllCores);
        ToggleProgramsCommand = new Command(() => ShowsPrograms = !ShowsPrograms, () => true);
        PeakCommand = new Command(GoToPeak, () => selectedRow?.Time is not null);
        ForgetCommand = new Command(() => (Program, Moment) = (null, null), () => moment is not null || program is not null);
    }

    /// <summary>Activar el registro, la carpeta y su prueba.</summary>
    public JournalSetup Setup { get; }

    public Command RefreshCommand { get; }

    public Command CancelCommand { get; }

    public Command ZoomInCommand { get; }

    public Command ZoomOutCommand { get; }

    public Command ShowAllCommand { get; }

    public Command BackCommand { get; }

    public Command ForwardCommand { get; }

    /// <summary>Quita el momento y el programa elegidos.</summary>
    public Command ForgetCommand { get; }

    /// <summary>Elige el momento en que el programa elegido hizo más.</summary>
    public Command PeakCommand { get; }

    public IReadOnlyList<JournalChartOption> Charts { get; }

    /// <summary>Lo que se dibuja: lo marcado en el resumen o, en las demás pestañas, lo suyo.</summary>
    public IReadOnlyList<JournalChartKind> Kinds =>
        IsDetailed ? [(JournalChartKind)(tab - 1)] : [.. Charts.Where(chart => chart.IsOn).Select(chart => chart.Kind)];

    /// <summary>Pestaña abierta: 0, el resumen; después, una por cada <see cref="JournalChartKind"/>, y <see cref="SetupTab"/>.</summary>
    public int Tab
    {
        get => tab;
        set
        {
            // Sin pestaña, la ventana la está cambiando.
            if (value >= 0 && value <= SetupTab && value != tab)
            {
                Set(ref tab, value);
                BuildRows();
                foreach (var name in (string[])[nameof(IsSummary), nameof(IsDetailed), nameof(ShowsCores), nameof(Kinds), nameof(ChartSummary), nameof(Title)])
                {
                    Notify(name);
                }
            }
        }
    }

    public bool IsSummary => tab == 0;

    /// <summary>Un solo elemento, con todo el sitio y más detalle.</summary>
    public bool IsDetailed => tab > 0 && tab < SetupTab;

    public bool ShowsCores => IsDetailed && Kinds[0] == JournalChartKind.Cores;

    public IReadOnlyList<JournalCoreOption> CoreOptions
    {
        get
        {
            // Mientras sean los mismos, la misma lista: si no, la ventana perdería la elección.
            var count = day?.Cores ?? 0;
            return coreOptions.Count == count + 1 ? coreOptions
                : coreOptions = [new(AllCores, Tr("Todos los núcleos")), .. Enumerable.Range(0, count).Select(index => new JournalCoreOption(index, JournalReport.CoreName(index)))];
        }
    }

    public JournalCoreOption SelectedCore
    {
        get => CoreOptions[Core + 1];
        set => Core = value?.Index ?? Core;
    }

    /// <summary>Núcleo que se ve en grande, o <see cref="AllCores"/>.</summary>
    public int Core
    {
        get => core < (day?.Cores ?? 0) ? core : AllCores;
        set
        {
            Set(ref core, value);
            Notify(nameof(SelectedCore));
            Notify(nameof(ChartSummary));
            AllCoresCommand.Refresh();
        }
    }

    public Command AllCoresCommand { get; }

    /// <summary>Duraciones que se ven con un botón.</summary>
    public IReadOnlyList<JournalLengthOption> Lengths { get; }

    /// <summary>La lista de programas se puede quitar, para dejar todo el sitio a las gráficas.</summary>
    public bool ShowsPrograms
    {
        get => showsPrograms;
        set
        {
            Set(ref showsPrograms, value);
            Notify(nameof(ProgramsLabel));
        }
    }

    public string ProgramsLabel => ShowsPrograms ? Tr("Ocultar programas") : Tr("Mostrar programas");

    public Command ToggleProgramsCommand { get; }

    public bool IsReading => reading is not null;

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Lo que falla sin impedir ver lo demás, como un NAS apagado.</summary>
    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    public ObservableCollection<JournalDayOption> Days => days;

    public JournalDayOption? SelectedDay
    {
        get => selectedDay;
        set
        {
            // Al cambiar la lista, la ventana quita la elección: no es el usuario.
            if (!isListed || value is null || value == selectedDay)
            {
                return;
            }

            Set(ref selectedDay, value);
            _ = RestartAsync(value);
        }
    }

    public JournalDay? Day => day;

    public bool HasDay => day is not null;

    /// <summary>En UTC, como <see cref="End"/>.</summary>
    public DateTime Start => start;

    public DateTime End => end;

    public bool IsZoomed => day is not null && (start > Limits.Start || end < Limits.End);

    /// <summary>Muestra elegida: la lista enseña solo ese momento.</summary>
    public DateTime? Moment
    {
        get => moment;
        set
        {
            Set(ref moment, value);
            ForgetCommand.Refresh();
            _ = CountAsync();
        }
    }

    /// <summary>Programa que se destaca en las gráficas.</summary>
    public string? Program
    {
        get => program;
        private set
        {
            Set(ref program, value);
            ForgetCommand.Refresh();
            if (value is null)
            {
                Set(ref selectedRow, null, nameof(SelectedRow));
                PeakCommand.Refresh();
            }
        }
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<JournalRow> Rows { get; } = new([]);

    /// <summary>Títulos de las columnas, que cambian con la pestaña y al elegir un momento.</summary>
    public JournalColumns Columns
    {
        get => columns;
        private set
        {
            if (value != columns)
            {
                Set(ref columns, value);
            }
        }
    }

    /// <summary>En el resumen, el que más de cada cosa y cuándo. En las demás, qué dice y qué no la lista.</summary>
    public string Note => day is null ? "" : IsSummary ? isCountedMoment ? "" : JournalRows.DescribeLeaders(programs) : JournalRows.Describe(day, ShownKind);

    public JournalRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (!isRebuilding && value is not null)
            {
                Set(ref selectedRow, value);
                PeakCommand.Refresh();
                Program = value.Name;
            }
        }
    }

    /// <summary>De qué equipo es y cada cuánto se anotó.</summary>
    public string About => day is null ? "" : JournalReport.Describe(day);

    /// <summary>Qué tramo se ve.</summary>
    public string RangeText => day is null ? "" : Tr($"Se ve {JournalReport.Range(start, end)} ({JournalReport.Duration(end - start)})");

    public string Title => day is null ? ""
        : moment is { } time ? $"{time.ToLocalTime():HH:mm:ss} · {JournalReport.Describe(day, day.FindNearest(time), ShownKind)}"
        : Tr($"Programas {JournalReport.Range(start, end)}");

    /// <summary>Las gráficas en palabras, para los lectores de pantalla.</summary>
    public string ChartSummary => day is null ? "" : Tr($"Gráficas del registro: {string.Join(", ", Kinds.Select(JournalReport.NameOf))}. {RangeText}. Con las flechas se elige un momento y la lista enseña sus programas.");

    public string Empty => day is not null || IsReading ? ""
        : Days.Count > 0 ? Tr("Elige un día.")
        : Setup.IsOn ? Tr("Todavía no hay nada anotado.\nPulsa Actualizar registro dentro de unos segundos.")
        : Tr("No hay registros.\nActívalos en la pestaña Registro y carpeta, o abre un archivo de otro equipo.");

    /// <summary>Texto para copiar.</summary>
    public string Text => day is null ? "" : JournalReport.ToText(day, start, end, JournalRows.ToText(Title, Columns, Rows));

    private JournalChartKind? ShownKind => IsDetailed ? (JournalChartKind)(tab - 1) : null;

    private (DateTime Start, DateTime End) Limits => day is not { Times.Count: > 0 } ? (DateTime.UnixEpoch, DateTime.UnixEpoch)
        : (day.Times[0], day.Times[^1] - day.Times[0] < MinRange ? day.Times[0] + MinRange : day.Times[^1]);

    private DateTime Center => moment is { } time && time > start && time < end ? time : start + ((end - start) / 2);

    /// <summary>Primera lectura, al abrir la pestaña.</summary>
    public Task OpenAsync() => isListed || IsReading ? Task.CompletedTask : RefreshAsync();

    /// <summary>Busca los días guardados y vuelve a leer el que se ve. Si ya se está leyendo, espera a que termine.</summary>
    public Task RefreshAsync() => IsReading ? current : current = ReadAsync(ListAsync);

    /// <summary>Abre un registro suelto, también de otro equipo.</summary>
    public async Task OpenFileAsync(string path)
    {
        await StopReadingAsync();
        await (current = ReadAsync(_ =>
        {
            var found = Days.FirstOrDefault(option => option.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (found is null)
            {
                found = new(new(DateTime.MinValue, path, 0, IsLocal: false), LineFormatter.ToSingleLine(Path.GetFileName(path)));
                Days.Insert(0, found);
            }

            return Task.FromResult<JournalDayOption?>(found);
        }));
    }

    /// <summary>Amplía o reduce alrededor de un momento, que se queda en su sitio.</summary>
    public void Zoom(DateTime center, double factor)
    {
        if (day is not null)
        {
            var length = (end - start) * factor;
            length = length < MinRange ? MinRange : length;
            var share = (center - start) / (end - start);
            var first = center - (length * share);
            Show(first, first + length);
        }
    }

    /// <summary>Enseña un tramo, sin salirse del día.</summary>
    public void Show(DateTime first, DateTime last)
    {
        if (day is null)
        {
            return;
        }

        var (low, high) = Limits;
        if (last - first < MinRange)
        {
            var middle = first + ((last - first) / 2);
            (first, last) = (middle - (MinRange / 2), middle + (MinRange / 2));
        }

        // Al llegar al borde se conserva la anchura, si cabe.
        (first, last) = first < low ? (low, last + (low - first)) : last > high ? (first - (last - high), high) : (first, last);
        (start, end) = (first < low ? low : first, last > high ? high : last);
        if (moment < start || moment > end)
        {
            moment = null;
            Notify(nameof(Moment));
        }

        RefreshRange();
        _ = CountAsync();
    }

    /// <summary>Enseña un rato de esa duración, alrededor de lo que se está mirando.</summary>
    public void ShowLength(TimeSpan length)
    {
        if (day is null)
        {
            return;
        }

        // Con el día entero y sin nada elegido, lo último anotado: el centro no dice nada.
        var center = moment is not null || IsZoomed ? Center : Limits.End;
        var (from, to) = day.Find(center - (length / 2), center + (length / 2));
        if (from >= to)
        {
            // Entonces no se anotó nada.
            center = day.Times[day.FindNearest(center)];
        }

        Show(center - (length / 2), center + (length / 2));
    }

    private JournalLengthOption CreateLength(TimeSpan length, string label) =>
        new(length, label, new Command(() => ShowLength(length), () => day is not null && Limits.End - Limits.Start > length));

    private void GoToPeak()
    {
        if (selectedRow?.Time is { } time)
        {
            // Un minuto de red puede acabar después de lo que se ve.
            if (time < start || time > end)
            {
                var half = (end - start) / 2;
                Show(time - half, time + half);
            }

            Moment = time;
        }
    }

    private void ShowAll() => Show(Limits.Start, Limits.End);

    private void Move(double share)
    {
        var step = (end - start) * share;
        Show(start + step, end + step);
    }

    private async Task RestartAsync(JournalDayOption option)
    {
        // El último que se elige es el que vale.
        await StopReadingAsync();
        if (selectedDay == option)
        {
            await (current = ReadAsync(_ => Task.FromResult<JournalDayOption?>(option)));
        }
    }

    // Mientras se espera, otro puede haber empezado una lectura: dos a la vez se pisarían.
    private async Task StopReadingAsync()
    {
        while (!current.IsCompleted)
        {
            reading?.Cancel();
            await current;
        }
    }

    private async Task<JournalDayOption?> ListAsync(CancellationToken cancellation)
    {
        var (files, settings) = await Task.Run(() => (store.FindLocal(), store.LoadSettings()), cancellation).WaitAsync(cancellation);
        await Setup.RefreshAsync();
        Notice = "";
        copies = settings.Folder.Length > 0 && isAllowed ? settings.Folder : "";
        var previous = selectedDay;
        isListed = false;
        days = [];
        if (previous?.File is { Day.Year: 1 })
        {
            Days.Add(previous);
        }

        // El que se está viendo puede estar solo en la otra carpeta, que se mira después.
        if (previous?.File is { IsLocal: false, Day.Year: > 1 } copy && files.All(file => file.Day != copy.Day))
        {
            files = [.. files.Append(copy).OrderByDescending(file => file.Day)];
        }

        foreach (var file in files)
        {
            Days.Add(ToOption(file));
        }

        isListed = true;
        Notify(nameof(Days));
        return Days.FirstOrDefault(option => previous is not null && option.File?.Day == previous.File?.Day && option.File?.Day.Year > 1 || option == previous) ?? Days.FirstOrDefault();
    }

    // Después de lo demás: si el otro equipo está apagado, lo de aquí ya se ve.
    private async Task AddCopiesAsync(string folder)
    {
        try
        {
            foreach (var file in await Task.Run(() => store.FindCopies(folder)).WaitAsync(CopiesTimeout))
            {
                if (Days.All(option => option.File?.Day != file.Day))
                {
                    var index = Days.TakeWhile(option => option.File is { } other && (other.Day.Year == 1 || other.Day > file.Day)).Count();
                    Days.Insert(index, ToOption(file));
                }
            }

            if (selectedDay is null && Days.FirstOrDefault() is { } first)
            {
                SelectedDay = first;
            }

            Notify(nameof(Empty));
        }
        catch (Exception error)
        {
            Notice = Tr($"No se puede mirar en {folder}: {JournalFolder.DescribeError(error)} Solo se ven los registros de este equipo.");
        }
    }

    private static JournalDayOption ToOption(JournalFile file) => new(file, $"{JournalReport.Day(file.Day)} · {TrafficReport.Size(file.Size)}{(file.IsLocal ? "" : Tr(" · en la otra carpeta"))}");

    private async Task ReadAsync(Func<CancellationToken, Task<JournalDayOption?>> choose)
    {
        using var cancellation = new CancellationTokenSource();
        SetReading(cancellation);
        Status = Tr("Leyendo…");
        try
        {
            var option = await choose(cancellation.Token);
            var isSame = option is not null && day is not null && option.Path.Equals(shownPath, StringComparison.OrdinalIgnoreCase);
            Set(ref selectedDay, option, nameof(SelectedDay));
            if (option is null)
            {
                Use(null, isSame: false);
                Status = "";
                return;
            }

            var next = await Task.Run(() => store.Load(option.Path, cancellation.Token), cancellation.Token).WaitAsync(cancellation.Token);
            shownPath = option.Path;
            Use(next.Times.Count == 0 ? null : next, isSame);
            Status = next.Times.Count == 0 ? Tr("El registro no tiene ninguna muestra que se pueda leer.") : Tr($"Leído a las {DateTime.Now:HH:mm:ss}");
        }
        catch (OperationCanceledException)
        {
            Status = Tr("Lectura cancelada.");
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede leer el registro ({error.GetType().Name}): {JournalFolder.DescribeError(error)}");
        }
        finally
        {
            SetReading(null);
            if (copies.Length > 0)
            {
                var folder = copies;
                copies = "";
                _ = AddCopiesAsync(folder);
            }
        }
    }

    /// <param name="isSame">Es el mismo día con más muestras: se conserva lo que se estaba viendo.</param>
    private void Use(JournalDay? next, bool isSame)
    {
        var (first, last, follows) = (start, end, !IsZoomed);
        day = next;
        if (!isSame)
        {
            (moment, program, selectedRow) = (null, null, null);
        }

        (start, end) = !isSame || follows ? Limits : (first, last);

        // Vacío: ha cambiado todo.
        Notify("");
        RefreshRange();
        _ = CountAsync();
    }

    // Suma los programas del tramo, fuera del hilo de la ventana: en un día entero son millones de cambios.
    private async Task CountAsync()
    {
        counting?.Cancel();
        if (day is not { } source)
        {
            programs = [];
            Rows.Replace([]);
            return;
        }

        using var cancellation = counting = new CancellationTokenSource();
        try
        {
            var (from, to) = moment is { } time ? (source.FindNearest(time), source.FindNearest(time) + 1) : source.Find(start, end);
            var rows = await Task.Run(() => source.GetPrograms(from, to, cancellation.Token), cancellation.Token);
            if (!cancellation.IsCancellationRequested && source == day)
            {
                (programs, isCountedMoment) = (rows, moment is not null);
                BuildRows();
                Notify(nameof(Title));
            }
        }
        catch (OperationCanceledException)
        {
            // Se ha elegido otro tramo.
        }
        finally
        {
            if (counting == cancellation)
            {
                counting = null;
            }
        }
    }

    // Al cambiar de pestaña no hay que contar de nuevo: solo se enseña otra cosa de los mismos programas.
    private void BuildRows()
    {
        if (day is null || tab == SetupTab)
        {
            return;
        }

        var kind = JournalRows.KindOf(day, ShownKind);
        Columns = JournalRows.GetColumns(kind, isCountedMoment);
        isRebuilding = true;
        Rows.Replace(JournalRows.Create(programs, kind, isCountedMoment));
        isRebuilding = false;
        Set(ref selectedRow, Rows.FirstOrDefault(row => row.Name.Equals(program, StringComparison.OrdinalIgnoreCase)), nameof(SelectedRow));
        PeakCommand.Refresh();
        Notify(nameof(Note));
    }

    private void OnChartsChanged() => Notify(nameof(Kinds));

    private void RefreshRange()
    {
        foreach (var name in (string[])[nameof(Start), nameof(End), nameof(RangeText), nameof(ChartSummary), nameof(IsZoomed)])
        {
            Notify(name);
        }

        foreach (var command in (Command[])[ZoomInCommand, ZoomOutCommand, ShowAllCommand, BackCommand, ForwardCommand, ForgetCommand, AllCoresCommand, .. Lengths.Select(option => option.Command)])
        {
            command.Refresh();
        }
    }

    private void SetReading(CancellationTokenSource? value)
    {
        reading = value;
        Notify(nameof(IsReading));
        Notify(nameof(Empty));
        RefreshCommand.Refresh();
        CancelCommand.Refresh();
    }
}
