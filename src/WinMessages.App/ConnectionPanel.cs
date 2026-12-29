using WinMessages.Core;

namespace WinMessages.App;

public sealed record ConnectionOption(string Label, ConnectionFilter Filter);

/// <summary>Puertos en uso y el programa que los tiene, como <c>netstat -a</c>.</summary>
public sealed class ConnectionPanel : SnapshotPanel<ConnectionSnapshot>
{
    private IReadOnlyList<ConnectionRow> all = [];
    private ConnectionOption option;
    private ConnectionRow? selectedRow;
    private string search = "";
    private bool isRebuilding;

    public ConnectionPanel(IConnectionReader reader)
        : base(reader.Read, snapshot => snapshot.Time, Tr("la lista de conexiones"))
    {
        option = Options[0];
        BlockCommand = new Command(() => Request(false), CanFilter);
        AllowCommand = new Command(() => Request(true), CanFilter);
    }

    /// <summary>El usuario quiere una regla del cortafuegos para ese puerto: <c>true</c>, para permitirlo.</summary>
    public event Action<ConnectionRow, bool>? RuleRequested;

    public Command BlockCommand { get; }

    public Command AllowCommand { get; }

    public IReadOnlyList<ConnectionOption> Options { get; } =
    [
        new(Tr("Todas"), ConnectionFilter.All),
        new(Tr("Puertos abiertos"), ConnectionFilter.Open),
        new(Tr("Conexiones en curso"), ConnectionFilter.Active),
    ];

    /// <summary>Se filtra la toma ya leída, sin volver a preguntar a Windows.</summary>
    public ConnectionOption Option
    {
        get => option;
        set
        {
            Set(ref option, value);
            BuildRows();
        }
    }

    public string Search
    {
        get => search;
        set
        {
            Set(ref search, value);
            BuildRows();
        }
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<ConnectionRow> Rows { get; } = new([]);

    public ConnectionRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide BuildRows.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                Notify(nameof(Explanation));
                BlockCommand.Refresh();
                AllowCommand.Refresh();
            }
        }
    }

    public string Explanation => SelectedRow?.Explanation ?? Tr("Elige una fila para ver qué significa y dónde está el programa.");

    public string Count => all.Count == 0 ? "" : Tr($"Se muestran {Rows.Count} de {all.Count}");

    public string Empty => HasReport && Rows.Count == 0 ? Tr("Nada coincide con lo que buscas.") : "";

    /// <summary>Lo que se ve en la lista.</summary>
    public override string Text => ConnectionReport.ToText(Rows);

    protected override string Show(ConnectionSnapshot next, ConnectionSnapshot? previous)
    {
        all = ConnectionReport.Create(next);
        BuildRows();
        var tcp = next.Connections.Count(connection => connection.IsTcp);
        return Tr($" · {tcp} TCP y {next.Connections.Count - tcp} UDP")
            + (next.Processes is null ? Tr(" · No se han podido leer los nombres de los programas") : "");
    }

    // Una regla de entrada solo sirve para puertos abiertos a otros equipos.
    private bool CanFilter() => SelectedRow is { } row && row.Matches(ConnectionFilter.Open, "") && !OpenPort.IsLoopback(row.LocalAddress);

    private void Request(bool allows)
    {
        if (CanFilter())
        {
            RuleRequested?.Invoke(SelectedRow!, allows);
        }
    }

    private void BuildRows()
    {
        var chosen = selectedRow?.Connection;
        isRebuilding = true;
        Rows.Replace(all.Where(row => row.Matches(Option.Filter, Search)));
        isRebuilding = false;
        SelectedRow = chosen is null ? null : Rows.FirstOrDefault(row => row.Connection == chosen);
        Notify(nameof(Count));
        Notify(nameof(Empty));
    }
}
