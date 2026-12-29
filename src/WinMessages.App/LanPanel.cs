using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Dispositivos de la red local. Nada se envía hasta que el usuario pulsa Buscar dispositivos.</summary>
public sealed class LanPanel : Observable
{
    private readonly ILanReader reader;
    private readonly LanScanner scanner;
    private CancellationTokenSource? running;
    private IReadOnlyList<LanNetwork> networks = [];
    private LanNetwork? network;
    private LanRow? selectedRow;
    private bool isRebuilding;
    private bool hasResult;
    private string status = "";
    private string done = "";
    private string notice = "";

    public LanPanel(ILanReader reader, ILanProbe probe, bool isAllowed, TimeSpan? recheck = null)
    {
        this.reader = reader;
        IsAllowed = isAllowed;
        scanner = new LanScanner(probe, reader, recheck);
        SearchCommand = new Command(() => _ = SearchAsync(), () => IsAllowed && !IsRunning && Network is not null);
        CancelCommand = new Command(() => running?.Cancel(), () => IsRunning);
        if (!isAllowed)
        {
            status = Tr("Como administrador el programa no envía nada a la red. Para buscar dispositivos, abre WinMessages de la forma normal.");
        }
    }

    /// <summary>Falso en la ventana de administrador.</summary>
    public bool IsAllowed { get; }

    public Command SearchCommand { get; }

    public Command CancelCommand { get; }

    public bool IsRunning => running is not null;

    public bool CanChoose => IsAllowed && !IsRunning;

    public bool HasResult => hasResult;

    public IReadOnlyList<LanNetwork> Networks
    {
        get => networks;
        private set => Set(ref networks, value);
    }

    public LanNetwork? Network
    {
        get => network;
        set
        {
            Set(ref network, value);
            SearchCommand.Refresh();
        }
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<LanRow> Rows { get; } = new([]);

    public LanRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide SearchAsync.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                Notify(nameof(Detail));
            }
        }
    }

    public string Detail => SelectedRow?.Detail ?? LanReport.Limits;

    public string Empty => hasResult || IsRunning || Network is null ? "" : Tr("Pulsa Buscar dispositivos para ver quién está en tu red.");

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    public string Text => LanReport.ToText(Rows);

    /// <summary>Averigua a qué redes está conectado el equipo, sin enviar nada. Se repite al volver a la pestaña, por si ha cambiado.</summary>
    public async Task OpenAsync()
    {
        if (!CanChoose)
        {
            return;
        }

        try
        {
            var found = await Task.Run(reader.ReadNetworks);
            if (IsRunning)
            {
                return;
            }

            var chosen = Network;
            Networks = found;
            Network = found.FirstOrDefault(item => item.Index == chosen?.Index) ?? found.FirstOrDefault();
            Status = found.Count == 0 ? Tr("Este equipo no está conectado a ninguna red local en la que buscar.") : done;
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede leer la red ({error.GetType().Name}): {error.Message}");
        }

        Notify(nameof(Empty));
    }

    public async Task SearchAsync()
    {
        if (!CanChoose || Network is not { } target)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        SetRunning(cancellation);
        try
        {
            var snapshot = await scanner.ScanAsync(
                target, (asked, total, found) => Status = Tr($"Buscando… {asked} de {total} direcciones · {found} encontrados"), cancellation.Token);
            var report = LanReport.Create(snapshot);
            var chosen = selectedRow?.Address;
            isRebuilding = true;
            Rows.Replace(report.Rows);
            isRebuilding = false;
            hasResult = true;
            SelectedRow = chosen is null ? null : Rows.FirstOrDefault(row => row.Address == chosen);
            Notice = report.Notice;
            Status = done = Tr($"Búsqueda de las {snapshot.Time:HH:mm:ss} · {Rows.Count switch { 1 => Tr("Solo se ha encontrado este equipo"), var count => Tr($"{count} dispositivos, contando este equipo") }}");
            Notify(nameof(HasResult));
        }
        catch (OperationCanceledException)
        {
            Status = hasResult ? Tr($"Búsqueda cancelada. Se muestra la anterior. {done}") : Tr("Búsqueda cancelada.");
        }
        catch (ProbeException error)
        {
            Status = error.Message;
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede buscar ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            SetRunning(null);
        }
    }

    private void SetRunning(CancellationTokenSource? value)
    {
        running = value;
        Notify(nameof(IsRunning));
        Notify(nameof(CanChoose));
        Notify(nameof(Empty));
        SearchCommand.Refresh();
        CancelCommand.Refresh();
    }
}
