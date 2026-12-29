using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Controladores del equipo. No descarga ni instala: lleva a la página oficial o a Windows Update.</summary>
public sealed class DriverPanel : SnapshotPanel<DriverSnapshot>
{
    private readonly IBrowser browser;
    private DriverReport? report;
    private DriverRow? selectedRow;
    private bool showsMicrosoft;
    private bool isRebuilding;
    private string notice = "";

    public DriverPanel(IDriverReader reader, IBrowser browser, bool isElevated)
        : base(reader.Read, snapshot => snapshot.Time, Tr("la lista de controladores"))
    {
        this.browser = browser;
        CanOpen = !isElevated;
        OpenPageCommand = new Command(() => Open(SelectedRow?.Page), () => CanOpen && SelectedRow?.Page is not null);
        OpenComputerCommand = new Command(() => Open(report?.Computer), () => CanOpen && report?.Computer is not null);
        OpenUpdatesCommand = new Command(() => Try(browser.OpenUpdates), () => CanOpen);
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<DriverRow> Rows { get; } = new([]);

    public Command OpenPageCommand { get; }

    public Command OpenComputerCommand { get; }

    public Command OpenUpdatesCommand { get; }

    /// <summary>Como administrador no se abren otros programas, porque heredarían los permisos.</summary>
    public bool CanOpen { get; }

    public string PageLabel => SelectedRow?.Page is { } page ? Tr($"Abrir página oficial de {page.Maker}") : Tr("Abrir página oficial");

    public string ComputerLabel => Tr($"Soporte de {report?.Computer?.Maker}");

    public bool HasComputer => report?.Computer is not null;

    public DriverRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide BuildRows.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                Notify(nameof(Detail));
                Notify(nameof(PageLabel));
                OpenPageCommand.Refresh();
            }
        }
    }

    /// <summary>Ver también los de Microsoft, que se actualizan con Windows.</summary>
    public bool ShowsMicrosoft
    {
        get => showsMicrosoft;
        set
        {
            Set(ref showsMicrosoft, value);
            BuildRows();
        }
    }

    public string Detail => SelectedRow?.Detail ?? DriverReport.Limits;

    public string Empty => report is not null && Rows.Count == 0 ? Tr("No hay controladores de otros fabricantes. Marca la casilla para ver los de Microsoft.") : "";

    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    public override string Text => report?.ToText() ?? "";

    protected override string Show(DriverSnapshot next, DriverSnapshot? previous)
    {
        report = DriverReport.Create(next);
        BuildRows();
        Notice = report.Notice;
        OpenComputerCommand.Refresh();
        var offered = report.Rows.Count(row => row.IsOffered);
        return next.Offers is null ? Tr(" · Sin datos de Windows Update")
            : $" · {offered switch { 0 => Tr("Windows no ofrece ninguno más nuevo"), 1 => Tr("Windows ofrece un controlador"), _ => Tr($"Windows ofrece {offered} controladores") }}"
                + (next.LastSearch is { } search ? Tr($" (buscó el {search:yyyy-MM-dd HH:mm})") : "");
    }

    private void BuildRows()
    {
        var chosen = selectedRow?.Key;
        isRebuilding = true;
        Rows.Replace((report?.Rows ?? []).Where(row => showsMicrosoft || row.IsOffered || !row.IsMicrosoft));
        isRebuilding = false;
        SelectedRow = chosen is null ? null : Rows.FirstOrDefault(row => row.Key == chosen);
        Notify(nameof(Empty));
    }

    private void Open(DriverPage? page)
    {
        if (page is not null)
        {
            Try(() => browser.Open(page.Address));
        }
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
