using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Quién ocupa la memoria en caché.</summary>
public interface ICacheReader
{
    /// <summary>Avisa de cada parte. Devuelve un código de <see cref="CacheResult"/>, o <c>null</c> si el usuario no da el permiso.</summary>
    Task<int?> ReadAsync(Action<CacheItem> add);
}

/// <summary>Lo lee una copia auxiliar como administrador, que termina enseguida.</summary>
public sealed class CacheClient(IAdminTask admin) : ICacheReader
{
    // En 32 bits no se puede: se dice sin pedir un permiso que no serviría de nada.
    public Task<int?> ReadAsync(Action<CacheItem> add) => !Environment.Is64BitProcess ? Task.FromResult<int?>(CacheResult.Not64Bit) : HelperPipe.RunAsync(
        admin,
        CacheCommand.Create,
        line =>
        {
            if (CacheItem.Parse(line) is { } item)
            {
                add(item);
            }
        },
        CancellationToken.None);
}

/// <summary>Lista de quién ocupa la caché. Es una toma: se repite solo cuando el usuario lo pide.</summary>
public sealed class CachePanel : Observable
{
    private readonly ICacheReader reader;
    private bool isReading;

    // Título de la lista que se ve, o vacío si no hay ninguna.
    private string summary = "";

    public CachePanel(ICacheReader reader)
    {
        this.reader = reader;
        ReadCommand = new Command(() => _ = ReadAsync(), () => !isReading);
        CloseCommand = new Command(Close, () => !isReading);
    }

    public Command ReadCommand { get; }

    /// <summary>Vuelve a la lista de programas.</summary>
    public Command CloseCommand { get; }

    public bool IsShown { get; private set; }

    public string ReadLabel => IsShown ? Tr("_Leer otra vez…") : Tr("Ver _quién ocupa la caché…");

    public string Title { get; private set; } = "";

    public string Note => Rows.Count == 0 ? "" : CacheReport.Note;

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<CacheRow> Rows { get; } = new([]);

    public string Text => CacheReport.ToText(Title, Rows);

    public async Task ReadAsync()
    {
        if (isReading)
        {
            return;
        }

        SetReading(true, Tr("Windows va a pedir permiso para leer quién ocupa la caché. Tarda unos segundos…"));
        string problem;
        try
        {
            var items = new List<CacheItem>();
            var code = await reader.ReadAsync(items.Add);
            if (code == CacheResult.Done && items.Count > 0)
            {
                Rows.Replace(CacheReport.Create(items));
                summary = Tr($"Caché a las {DateTime.Now:HH:mm:ss} · {CacheReport.Describe(items)}");
                problem = "";
            }
            else
            {
                problem = code == CacheResult.Done ? CacheResult.Describe(CacheResult.NotAvailable) : CacheResult.Describe(code);
            }
        }
        catch (Exception error)
        {
            problem = Tr($"No se puede leer quién ocupa la caché: {LineFormatter.ToSingleLine(error.Message)}");
        }

        // Si falla, se conserva la lista anterior, como en las demás pestañas.
        SetReading(false, problem.Length == 0 ? summary : summary.Length == 0 ? problem : Tr($"{problem} Se muestra la lectura anterior. {summary}"));
    }

    private void Close()
    {
        IsShown = false;
        Rows.Replace([]);
        Title = summary = "";
        Notify("");
    }

    private void SetReading(bool value, string title)
    {
        isReading = value;
        IsShown = true;
        Title = title;
        Notify("");
        ReadCommand.Refresh();
        CloseCommand.Refresh();
    }
}
