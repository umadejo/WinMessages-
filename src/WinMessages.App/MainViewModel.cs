using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Rango de la lista desplegable. Sin duración, se usan las fechas escritas.</summary>
public sealed record RangeOption(string Label, string? Duration);

/// <summary>Severidad que se puede marcar en los filtros.</summary>
public sealed class LevelOption(Severity severity)
{
    public Severity Severity { get; } = severity;

    public string Label => Severity.ToLabel();

    public bool IsSelected { get; set; } = true;
}

/// <summary>Tema elegido. <c>System</c> sigue el de Windows.</summary>
public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

public sealed record ThemeOption(string Label, ThemeChoice Choice);

/// <summary>Estado de la ventana. No depende de WPF más allá de los comandos.</summary>
public sealed class MainViewModel : Observable
{
    private const string DevicesChannel = "Microsoft-Windows-Kernel-PnP/Configuration";
    private const string WifiChannel = "Microsoft-Windows-WLAN-AutoConfig/Operational";
    private const int NetworkView = 1;
    private const int DevicesView = 2;
    private const int DumpsView = 3;
    private const int ResourcesView = 4;
    private const int TemperaturesView = 5;
    private const int UpdatesView = 6;
    private const int JournalView = 7;
    private const int AntivirusView = 8;
    private const int PowerView = 9;
    private const int QuotaView = 10;
    private const int ProcessView = 11;
    private const string DayFormat = "yyyy-MM-dd";
    private const int ConnectionsTab = 1;
    private const int LanTab = 2;
    private const int FirewallTab = 4;
    private const int UsageTab = 5;
    private const int LatencyTab = 6;
    private const int DriversTab = 1;
    private const int AdaptersTab = 2;
    private const int ActivityTab = 1;
    private const int SpaceTab = 2;

    // Los que se leen si el campo está vacío.
    private static readonly string[] DefaultChannels = ["System", "Application"];

    // Más corta, un programa que trabaja a ratos saldría a cero o al máximo.
    private static readonly TimeSpan ResourceDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LoadInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TemperatureInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UsageInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ActivityInterval = TimeSpan.FromSeconds(1);

    // Windows actualiza el uso por programas una vez por minuto. Preguntar gasta procesador, y puede haber un juego en marcha.
    private static readonly TimeSpan ProgramsInterval = TimeSpan.FromSeconds(20);

    // Una toma con menos eventos apenas ocupa memoria.
    private const int LargeTake = 5000;

    private readonly IEventSource source;
    private readonly TimeProvider clock;
    private readonly IElevation elevation;
    private readonly IBrowser browser;
    private CancellationTokenSource? loading;
    private IReadOnlyList<EventEntry> snapshot = [];
    private EventRow? selectedRow;
    private bool isRebuilding;
    private bool isGrouped;
    private bool isExporting;
    private bool canElevate;
    private bool hidesEvents;
    private string hideText = "";
    private string channelText = string.Join(", ", DefaultChannels);
    private RangeOption range;
    private string sinceText = "";
    private string untilText = "";
    private ThemeOption theme;
    private int view;
    private bool isMinimized;
    private int networkTab;
    private int devicesTab;
    private int diskTab;
    private string status = "";
    private string notice = "";
    private bool hasTake;
    private string emptyTitle = Tr("Todavía no se ha leído ningún registro.");
    private string emptyHint = Tr("Pulsa Actualizar para leerlos.");

