using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Actualizaciones de Windows. No busca, descarga ni instala: enseña lo que Windows sabe y lleva a sus páginas oficiales.</summary>
public sealed class UpdatePanel : SnapshotPanel<UpdateSnapshot>
{
    private readonly IBrowser browser;
    private UpdateReport? report;
    private PendingRow? selectedPending;
    private InstalledRow? selectedInstalled;
    private bool showsRoutine;
    private bool isRebuilding;
    private string notice = "";

    public UpdatePanel(ISystemUpdateReader reader, IBrowser browser, bool isElevated)
        : base(reader.Read, snapshot => snapshot.Time, Tr("las actualizaciones"))
    {
        this.browser = browser;
        CanOpen = !isElevated;
        OpenPageCommand = new Command(() => Try(() => browser.Open(Selected!.Page!)), () => CanOpen && Selected?.Page is not null);
        OpenHealthCommand = new Command(() => Try(() => browser.Open(UpdateReport.HealthPage)), () => CanOpen);
        OpenUpdatesCommand = new Command(() => Try(browser.OpenUpdates), () => CanOpen);
    }

    public Command OpenPageCommand { get; }

    public Command OpenHealthCommand { get; }

    public Command OpenUpdatesCommand { get; }

    /// <summary>Como administrador no se abren otros programas, porque heredarían los permisos.</summary>
    public bool CanOpen { get; }

    /// <remarks>Son siempre las mismas listas, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<PendingRow> Pending { get; } = new([]);

    public RowList<InstalledRow> Installed { get; } = new([]);

    public PendingRow? SelectedPending
    {
        get => selectedPending;
        set => Select(value, null, value is null);
    }

    public InstalledRow? SelectedInstalled
    {
        get => selectedInstalled;
        set => Select(null, value, value is null);
    }

    /// <summary>Ver también las definiciones del antivirus y las aplicaciones de la Tienda, que son casi todo el historial.</summary>
    public bool ShowsRoutine
    {
        get => showsRoutine;
        set
        {
            Set(ref showsRoutine, value);
            Build();
        }
    }

    public string Windows => report?.Windows ?? "";

    public string Summary => report?.Summary ?? "";

    public bool IsWarning => report?.IsWarning ?? false;

    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    public string PageLabel => Selected is { Article.Length: > 0 } row ? Tr($"Abrir la página de {row.ArticleText}") : Tr("Abrir su página de Microsoft");

    public string Detail => Selected is not { } row ? Tr("Elige una actualización para ver qué es.") : row.Page is null ? Tr($"{row.Detail}\nNo indica ningún artículo de Microsoft.") : row.Detail;

    public string EmptyPending => report is not null && Pending.Count == 0 ? Tr("Ninguna pendiente.") : "";

    public string EmptyInstalled => report is null || Installed.Count > 0 ? ""
        : report.History.Count > 0 ? Tr("Solo hay definiciones del antivirus y aplicaciones de la Tienda. Marca la casilla para verlas.") : Tr("El historial de Windows Update está vacío.");

    public override string Text => report?.ToText(Installed) ?? "";

    private UpdateRow? Selected => (UpdateRow?)selectedPending ?? selectedInstalled;

    protected override string Show(UpdateSnapshot next, UpdateSnapshot? previous)
    {
        report = UpdateReport.Create(next);
        Notice = next.Problem;
        Build();
        return Tr($" · Pendientes: {report.Pending.Count}");
    }

    private void Build()
    {
        var (pending, installed) = (selectedPending, selectedInstalled);
        isRebuilding = true;
        Pending.Replace(report?.Pending ?? []);

        // Un fallo se ve siempre: es lo que se busca al venir aquí.
        Installed.Replace((report?.History ?? []).Where(row => showsRoutine || row.IsProblem || !row.IsRoutine));
        isRebuilding = false;
        Select(
            pending is null ? null : Pending.FirstOrDefault(row => row.Title == pending.Title && row.Article == pending.Article),
            installed is null ? null : Installed.FirstOrDefault(row => row.Time == installed.Time && row.Title == installed.Title),
            keepsOther: false);
        Notify(nameof(EmptyPending));
        Notify(nameof(EmptyInstalled));
    }

    /// <summary>Solo hay una elegida entre las dos listas.</summary>
    /// <param name="keepsOther">Una lista que pierde la elección no quita la de la otra.</param>
    private void Select(PendingRow? pending, InstalledRow? installed, bool keepsOther)
    {
        // Al cambiar las filas, la lista quita la elección, que decide Build.
        if (isRebuilding || keepsOther)
        {
            return;
        }

        (selectedPending, selectedInstalled) = (pending, installed);
        foreach (var name in (string[])[nameof(SelectedPending), nameof(SelectedInstalled), nameof(Detail), nameof(PageLabel)])
        {
            Notify(name);
        }

        OpenPageCommand.Refresh();
    }

    private void Try(Action open)
    {
        try
        {
            open();
        }
        catch (Exception error)
        {
            Notice = Tr($"No se puede abrir: {error.Message}");
        }
    }
}
