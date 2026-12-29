using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Excepciones de Microsoft Defender. La ventana no puede verlas ni cambiarlas: lo pide a una copia elevada, que devuelve la lista al terminar.
/// </summary>
public sealed class DefenderPanel : SnapshotPanel<DefenderStatus>
{
    private readonly IAdminTask admin;
    private readonly Func<string, string?> check;
    private readonly Func<string, bool> exists;
    private ExclusionRow? selectedRow;
    private string pathText = "";
    private string message = "";
    private DateTime? listTime;
    private bool isBusy;

    /// <param name="check">Por qué no se puede excluir una ruta, o <c>null</c>.</param>
    public DefenderPanel(IDefenderReader reader, IAdminTask admin, Func<string, string?>? check = null, Func<string, bool>? exists = null)
        : base(reader.Read, status => status.Time, "Microsoft Defender")
    {
        this.admin = admin;
        this.check = check ?? ExclusionGuard.Check;
        this.exists = exists ?? (path => File.Exists(path) || Directory.Exists(path));
        ListCommand = new Command(() => _ = ListAsync(), () => CanAsk);
        AddCommand = new Command(() => _ = AddAsync(), () => CanAsk);
        RemoveCommand = new Command(() => _ = RemoveAsync(), () => CanAsk && SelectedRow is not null);
    }

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public Command ListCommand { get; }

    public Command AddCommand { get; }

    public Command RemoveCommand { get; }

    /// <summary>La copia elevada está trabajando.</summary>
    public bool IsBusy => isBusy;

    public string State => Snapshot is null ? "" : DefenderReport.DescribeState(Snapshot);

    public bool HasWarning => Snapshot is { } status && !(status.IsMain && status.IsRealTime);

    public string PathText
    {
        get => pathText;
        set => Set(ref pathText, value);
    }

    /// <summary>Resultado de la última petición, o por qué no se puede hacer.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public string ListTitle => listTime is { } time ? Tr($"Excepciones a las {time:HH:mm:ss}: {Rows.Count}") : Tr("Excepciones");

    public string Empty => Rows.Count > 0 ? ""
        : listTime is null ? Tr("Pulsa Ver excepciones. Windows pide permiso de administrador para enseñarlas.")
        : Tr("No hay ninguna: Microsoft Defender lo vigila todo.");

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<ExclusionRow> Rows { get; } = new([]);

    public ExclusionRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            Set(ref selectedRow, value);
            RefreshButtons();
        }
    }

    public override string Text => string.Join(Environment.NewLine, new[] { State, ListTitle, DefenderReport.ToText(Rows) }.Where(text => text.Length > 0));

    private bool CanAsk => !isBusy && Snapshot?.IsMain == true;

    public Task ListAsync() => AskAsync(DefenderAction.List, null, Tr("Windows va a pedir permiso para leer las excepciones…"), "");

    public async Task AddAsync()
    {
        var path = ExclusionGuard.Clean(PathText);
        if (path.Length == 0)
        {
            Message = Tr("Elige la carpeta o el archivo que Defender no debe vigilar.");
            return;
        }

        // Fuera del hilo de la ventana: una unidad de red apagada tarda en contestar.
        if (await Task.Run(() => check(path)) is { } reason)
        {
            Message = reason;
            return;
        }

        if (await AskAsync(
            DefenderAction.Add, new(ExclusionKind.Path, path),
            Tr("Windows va a pedir permiso. Después, WinMessages te enseña la ruta para que la confirmes…"),
            Tr("Excepción añadida. Cuando ya no haga falta, quítala.")))
        {
            PathText = "";
        }
    }

    public async Task RemoveAsync()
    {
        if (SelectedRow is not { } row || isBusy)
        {
            return;
        }

        Message = "";
        var (title, text) = Languages.Official(() => (Tr("Quitar excepción"), DefenderReport.AskRemove(row)));
        if (Confirm(title, text))
        {
            await AskAsync(DefenderAction.Remove, row.Item, Tr("Windows va a pedir permiso para quitar la excepción…"), Tr("Excepción quitada. Microsoft Defender vuelve a vigilarlo."));
        }
    }

    protected override string Show(DefenderStatus next, DefenderStatus? previous) => "";

    protected override void RefreshButtons()
    {
        ListCommand.Refresh();
        AddCommand.Refresh();
        RemoveCommand.Refresh();
    }

    /// <returns>Si se ha hecho.</returns>
    private async Task<bool> AskAsync(DefenderAction action, Exclusion? item, string waiting, string done)
    {
        if (!CanAsk)
        {
            return false;
        }

        SetBusy(true);
        Message = waiting;
        try
        {
            var items = new List<Exclusion>();
            var isWhole = false;
            var language = Languages.Official(() => Languages.Current.Code);
            var code = await HelperPipe.RunAsync(
                admin,
                id => new DefenderCommand(id, language, action, item).ToArguments(),
                line =>
                {
                    if (line == DefenderCommand.End)
                    {
                        isWhole = true;
                    }
                    else if (Exclusion.Parse(line) is { } found)
                    {
                        items.Add(found);
                    }
                },
                CancellationToken.None);
            if (isWhole)
            {
                Rows.Replace(await Task.Run(() => items.Select(found => DefenderReport.ToRow(found, exists)).OrderByDescending(row => row.IsWarning).ThenBy(row => row.Value, StringComparer.OrdinalIgnoreCase).ToList()));
                listTime = DateTime.Now;
                SelectedRow = null;
                Notify(nameof(ListTitle));
                Notify(nameof(Empty));
            }

            var isDone = code == DefenderResult.Done && isWhole;
            Message = isDone ? done : DefenderResult.Describe(code);
            return isDone;
        }
        catch (Exception error)
        {
            Message = Tr($"No se puede hablar con Microsoft Defender ({error.GetType().Name}): {error.Message}");
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }
}