    public MainViewModel(
        IEventSource source,
        IEventXmlSource xmlSource,
        IElevation elevation,
        IBrowser browser,
        IForumClient? forums = null,
        TimeProvider? clock = null,
        INetworkReader? network = null,
        INetworkProbe? probe = null,
        IDeviceReader? devices = null,
        IConnectionReader? connections = null,
        IDumpReader? dumps = null,
        IDriverReader? drivers = null,
        ILanReader? lanReader = null,
        ILanProbe? lanProbe = null,
        IFirewallReader? firewall = null,
        IAdminTask? admin = null,
        IResourceReader? resources = null,
        IHistoryStore? history = null,
        IRecorderTask? recorder = null,
        IDiskReader? disk = null,
        IFolderRemover? remover = null,
        ITemperatureReader? temperatures = null,
        IUsageReader? usage = null,
        ITrafficReader? traffic = null,
        IProcessTraffic? processes = null,
        ISystemUpdateReader? updates = null,
        ILoadReader? load = null,
        ICacheReader? cache = null,
        IJournalStore? journal = null,
        IDefenderReader? defender = null,
        IPowerReader? power = null,
        IPowerStore? powerStore = null,
        IAdapterReader? adapters = null,
        IAdapterNotes? adapterNotes = null,
        IQuotaReader? quotaReader = null,
        IQuotaJobs? quotaJobs = null,
        IProcessStateReader? processStates = null,
        IQuotaStore? quotaStore = null,
        IRecorderTask? quotaTask = null,
        IDiskActivityReader? diskActivity = null,
        IFileWrites? fileWrites = null,
        IReleaseClient? releases = null)
    {
        this.source = source;
        this.elevation = elevation;
        this.browser = browser;
        this.clock = clock ?? TimeProvider.System;
        range = Ranges[1];
        theme = Themes[0];
        Release = releases is null || elevation.IsElevated ? null : new ReleasePanel(releases, browser, typeof(MainViewModel).Assembly.GetName().Version!);
        Detail = new EventDetail(xmlSource, elevation.IsElevated ? null : forums);
        Network = new NetworkPanel(network ?? new NetworkReader());
        Connections = new ConnectionPanel(connections ?? new ConnectionReader());
        Devices = new DevicePanel(devices ?? new DeviceReader());
        Drivers = new DriverPanel(drivers ?? new DriverReader(), browser, elevation.IsElevated);
        Dumps = new DumpPanel(dumps ?? new DumpReader(), elevation.IsElevated);
        Probe = new ProbePanel(probe ?? new NetworkProbe(), isAllowed: !elevation.IsElevated);
        Lan = new LanPanel(lanReader ?? new NetworkReader(), lanProbe ?? new NetworkProbe(), isAllowed: !elevation.IsElevated);
        Firewall = new FirewallPanel(firewall ?? new FirewallStore(), connections ?? new ConnectionReader(), admin ?? new Elevation());
        usage ??= new UsageReader();
        traffic ??= new NetworkReader();
        admin ??= new Elevation();
        var live = new LiveProcesses(processes ?? new ProcessTrafficClient(admin), traffic);
        Usage = new UsagePanel(usage, traffic, live, UsageInterval);
        Latency = new LatencyPanel(probe ?? new NetworkProbe(), lanReader ?? new NetworkReader(), usage, traffic, live, isAllowed: !elevation.IsElevated, ProgramsInterval);
        history ??= new HistoryStore();
        recorder ??= RecorderTask.ForJournal();
        Resources = new ResourcePanel(resources ?? new ResourceReader(), history, recorder, new LoadPanel(load ?? new LoadReader(), LoadInterval), new CachePanel(cache ?? new CacheClient(admin)), !elevation.IsElevated, ResourceDelay);
        Temperatures = new TemperaturePanel(temperatures ?? new TemperatureReader(), history, recorder, !elevation.IsElevated, TemperatureInterval);
        Updates = new UpdatePanel(updates ?? new SystemUpdateReader(), browser, elevation.IsElevated);
        Disk = new DiskPanel(disk ?? new DiskReader(), remover ?? new FolderRemover(), browser, !elevation.IsElevated);
        DiskActivity = new DiskActivityPanel(diskActivity ?? new DiskActivityReader(), new FileWritePanel(fileWrites ?? new FileWriteClient(admin)), ActivityInterval);
        Journal = new JournalPanel(journal ?? new JournalStore(), recorder, probe ?? new NetworkProbe(), browser, !elevation.IsElevated);
        Defender = new DefenderPanel(defender ?? new DefenderStore(), admin);
        Power = new PowerPanel(
            power ??= new PowerReader(), powerStore ?? new PowerStore(power, new PowerWriter()), browser, System.IO.Path.Combine(AppContext.BaseDirectory, ProfileFiles.Folder), !elevation.IsElevated);
        Adapters = new AdapterPanel(adapters ?? new AdapterStore(), adapterNotes ?? new AdapterNotes(), admin, !elevation.IsElevated);
        Quotas = new QuotaPanel(quotaReader ?? new QuotaJobs(), quotaJobs ?? new QuotaJobs(), quotaStore ?? new QuotaStore(), quotaTask ?? RecorderTask.ForQuotas(), () => QuotaKeeper.Copy.IsRunning, !elevation.IsElevated, Environment.ProcessorCount, LoadInterval, () => new(quotaStore ?? new QuotaStore(), new ForegroundReader(), new UsageNotifier()));
        Processes = new ProcessPanel(processStates ?? new ProcessStateReader());
        Power.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PowerPanel.Tab))
            {
                OpenInnerTab();
            }
        };

        // El registro es el mismo: las otras pestañas, si ya se han abierto, tienen que enseñar el cambio.
        void ShowResources() => _ = Resources.HasReport ? Resources.RefreshAsync() : Task.CompletedTask;
        void ShowTemperatures() => _ = Temperatures.HasReport ? Temperatures.RefreshAsync() : Task.CompletedTask;
        Resources.RecorderChanged += () => ShowTemperatures();
        Temperatures.RecorderChanged += () => ShowResources();
        Resources.RecorderChanged += () => _ = Journal.Setup.RefreshAsync();
        Temperatures.RecorderChanged += () => _ = Journal.Setup.RefreshAsync();
        Journal.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(JournalPanel.Tab))
            {
                WatchPanels();
                OpenInnerTab();
            }
        };
        Journal.Setup.Changed += () => ShowResources();
        Journal.Setup.Changed += () => ShowTemperatures();
        Connections.RuleRequested += (row, allows) => _ = Firewall.CreateAsync(row, allows);
        Network.PropertyChanged += (_, _) => Probe.Suggest(Network.Gateway);
        RefreshCommand = new Command(() => _ = RefreshAsync(), () => !IsLoading);
        CancelCommand = new Command(() => loading?.Cancel(), () => IsLoading);
        ElevateCommand = new Command(Elevate, () => true);
        RefreshViewCommand = new Command(RefreshView, () => true);
        CancelViewCommand = new Command(CancelView, () => true);
    }

    /// <summary>Se ha abierto otra copia como administrador y esta ventana sobra.</summary>
    public event Action? CloseRequested;

    /// <summary>El usuario ha elegido otro idioma.</summary>
    public event Action<Language>? LanguageRequested;

    public string Title => elevation.IsElevated ? "WinMessages (Administrador)" : "WinMessages";

    /// <summary>Busca una versión nueva, o <c>null</c> si no se puede: como administrador el programa no se conecta.</summary>
    public ReleasePanel? Release { get; }

    /// <summary>Como administrador no: el navegador heredaría los permisos, y el enlace se copia.</summary>
    public bool OpensBrowser => !elevation.IsElevated;

    public string SearchLabel => OpensBrowser ? Tr("Buscar este evento en internet") : Tr("Copiar el enlace para buscar este evento en internet");

    public string AskNote => Tr("Al consultar, el programa envía a Super User y Server Fault solo el proveedor y el ID.");

    public string SearchNote => $"{WebSearch.Privacy} {WebSearch.Warning}";

    public IReadOnlyList<RangeOption> Ranges { get; } =
    [
        new(Tr("Última hora"), "1h"),
        new(Tr("Últimas 24 horas"), "24h"),
        new(Tr("Últimos 7 días"), "7d"),
        new(Tr("Últimos 30 días"), "30d"),
        new(Tr("Entre fechas"), null),
    ];

    public IReadOnlyList<LevelOption> Levels { get; } = [.. Enum.GetValues<Severity>().Select(severity => new LevelOption(severity))];

    public IReadOnlyList<ThemeOption> Themes { get; } =
    [
        new(Tr("Como Windows"), ThemeChoice.System),
        new(Tr("Claro"), ThemeChoice.Light),
        new(Tr("Oscuro"), ThemeChoice.Dark),
    ];

    /// <summary>No se guarda: el programa no escribe configuración.</summary>
    public ThemeOption Theme
    {
        get => theme;
        set => Set(ref theme, value);
    }

    public IReadOnlyList<Language> AvailableLanguages => Languages.Available;

    /// <summary>No se guarda. Cambiarlo solo lo pide: la ventana se vuelve a abrir, porque los textos se escriben al crearla.</summary>
    public Language Language
    {
        get => Languages.Current;
        set
        {
            if (value is not null && value != Languages.Current)
            {
                LanguageRequested?.Invoke(value);
            }
        }
    }

    /// <summary>Hay un cambio a medias que no conviene perder de vista al cerrar la ventana.</summary>
    public bool IsChanging => isExporting || Disk.IsRemoving || Firewall.IsBusy || Resources.IsBusy || Temperatures.IsBusy || Journal.Setup.IsBusy || Defender.IsBusy || Power.IsBusy || Adapters.IsBusy || Quotas.IsBusy;

    /// <summary>La ventana tiene una medida, que no se guarda y se perdería.</summary>
    public bool HasMeasure => Latency.IsRunning || Latency.HasResult || Usage.Processes.IsRunning || DiskActivity.Files.IsRunning;

    /// <summary>Avisos de este arranque, como los idiomas añadidos que no se han podido usar. Salen con los de cada toma.</summary>
    public IReadOnlyList<Func<string>> StartNotices { get; init; } = [];

    /// <summary>Deja esta ventana como otra que se va a cerrar: filtros, pestañas y campos escritos. No sus datos, que se leen de nuevo.</summary>
    public void Continue(MainViewModel previous)
    {
        RestoreFilters(previous.SaveFilters());
        ChannelText = previous.ChannelText;
        (Probe.Host, Latency.InternetText, Latency.GameText, Usage.SpeedText) =
            (previous.Probe.Host, previous.Latency.InternetText, previous.Latency.GameText, previous.Usage.SpeedText);
        Defender.PathText = previous.Defender.PathText;
        Power.Tab = previous.Power.Tab;
        Power.ProfileKey = previous.Power.ProfileKey;
        Quotas.TakeFrom(previous.Quotas);
        (Journal.Tab, Journal.Setup.FolderText) = (previous.Journal.Tab, previous.Journal.Setup.FolderText);
        (Journal.Core, Journal.ShowsPrograms) = (previous.Journal.Core, previous.Journal.ShowsPrograms);
        (NetworkTab, DevicesTab, DiskTab, View) = (previous.NetworkTab, previous.DevicesTab, previous.DiskTab, previous.View);
    }

    public RangeOption Range
    {
        get => range;
        set
        {
            Set(ref range, value);
            if (value.Duration is not null)
            {
                // Las fechas ya no cuentan: a la vista, confundirían.
                Set(ref sinceText, "", nameof(SinceText));
                Set(ref untilText, "", nameof(UntilText));
            }
        }
    }

    /// <summary>Fecha, con hora o sin ella, o duración. Al escribirla, el rango pasa a ser «Entre fechas».</summary>
    public string SinceText
    {
        get => sinceText;
        set => SetDate(ref sinceText, value);
    }

    /// <summary>Como <see cref="SinceText"/>. Una fecha sin hora incluye ese día entero.</summary>
    public string UntilText
    {
        get => untilText;
        set => SetDate(ref untilText, value);
    }

    private void SetDate(ref string field, string value, [CallerMemberName] string name = "")
    {
        Set(ref field, value, name);
        if (value.Length > 0 && Range.Duration is not null)
        {
            Range = Ranges[^1];
        }
    }

    /// <summary>Día elegido en el calendario. Conserva la hora, si se había escrito.</summary>
    public static string WithDay(string text, DateTime day)
    {
        var parts = text.Trim().Split(' ', 2);
        var time = parts.Length == 2 && IsDay(parts[0]) ? $" {parts[1]}" : "";
        return day.ToString(DayFormat, CultureInfo.InvariantCulture) + time;
    }

    private static bool IsDay(string text) => DateTime.TryParseExact(text.Trim(), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public string ChannelText
    {
        get => channelText;
        set
        {
            Set(ref channelText, value);
            Notify(nameof(IncludesSecurity));
            Notify(nameof(IncludesCbs));
            Notify(nameof(IncludesDism));
            Notify(nameof(IncludesDevices));
            Notify(nameof(IncludesWifi));
        }
    }

    // Las casillas son atajos para escribir o quitar un canal en el campo de texto.
    public bool IncludesSecurity
    {
        get => Includes(SecurityLog.Channel);
        set => Include(SecurityLog.Channel, value);
    }

    public bool IncludesCbs
    {
        get => Includes("CBS");
        set => Include("CBS", value);
    }

    public bool IncludesDism
    {
        get => Includes("DISM");
        set => Include("DISM", value);
    }

    public bool IncludesDevices
    {
        get => Includes(DevicesChannel);
        set => Include(DevicesChannel, value);
    }

    public bool IncludesWifi
    {
        get => Includes(WifiChannel);
        set => Include(WifiChannel, value);
    }

    /// <summary>Security no se ha podido leer y abrir como administrador lo resolvería.</summary>
    public bool CanElevate
    {
        get => canElevate;
        private set => Set(ref canElevate, value);
    }

    public string ProviderText { get; set; } = "";

    public string IdText { get; set; } = "";

    public string SearchText { get; set; } = "";

    public string HideText
    {
        get => hideText;
        set => Set(ref hideText, value);
    }

    public Command RefreshCommand { get; }

    public Command CancelCommand { get; }

    public Command ElevateCommand { get; }

    /// <summary>Atajos de teclado, que actúan sobre la pestaña abierta. Cada una tiene además sus botones.</summary>
    public Command RefreshViewCommand { get; }

    public Command CancelViewCommand { get; }

    public EventDetail Detail { get; }

    public NetworkPanel Network { get; }

    public ConnectionPanel Connections { get; }

    public LanPanel Lan { get; }

    public FirewallPanel Firewall { get; }

    public UsagePanel Usage { get; }

    public LatencyPanel Latency { get; }

    public ProbePanel Probe { get; }

    public DevicePanel Devices { get; }

    public DriverPanel Drivers { get; }

    public DumpPanel Dumps { get; }

    public ResourcePanel Resources { get; }

    public TemperaturePanel Temperatures { get; }

    public DiskPanel Disk { get; }

    public DiskActivityPanel DiskActivity { get; }

    public UpdatePanel Updates { get; }

    public JournalPanel Journal { get; }

    public DefenderPanel Defender { get; }

    public PowerPanel Power { get; }

    public AdapterPanel Adapters { get; }

    public QuotaPanel Quotas { get; }

    public ProcessPanel Processes { get; }

    /// <summary>Pestaña abierta: 0, los eventos; 1, la red; 2, los componentes; 3, los volcados; 4, los recursos; 5, las temperaturas; 6, las actualizaciones; 7, los registros detallados y el disco; 8, el antivirus; 9, los planes de energía; 10, las cuotas; 11, los procesos terminados o parados.</summary>
    public int View
    {
        get => view;
        set
        {
            Set(ref view, value);
            _ = value switch
            {
                NetworkView => Network.OpenAsync(),
                DevicesView => Devices.OpenAsync(),
                DumpsView => Dumps.OpenAsync(),
                ResourcesView => Resources.OpenAsync(),
                TemperaturesView => Temperatures.OpenAsync(),
                UpdatesView => Updates.OpenAsync(),
                JournalView => Journal.OpenAsync(),
                AntivirusView => Defender.OpenAsync(),
                PowerView => Power.OpenAsync(),
                ProcessView => Processes.OpenAsync(),
                _ => Task.CompletedTask,
            };
            WatchPanels();
            OpenInnerTab();
        }
    }

    /// <summary>Con la ventana minimizada no se lee ni se dibuja nada que solo sirva para verlo.</summary>
    public bool IsMinimized
    {
        get => isMinimized;
        set
        {
            Set(ref isMinimized, value);
            WatchPanels();
        }
    }

    /// <summary>Pestaña abierta dentro de Red: 0, el estado; 1, las conexiones; 2, los dispositivos; 3, las pruebas; 4, el cortafuegos; 5, el uso; 6, la latencia.</summary>
    public int NetworkTab
    {
        get => networkTab;
        set
        {
            Set(ref networkTab, value);
            WatchPanels();
            OpenInnerTab();
        }
    }

    private bool ShowsConnections => view == NetworkView && networkTab == ConnectionsTab;

    private bool ShowsLan => view == NetworkView && networkTab == LanTab;

    private bool ShowsFirewall => view == NetworkView && networkTab == FirewallTab;

    private bool ShowsUsage => view == NetworkView && networkTab == UsageTab;

    private bool ShowsLatency => view == NetworkView && networkTab == LatencyTab;

    /// <summary>Pestaña abierta dentro de Componentes: 0, los problemas; 1, los controladores.</summary>
    public int DevicesTab
    {
        get => devicesTab;
        set
        {
            Set(ref devicesTab, value);
            OpenInnerTab();
        }
    }

    private bool ShowsDrivers => view == DevicesView && devicesTab == DriversTab;

    /// <summary>Pestaña abierta dentro de Registros, en Disco: 0, lo anotado; 1, quién escribe ahora; 2, qué ocupa el espacio.</summary>
    public int DiskTab
    {
        get => diskTab;
        set
        {
            Set(ref diskTab, value);
            WatchPanels();
            OpenInnerTab();
        }
    }

    private bool ShowsDisk => view == JournalView && Journal.Tab == JournalPanel.DiskTab;

    private bool ShowsActivity => ShowsDisk && diskTab == ActivityTab;

    private bool ShowsSpace => ShowsDisk && diskTab == SpaceTab;

    /// <summary>Filas de la última toma, con lo más reciente arriba.</summary>
    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<EventRow> Events { get; } = new([]);

    public EventRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al desplegar un grupo, la lista vuelve a avisar de la misma fila.
            // Y al cambiar las filas quita la elección, que decide BuildRows.
            if (!isRebuilding && !ReferenceEquals(selectedRow, value))
            {
                Set(ref selectedRow, value);
                _ = Detail.ShowAsync(value?.Entry);
            }
        }
    }

    /// <summary>Junta los eventos repetidos de la toma actual, sin volver a leer los registros.</summary>
    public bool IsGrouped
    {
        get => isGrouped;
        set
        {
            Set(ref isGrouped, value);
            BuildRows();
        }
    }

    public bool CanExport => snapshot.Count > 0 && !isExporting;

    /// <summary>Resumen de la última toma.</summary>
    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Lo que el usuario debe saber: filtros mal escritos o canales que no se han podido leer.</summary>
    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    /// <summary>Qué decir en lugar de la lista cuando está vacía. Sin texto si hay eventos.</summary>
    public string EmptyTitle => snapshot.Count > 0 ? "" : IsLoading ? Tr("Leyendo…") : emptyTitle;

    public string EmptyHint => snapshot.Count > 0 || IsLoading ? "" : emptyHint;

    public bool IsLoading => loading is not null;

    private bool ShowsAdapters => view == PowerView && Power.Tab == AdaptersTab;

    private void OpenInnerTab()
    {
        if (ShowsAdapters)
        {
            _ = Adapters.OpenAsync();
        }

        if (ShowsConnections)
        {
            _ = Connections.OpenAsync();
        }
        else if (ShowsLan)
        {
            _ = Lan.OpenAsync();
        }
        else if (ShowsFirewall)
        {
            _ = Firewall.OpenAsync();
        }
        else if (ShowsUsage)
        {
            _ = Usage.OpenAsync();
        }
        else if (ShowsDrivers)
        {
            _ = Drivers.OpenAsync();
        }
        else if (ShowsSpace)
        {
            _ = Disk.OpenAsync();
        }
    }

    private void WatchPanels()
    {
        Resources.Watch(view == ResourcesView && !isMinimized);
        Temperatures.Watch(view == TemperaturesView && !isMinimized);
        Usage.Watch(ShowsUsage && !isMinimized);
        Latency.Watch(ShowsLatency && !isMinimized);
        DiskActivity.Watch(ShowsActivity && !isMinimized);
        Quotas.Watch(view == QuotaView && !isMinimized);
    }

    private void RefreshView() => (view switch
    {
        NetworkView when ShowsConnections => Connections.RefreshCommand,
        NetworkView when ShowsFirewall => Firewall.RefreshCommand,
        NetworkView when ShowsUsage => Usage.RefreshCommand,
        NetworkView => Network.RefreshCommand,
        DevicesView when ShowsDrivers => Drivers.RefreshCommand,
        DevicesView => Devices.RefreshCommand,
        DumpsView => Dumps.RefreshCommand,
        ResourcesView => Resources.RefreshCommand,
        TemperaturesView => Temperatures.RefreshCommand,
        UpdatesView => Updates.RefreshCommand,
        JournalView when ShowsActivity => DiskActivity.RefreshCommand,
        JournalView when ShowsSpace => Disk.RefreshCommand,
        JournalView => Journal.RefreshCommand,
        AntivirusView => Defender.RefreshCommand,
        PowerView when ShowsAdapters => Adapters.RefreshCommand,
        PowerView => Power.RefreshCommand,
        QuotaView => Quotas.RefreshCommand,
        ProcessView => Processes.RefreshCommand,
        _ => RefreshCommand,
    }).Execute(null);

    // La medida de latencia no se para con Esc: puede llevar horas en marcha.
    private void CancelView()
    {
        Command[] commands = view switch
        {
            NetworkView => [Network.CancelCommand, Connections.CancelCommand, Lan.CancelCommand, Firewall.CancelCommand, Probe.CancelCommand, Usage.CancelCommand],
            DevicesView => [Devices.CancelCommand, Drivers.CancelCommand],
            DumpsView => [Dumps.CancelCommand],
            ResourcesView => [Resources.CancelCommand],
            TemperaturesView => [Temperatures.CancelCommand],
            UpdatesView => [Updates.CancelCommand],
            JournalView => [Journal.CancelCommand, Journal.Setup.CancelCommand, Disk.CancelCommand],
            AntivirusView => [Defender.CancelCommand],
            PowerView => [Power.CancelCommand, Adapters.CancelCommand],
            QuotaView => [],
            ProcessView => [Processes.CancelCommand],
            _ => [CancelCommand],
        };
        foreach (var command in commands)
        {
            command.Execute(null);
        }
    }

    /// <summary>Hace una toma nueva. Si falla o se cancela, se conserva la anterior.</summary>
    public async Task RefreshAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IReadOnlyList<string> channels;
        EventFilter filter;
        var now = clock.GetUtcNow().LocalDateTime;
        try
        {
            channels = Parse(Tr("Canal"), ChannelText, FilterParser.ParseNames) ?? DefaultChannels;
            filter = BuildFilter(now);
        }
        catch (FormatException error)
        {
            Notice = error.Message;
            return;
        }

        using var cancellation = new CancellationTokenSource();
        SetLoading(cancellation);
        Notice = "";
        CanElevate = false;
        try
        {
            // WaitAsync devuelve el control al cancelar, aunque Windows siga ocupado con una consulta.
            var timeline = await Task.Run(() => Timeline.Load(source, channels, filter, cancellation.Token)).WaitAsync(cancellation.Token);

            var wasLarge = Math.Max(snapshot.Count, timeline.Events.Count) >= LargeTake;
            snapshot = timeline.Events;
            hidesEvents = filter.Hidden.Count > 0;
            BuildRows();
            Notify(nameof(CanExport));
            Notice = string.Join(Environment.NewLine, timeline.Failures.Select(failure => $"{failure.Channel}: {failure.Reason}").Concat(StartNotices.Select(notice => notice())));
            CanElevate = !elevation.IsElevated && timeline.Failures.Any(SecurityLog.IsDenied);
            hasTake = true;
            var nothingRead = timeline.Failures.Count == channels.Count;
            (emptyTitle, emptyHint) = nothingRead
                ? (Tr("No se ha podido leer ningún registro."), Tr("El motivo está en el aviso de arriba."))
                : (Tr("No se han encontrado eventos."), DescribeEmpty(filter, timeline.Failures.Count > 0));
            var count = snapshot.Count > 0 ? CountEvents(snapshot.Count)
                : nothingRead ? Tr("No se ha podido leer ningún registro")
                : Tr("Ningún evento coincide con el rango y los filtros");
            Status = Tr($"{count} · Toma de las {now:HH:mm:ss}{HiddenNote}");
            if (wasLarge)
            {
                _ = ReleaseMemoryAsync();
            }
        }
        catch (OperationCanceledException)
        {
            Notice = hasTake ? Tr("Toma cancelada. La lista muestra la anterior.") : Tr("Toma cancelada.");
        }
        catch (Exception error)
        {
            var cause = error.GetBaseException();
            Notice = Tr($"Error inesperado ({cause.GetType().Name}): {cause.Message}");
        }
        finally
        {
            SetLoading(null);
        }
    }

    // .NET se queda con la memoria de la toma anterior y con la usada al leer: tras una grande, decenas de MB. Se devuelve a Windows.
    private async Task ReleaseMemoryAsync()
    {
        // La lista tarda un momento en soltar las filas anteriores.
        await Task.Delay(TimeSpan.FromSeconds(1));
        if (!IsLoading)
        {
            await Task.Run(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
        }
    }

    // Los filtros de la toma, con el nombre de su campo: los de la ventana pueden haber cambiado después.
    private static string DescribeEmpty(EventFilter filter, bool someFailed)
    {
        (string Name, bool IsActive)[] fields =
        [
            (Tr("Severidad"), filter.Levels.Count > 0),
            (Tr("Proveedor"), filter.Providers.Count > 0),
            (Tr("ID"), filter.Ids.Count > 0),
            (Tr("Ocultar"), filter.Hidden.Count > 0),
            (Tr("Texto del mensaje"), !string.IsNullOrEmpty(filter.Search)),
        ];
        var active = fields.Where(field => field.IsActive).Select(field => field.Name).ToList();

        List<string> lines = active.Count == 0
            ? [Tr("Prueba con un rango más amplio.")]
            : [Tr("Prueba con un rango más amplio o quita algún filtro."), Tr($"Filtros activos: {string.Join(", ", active)}")];
        if (someFailed)
        {
            lines.Add(Tr("Algún registro no se ha podido leer: mira el aviso de arriba."));
        }

        return string.Join(Environment.NewLine, lines);
    }

    // Para no olvidar que falta algo en la lista o en el archivo.
    private string HiddenNote => hidesEvents ? Tr(" · Hay eventos ocultos por el campo Ocultar") : "";

    /// <summary>Añade el evento de la fila, o todo su proveedor, a lo que se oculta y hace otra toma.</summary>
    public async Task HideAsync(EventRow row, bool wholeProvider)
    {
        if (IsLoading)
        {
            return;
        }

        var item = new HiddenEvent(row.Entry.Provider, wholeProvider ? null : row.Entry.EventId).ToString();
        try
        {
            // Un nombre con comas o corchetes se entendería de otra forma y ocultaría otros eventos.
            if (FilterParser.ParseHidden(item) is not [var parsed] || parsed.ToString() != item
                || !parsed.Matches(row.Entry.Provider, row.Entry.EventId))
            {
                throw new FormatException();
            }
        }
        catch (FormatException)
        {
            Notice = Tr("Este evento no se puede ocultar, por los signos que lleva el nombre de su proveedor.");
            return;
        }

        HideText = string.IsNullOrWhiteSpace(HideText) ? item : $"{HideText.TrimEnd(' ', ',')}, {item}";
        await RefreshAsync();
    }

    /// <summary>Despliega o recoge un grupo.</summary>
    public void Toggle(EventRow row)
    {
        var index = Events.IndexOf(row);
        if (index < 0 || !row.CanExpand)
        {
            return;
        }

        if (row.IsExpanded)
        {
            // La fila elegida va a desaparecer: se elige su grupo.
            if (SelectedRow is { IsChild: true } child && row.Group!.Events.Contains(child.Entry, ReferenceEqualityComparer.Instance))
            {
                SelectedRow = row;
            }

            Events.RemoveBlock(index + 1, row.Group!.Count);
        }
        else
        {
            Events.InsertBlock(index + 1, row.Group!.Events.Reverse().Select(entry => new EventRow(entry, isChild: true)));
        }

        row.IsExpanded = !row.IsExpanded;
    }

    /// <summary>Guarda la toma. Si el archivo existe lo reemplaza: quien llama ya ha pedido confirmación.</summary>
    public async Task ExportAsync(string path)
    {
        if (!CanExport)
        {
            return;
        }

        var (events, grouped) = (snapshot, IsGrouped);
        SetExporting(true);
        Notice = "";
        try
        {
            await Task.Run(() =>
            {
                var csv = Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase);
                var lines = EventLines.Create(events, grouped, csv, CsvFormatter.RegionalSeparator);
                ExportFile.Write(path, force: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: csv), writer =>
                {
                    foreach (var line in lines)
                    {
                        writer.WriteLine(line);
                    }
                });
            });
            Status = Tr($"Exportado en \"{path}\": {CountEvents(events.Count)}{(grouped ? Tr(", agrupados") : "")}{HiddenNote}");
            if (SecurityLog.IsIncluded(events))
            {
                Notice = SecurityLog.ExportWarning;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Notice = Tr($"No se puede guardar el archivo: {ExportFile.Describe(error)}");
        }
        catch (Exception error)
        {
            Notice = Tr($"Error inesperado ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            SetExporting(false);
        }
    }

    private string[] ChannelNames =>
        ChannelText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private bool Includes(string channel) => ChannelNames.Contains(channel, StringComparer.OrdinalIgnoreCase);

    private void Include(string channel, bool value)
    {
        var others = ChannelNames.Where(name => !name.Equals(channel, StringComparison.OrdinalIgnoreCase));
        ChannelText = string.Join(", ", value ? others.Append(channel) : others);
    }

    private string ChannelsWithSecurity =>
        string.Join(", ", (ChannelNames is { Length: > 0 } names ? names : DefaultChannels).Union([SecurityLog.Channel], StringComparer.OrdinalIgnoreCase));

    /// <summary>Con lo que empieza el argumento que lleva el idioma a la ventana de administrador.</summary>
    public const string LanguageArgument = "language=";

    /// <summary>Filtros como argumentos, para la copia que se abre como administrador. Incluye Security, salvo si se abre para ver los volcados.</summary>
    private IEnumerable<string> SaveFilters() =>
    [
        $"range={Range.Duration}",
        $"since={SinceText}",
        $"until={UntilText}",
        $"levels={string.Join(',', Levels.Where(level => level.IsSelected).Select(level => level.Label))}",
        $"channels={(view == DumpsView ? ChannelText : ChannelsWithSecurity)}",
        $"provider={ProviderText}",
        $"id={IdText}",
        $"search={SearchText}",
        $"hide={HideText}",
        $"grouped={IsGrouped}",
        $"theme={Theme.Choice}",
        $"{LanguageArgument}{Languages.Current.Code}",
        $"view={(view == DumpsView ? DumpsView : 0)}",
    ];

    /// <summary>Recupera lo que guardó <see cref="SaveFilters"/>. Solo rellena los filtros: se validan al leer, como los escritos a mano.</summary>
    public void RestoreFilters(IEnumerable<string> arguments)
    {
        foreach (var argument in arguments)
        {
            var (name, value) = argument.Split('=', 2) is [var left, var right] ? (left, right) : (argument, "");
            switch (name)
            {
                case "range": Range = Ranges.FirstOrDefault(item => (item.Duration ?? "") == value) ?? Range; break;
                case "since": SinceText = value; break;
                case "until": UntilText = value; break;
                case "channels": ChannelText = value; break;
                case "provider": ProviderText = value; break;
                case "id": IdText = value; break;
                case "search": SearchText = value; break;
                case "hide": HideText = value; break;
                case "grouped": IsGrouped = value == bool.TrueString; break;
                case "theme": Theme = Themes.FirstOrDefault(item => item.Choice.ToString() == value) ?? Theme; break;
                case "view": View = value == $"{DumpsView}" ? DumpsView : View; break;
                case "levels":
                    var selected = value.Split(',');
                    foreach (var level in Levels)
                    {
                        level.IsSelected = selected.Contains(level.Label);
                    }

                    break;
            }
        }
    }

    // Solo cuando el usuario pulsa el botón: el programa nunca pide permisos por su cuenta.
    private void Elevate()
    {
        try
        {
            if (elevation.Restart(SaveFilters()))
            {
                CloseRequested?.Invoke();
            }
            else
            {
                ReportElevation(view == DumpsView ? Tr("No se ha abierto como administrador.") : Tr("Security: sin permiso. No se ha abierto como administrador."));
            }
        }
        catch (Exception error)
        {
            ReportElevation(Tr($"No se puede abrir como administrador: {error.Message}"));
        }
    }

    private void ReportElevation(string text)
    {
        if (view == DumpsView)
        {
            Dumps.Report(text);
        }
        else
        {
            Notice = text;
        }
    }

    /// <summary>Abre en el navegador la búsqueda del evento elegido. Solo cuando el usuario pulsa el enlace.</summary>
    public void OpenSearch() => Open(Detail.Search);

    /// <summary>Abre en el navegador la página de la respuesta que se muestra.</summary>
    public void OpenAnswer() => Open(Detail.AnswerAddress);

    private void Open(Uri? address)
    {
        if (!OpensBrowser || address is null)
        {
            return;
        }

        try
        {
            browser.Open(address);
        }
        catch (Exception error)
        {
            Notice = Tr($"No se puede abrir el navegador: {error.Message}");
        }
    }

    /// <summary>Muestra un aviso de la ventana.</summary>
    public void Report(string text) => Notice = text;

    // El evento elegido se conserva si está en la lista nueva, para no perder su detalle.
    private void BuildRows()
    {
        List<EventRow> rows = [.. IsGrouped
            ? EventGroup.From(snapshot).Reverse().Select(group => new EventRow(group.Latest, group))
            : snapshot.Reverse().Select(entry => new EventRow(entry))];
        var selected = SelectedRow?.Entry;
        var kept = selected is null ? null : rows.Find(row => IsSame(row, selected));
        if (kept is null)
        {
            SelectedRow = null;
            Events.Replace(rows);
            return;
        }

        isRebuilding = true;
        Events.Replace(rows);
        isRebuilding = false;
        selectedRow = kept;
        Notify(nameof(SelectedRow));

        // En un grupo, el evento más reciente puede ser otro.
        if (!IsSameEvent(kept.Entry, selected!))
        {
            _ = Detail.ShowAsync(kept.Entry);
        }
    }

    private static bool IsSame(EventRow row, EventEntry entry) => row.Group is null
        ? IsSameEvent(row.Entry, entry)
        : (row.Entry.Channel, row.Entry.Provider, row.Entry.EventId, row.Entry.Severity)
            == (entry.Channel, entry.Provider, entry.EventId, entry.Severity);

    private static bool IsSameEvent(EventEntry left, EventEntry right) =>
        (left.Channel, left.RecordId, left.TimeCreated) == (right.Channel, right.RecordId, right.TimeCreated);

    private static string CountEvents(int count) =>
        count == 1 ? Tr("1 evento") : Tr($"{count.ToString("N0", Languages.Current.Culture)} eventos");

    private EventFilter BuildFilter(DateTime now)
    {
        DateTime since;
        DateTime? until = null;
        if (Range.Duration is { } duration)
        {
            since = FilterParser.ParseTime(duration, now);
        }
        else
        {
            since = Parse(Tr("Desde"), SinceText, text => (DateTime?)FilterParser.ParseTime(text, now))
                ?? throw new FormatException(Tr("Desde: falta la fecha en que empieza el rango."));
            until = Parse(Tr("Hasta"), UntilText, text => (DateTime?)FilterParser.ParseTime(text, now));
            if (until is not null && IsDay(UntilText))
            {
                // «Hasta el 27» incluye el 27.
                until = until.Value.AddDays(1).AddTicks(-1);
            }

            if (until < since)
            {
                throw new FormatException(Tr("La fecha \"Hasta\" es anterior a \"Desde\"."));
            }
        }

        var selected = Levels.Where(level => level.IsSelected).Select(level => level.Severity).ToList();
        if (selected.Count == 0)
        {
            throw new FormatException(Tr("Marca al menos una severidad."));
        }

        return new EventFilter(since)
        {
            Until = until,
            Levels = selected.Count == Levels.Count ? [] : selected,
            Providers = Parse(Tr("Proveedor"), ProviderText, FilterParser.ParseProviders) ?? [],
            Ids = Parse(Tr("ID"), IdText, FilterParser.ParseIds) ?? [],
            Hidden = Parse(Tr("Ocultar"), HideText, FilterParser.ParseHidden) ?? [],
            Search = SearchText,
        };
    }

    // Un campo vacío no filtra.
    private static T? Parse<T>(string field, string text, Func<string, T> parse)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? default : parse(text);
        }
        catch (FormatException error)
        {
            throw new FormatException($"{field}: {error.Message}");
        }
    }

    private void SetLoading(CancellationTokenSource? value)
    {
        loading = value;
        Notify(nameof(IsLoading));
        Notify(nameof(EmptyTitle));
        Notify(nameof(EmptyHint));
        RefreshCommand.Refresh();
        CancelCommand.Refresh();
    }

    private void SetExporting(bool value)
    {
        isExporting = value;
        Notify(nameof(CanExport));
    }
}
