using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Procesos terminados que siguen ahí y programas parados. Solo mira: no cierra ninguno.</summary>
public sealed class ProcessPanel(IProcessStateReader reader) : SnapshotPanel<ProcessStateSnapshot>(reader.Read, snapshot => snapshot.Time, Tr("los procesos"))
{
    private ProcessStateReport? report;
    private EndedRow? selectedEnded;
    private StuckRow? selectedStuck;
    private bool isRebuilding;

    /// <remarks>Son siempre las mismas listas, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<EndedRow> Ended { get; } = new([]);

    public RowList<StuckRow> Stuck { get; } = new([]);

    /// <summary>Solo hay una elegida entre las dos listas. Una lista que pierde la elección no quita la de la otra.</summary>
    public EndedRow? SelectedEnded
    {
        get => selectedEnded;
        set
        {
            if (value is not null)
            {
                Select(value, null);
            }
        }
    }

    public StuckRow? SelectedStuck
    {
        get => selectedStuck;
        set
        {
            if (value is not null)
            {
                Select(null, value);
            }
        }
    }

    public string Summary => report?.Summary ?? "";

    public bool IsWarning => report?.IsWarning ?? false;

    public string Detail => selectedEnded?.Detail ?? selectedStuck?.Detail ?? Tr("Elige una fila para ver qué es y qué puedes hacer.");

    public string EmptyEnded => report is { Ended.Count: 0 } ? Tr("Ninguno: todos los procesos terminados se han ido.") : "";

    public string EmptyStuck => report is { Stuck.Count: 0 } ? Tr("Ninguno.") : "";

    public override string Text => report?.ToText() ?? "";

    protected override string Show(ProcessStateSnapshot next, ProcessStateSnapshot? previous)
    {
        report = ProcessStateReport.Create(next);
        var (ended, stuck) = (selectedEnded, selectedStuck);
        isRebuilding = true;
        Ended.Replace(report.Ended);
        Stuck.Replace(report.Stuck);
        isRebuilding = false;
        Select(
            ended is null ? null : Ended.FirstOrDefault(row => row.Path == ended.Path),
            stuck is null ? null : Stuck.FirstOrDefault(row => row.Id == stuck.Id && row.Program == stuck.Program));
        return Tr($" · En marcha: {next.Running}");
    }

    private void Select(EndedRow? ended, StuckRow? stuck)
    {
        // Al cambiar las filas, la lista quita la elección, que decide Show.
        if (isRebuilding)
        {
            return;
        }

        (selectedEnded, selectedStuck) = (ended, stuck);
        foreach (var name in (string[])[nameof(SelectedEnded), nameof(SelectedStuck), nameof(Detail)])
        {
            Notify(name);
        }
    }
}
