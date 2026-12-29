using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Volcados de memoria del equipo. Solo muestra sus datos técnicos.</summary>
public sealed class DumpPanel : SnapshotPanel<DumpSnapshot>
{
    private readonly IDumpReader reader;
    private readonly bool isElevated;
    private readonly List<DumpFile> opened = [];
    private DumpRow? selectedRow;
    private string notice = "";
    private bool isRebuilding;

    public DumpPanel(IDumpReader reader, bool isElevated)
        : base(reader.Read, snapshot => snapshot.Time, Tr("la lista de volcados"))
    {
        this.reader = reader;
        this.isElevated = isElevated;
    }

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<DumpRow> Rows { get; } = new([]);

    public DumpRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide BuildRows.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                Notify(nameof(Detail));
                Notify(nameof(Modules));
                Notify(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedRow is not null;

    public string Detail => SelectedRow?.Detail ?? Tr("Elige un volcado para ver qué pasó.");

    public string Modules => SelectedRow?.Modules ?? "";

    public string Empty => HasReport && Rows.Count == 0 ? Tr("No hay volcados en las carpetas donde los guarda Windows.") : "";

    /// <summary>Lo que no se ha podido leer.</summary>
    public string Notice
    {
        get => notice;
        private set => Set(ref notice, value);
    }

    /// <summary>Hay algo sin leer que se podría ver como administrador.</summary>
    public bool CanElevate { get; private set; }

    public override string Text => Detail;

    /// <summary>Añade a la lista un volcado de cualquier carpeta y lo elige.</summary>
    public async Task OpenFileAsync(string path)
    {
        DumpFile file;
        try
        {
            file = await Task.Run(() => reader.Open(path));
        }
        catch (Exception error)
        {
            Notice = Tr($"No se puede abrir \"{LineFormatter.ToSingleLine(Path.GetFileName(path))}\": {error.Message}");
            return;
        }

        opened.RemoveAll(item => IsSame(item, file));
        opened.Add(file);
        BuildRows(Snapshot);
        SelectedRow = Rows.First(row => IsSame(row.File, file));
    }

    public void Report(string text) => Notice = text;

    protected override string Show(DumpSnapshot next, DumpSnapshot? previous)
    {
        BuildRows(next);
        return $" · {next.Files.Count} {(next.Files.Count == 1 ? Tr("volcado") : Tr("volcados"))}";
    }

    private void BuildRows(DumpSnapshot? snapshot)
    {
        var chosen = selectedRow?.File;
        var files = opened.Concat((snapshot?.Files ?? []).Where(file => !opened.Any(item => IsSame(item, file)))).ToList();
        isRebuilding = true;
        Rows.Replace(DumpReport.Create(new(DateTime.Now, files, [])));
        isRebuilding = false;
        SelectedRow = chosen is null ? null : Rows.FirstOrDefault(row => IsSame(row.File, chosen));

        var denied = files.Count(file => file.IsDenied);
        var blocked = snapshot?.Blocked ?? [];
        CanElevate = !isElevated && (denied > 0 || blocked.Count > 0);
        Notice = string.Join(" ", new[]
        {
            denied switch { 0 => "", 1 => Tr("Un volcado no se puede leer sin ser administrador."), _ => Tr($"{denied} volcados no se pueden leer sin ser administrador.") },
            blocked.Count == 0 ? "" : Tr($"Sin permiso para revisar del todo: {string.Join(", ", blocked)}."),
        }.Where(text => text.Length > 0));
        Notify(nameof(CanElevate));
        Notify(nameof(Empty));
    }

    private static bool IsSame(DumpFile first, DumpFile second) => first.Path.Equals(second.Path, StringComparison.OrdinalIgnoreCase);
}
