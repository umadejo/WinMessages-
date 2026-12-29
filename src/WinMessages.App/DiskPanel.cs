using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <param name="Free">Espacio libre, en bytes.</param>
public sealed record DiskDrive(string Path, string Name, long Total, long Free)
{
    public string Label => Tr($"{Path.TrimEnd('\\')}{(Name.Length > 0 ? $" {Name}" : "")} · {ResourceReport.Size(Free)} libres de {ResourceReport.Size(Total)}");
}

/// <summary>Lee las unidades y lo que ocupan sus carpetas.</summary>
public interface IDiskReader
{
    IReadOnlyList<DiskDrive> ReadDrives();

    DiskFolder Scan(string path, Action<ScanProgress>? report, CancellationToken cancellation);
}

public sealed class DiskReader : IDiskReader
{
    public IReadOnlyList<DiskDrive> ReadDrives() =>
    [
        .. DriveInfo.GetDrives().Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
            .Select(drive => new DiskDrive(drive.Name, LineFormatter.ToSingleLine(drive.VolumeLabel), drive.TotalSize, drive.TotalFreeSpace)),
    ];

    public DiskFolder Scan(string path, Action<ScanProgress>? report, CancellationToken cancellation) => DiskScanner.Scan(path, report, cancellation);
}

public enum DiskList
{
    Contents,
    Folders,
    Files,
}

public sealed record DiskListOption(string Label, DiskList List);

/// <summary>Qué ocupa el disco. Nada se analiza ni se borra hasta que el usuario lo pide.</summary>
public sealed class DiskPanel : Observable
{
    private readonly IDiskReader reader;
    private readonly IFolderRemover remover;
    private readonly IBrowser browser;
    private readonly bool isAllowed;
    private CancellationTokenSource? running;
    private bool isRemoving;
    private IReadOnlyList<DiskDrive> drives = [];
    private DiskDrive? drive;
    private DiskFolder? root;
    private DiskFolder? current;
    private DiskListOption list;
    private DiskRow? selectedRow;
    private string? blocked;
    private bool isRebuilding;
    private string scanned = "";
    private string status = "";
    private string message = "";

    public DiskPanel(IDiskReader reader, IFolderRemover remover, IBrowser browser, bool isAllowed)
    {
        this.reader = reader;
        this.remover = remover;
        this.browser = browser;
        this.isAllowed = isAllowed;
        list = Lists[0];
        ScanCommand = new Command(() => _ = ScanAsync(), () => !IsBusy && Drive is not null);
        RefreshCommand = new Command(() => _ = RefreshAsync(), () => !IsBusy && (root is not null || Drive is not null));
        CancelCommand = new Command(() => running?.Cancel(), () => IsRunning);
        UpCommand = new Command(() => Open(current!.Parent!), () => !IsBusy && current?.Parent is not null);
        EnterCommand = new Command(() => Open(selectedRow!.Folder!), () => !IsBusy && selectedRow?.Folder is not null);
        ExploreCommand = new Command(Explore, () => isAllowed && !IsBusy && selectedRow?.Path.Length > 0);
        RecycleCommand = new Command(() => _ = RemoveAsync(toRecycleBin: true), () => CanRemove);
        DeleteCommand = new Command(() => _ = RemoveAsync(toRecycleBin: false), () => CanRemove);
    }

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public IReadOnlyList<DiskListOption> Lists { get; } =
        [new(Tr("Contenido de la carpeta"), DiskList.Contents), new(Tr("Carpetas más grandes"), DiskList.Folders), new(Tr("Archivos más grandes"), DiskList.Files)];

    /// <summary>Analiza la unidad elegida.</summary>
    public Command ScanCommand { get; }

    /// <summary>Repite el último análisis.</summary>
    public Command RefreshCommand { get; }

    public Command CancelCommand { get; }

    public Command UpCommand { get; }

    /// <summary>Entra en la carpeta elegida.</summary>
    public Command EnterCommand { get; }

    /// <summary>Muestra lo elegido en el Explorador.</summary>
    public Command ExploreCommand { get; }

    public Command RecycleCommand { get; }

    public Command DeleteCommand { get; }

    public bool IsRunning => running is not null;

    public bool IsBusy => IsRunning || isRemoving;

    public bool IsRemoving => isRemoving;

    public bool CanChoose => !IsBusy;

    public bool HasReport => root is not null;

    public IReadOnlyList<DiskDrive> Drives
    {
        get => drives;
        private set => Set(ref drives, value);
    }

    public DiskDrive? Drive
    {
        get => drive;
        set
        {
            Set(ref drive, value);
            RefreshButtons();
        }
    }

    public DiskListOption List
    {
        get => list;
        set
        {
            // La lista de opciones quita la elección al redibujarse.
            if (value is not null && value != list)
            {
                Set(ref list, value);
                Build(selectedRow?.Path);
            }
        }
    }

    /// <summary>Lo que hay en la carpeta abierta: es lo que dibuja el mapa, sea cual sea la lista.</summary>
    public IReadOnlyList<DiskRow> Contents { get; private set; } = [];

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<DiskRow> Rows { get; } = new([]);

    public DiskRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide Build.
            if (!isRebuilding)
            {
                blocked = value?.Folder is null ? null : remover.Check(value.Path);
                Set(ref selectedRow, value);
                Notify(nameof(Detail));
                Notify(nameof(MapRow));
                RefreshButtons();
            }
        }
    }

    /// <summary>Lo elegido en el mapa, que puede no estar en la lista.</summary>
    public DiskRow? MapRow
    {
        get => selectedRow is null ? null : Contents.FirstOrDefault(row => row.Path == selectedRow.Path && row.Name == selectedRow.Name);
        set
        {
            if (value is not null)
            {
                List = Lists[0];
                SelectedRow = value;
            }
        }
    }

    /// <summary>Carpeta abierta y lo que ocupa.</summary>
    public string Title => current is null ? "" : $"{LineFormatter.ToSingleLine(current.Path)} · {DiskReport.Describe(current)}";

    /// <summary>Lo elegido, con su ruta entera, y por qué no se puede borrar si es el caso.</summary>
    public string Detail
    {
        get
        {
            if (selectedRow is not { } row)
            {
                return current is null ? "" : Tr("Elige algo en el mapa o en la lista. Con doble clic se entra en una carpeta.");
            }

            var text = $"{(row.Path.Length > 0 ? LineFormatter.ToSingleLine(row.Path) : row.Name)}\n{row.SizeText}{(row.FileCount is { } count ? $" · {DiskReport.Count(count)}" : "")}";
            return row.Folder is null ? row.Path.Length > 0 ? Tr($"{text}\nDesde aquí solo se borran carpetas. Para borrar un archivo, ábrelo en el Explorador.") : text
                : blocked is not null ? $"{text}\n{blocked}"
                : text;
        }
    }

    public string Empty => current is null ? IsRunning ? Tr("Analizando…") : Tr("Elige una unidad y pulsa Analizar para ver qué la ocupa.") : Rows.Count == 0 ? Tr("No hay nada que mostrar aquí.") : "";

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Resultado del último borrado, o lo que falta por leer.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public string Text => DiskReport.ToText(Title, Rows);

    private bool CanRemove => isAllowed && !IsBusy && selectedRow?.Folder is not null && blocked is null;

    /// <summary>Lee qué unidades hay. Se repite al volver a la pestaña, por si se ha conectado otra.</summary>
    public async Task OpenAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            var found = await Task.Run(reader.ReadDrives);
            var chosen = Drive?.Path;
            Drives = found;
            Drive = found.FirstOrDefault(item => item.Path == chosen) ?? found.FirstOrDefault();
        }
        catch (Exception error)
        {
            Status = Tr($"No se pueden leer las unidades ({error.GetType().Name}): {error.Message}");
        }
    }

    public Task ScanAsync() => Drive is null ? Task.CompletedTask : ScanAsync(Drive.Path);

    public Task RefreshAsync() => root is null ? ScanAsync() : ScanAsync(root.Path);

    public async Task ScanAsync(string path)
    {
        if (IsBusy)
        {
            return;
        }

        var opened = current?.Path;
        using var cancellation = new CancellationTokenSource();
        running = cancellation;
        RefreshState();
        Message = "";
        try
        {
            Status = Tr("Analizando…");
            var progress = new Progress<ScanProgress>(value =>
            {
                if (running == cancellation)
                {
                    Status = Tr($"Analizando… {DiskReport.Count(value.Files)}, {ResourceReport.Size(value.Size)}");
                }
            });
            var next = await Task.Run(() => reader.Scan(path, ((IProgress<ScanProgress>)progress).Report, cancellation.Token), cancellation.Token);
            root = next;
            scanned = Tr($"Análisis de las {DateTime.Now:HH:mm:ss} · {DiskReport.Describe(next)}");
            running = null;
            Status = scanned;
            Message = next.DeniedCount switch
            {
                0 => "",
                1 => Tr("Windows no ha dejado leer una carpeta: lo que ocupa no está en la suma."),
                var count => Tr($"Windows no ha dejado leer {count} carpetas: lo que ocupan no está en la suma."),
            };

            // Al actualizar se vuelve a la carpeta que estaba abierta, si sigue ahí.
            Open(Find(opened) ?? next);
        }
        catch (OperationCanceledException)
        {
            Status = root is null ? Tr("Análisis cancelado.") : Tr($"Análisis cancelado. Se muestra el anterior. {scanned}");
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede analizar \"{path}\" ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            running = null;
            RefreshState();
        }

        await OpenAsync();
    }

    /// <summary>Entra en una carpeta, con doble clic en el mapa o en la lista.</summary>
    public void Open(DiskFolder folder)
    {
        if (!IsBusy)
        {
            // Al subir queda elegida la carpeta de la que se viene.
            var from = current?.Parent == folder ? current.Path : null;
            current = folder;
            list = Lists[0];
            Build(from);
            Notify("");
        }
    }

    public async Task RemoveAsync(bool toRecycleBin)
    {
        if (!CanRemove || selectedRow is not { Folder: { Parent: { } parent } folder, Path: var path })
        {
            return;
        }

        isRemoving = true;
        RefreshState();
        Message = "";
        try
        {
            // Se vuelve a contar: puede haber cambiado desde el análisis, y es lo que se pregunta.
            Status = Tr("Comprobando la carpeta…");
            var fresh = await Task.Run(() => reader.Scan(path, null, CancellationToken.None));
            var (title, text) = Languages.Official(() => (toRecycleBin ? Tr("Mover a la Papelera") : Tr("Borrar definitivamente"), Ask(path, fresh, toRecycleBin)));
            if (!Confirm(title, text))
            {
                return;
            }

            Status = toRecycleBin ? Tr("Moviendo a la Papelera…") : Tr("Borrando…");
            var result = await remover.RemoveAsync(path, toRecycleBin);
            if (result == RemovalResult.Done)
            {
                parent.Replace(folder, null);
                Message = toRecycleBin
                    ? Tr($"Carpeta en la Papelera: {path}. Los {ResourceReport.Size(fresh.Size)} quedarán libres cuando la vacíes.")
                    : Tr($"Carpeta borrada: {path}. Ocupaba {ResourceReport.Size(fresh.Size)}.");
            }
            else if (result == RemovalResult.DoesNotFit)
            {
                Message = Tr("No se ha borrado nada: Windows no puede llevar esa carpeta a la Papelera, porque no cabe o porque esa unidad no tiene.");
            }
            else
            {
                parent.Replace(folder, await Task.Run(() => reader.Scan(path, null, CancellationToken.None)));
                Message = Tr("No se ha podido borrar todo: algún archivo está en uso o Windows no da permiso. Cierra los programas que la usen y vuelve a intentarlo.");
            }
        }
        catch (Exception error)
        {
            Message = Tr($"No se ha podido borrar: {error.Message}");
        }
        finally
        {
            isRemoving = false;
            Status = scanned;
            Build(selectedRow?.Path);
            Notify("");
            RefreshState();
        }

        // Lo que queda libre ha cambiado.
        await OpenAsync();
    }

    private static string Ask(string path, DiskFolder folder, bool toRecycleBin)
    {
        var text = $"{LineFormatter.ToSingleLine(path)}\n{DiskReport.Describe(folder)}\n";
        if (folder.DeniedCount > 0)
        {
            text += Tr("\nDentro hay carpetas que no se han podido leer, así que puede ocupar más.\n");
        }

        if (path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase))
        {
            text += Tr("\nCUIDADO: está en AppData, donde los programas guardan sus datos y su configuración. Alguno puede dejar de funcionar o perder lo guardado.\n");
        }

        if (path.Split('\\').Any(name => name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
        {
            text += Tr("\nCUIDADO: está en OneDrive. También se borrará de la nube y de tus otros equipos.\n");
        }

        return text + (toRecycleBin
            ? Tr("\nSe mueve a la Papelera con todo lo que tiene dentro. Desde allí la puedes recuperar.\n\n¿La muevo?")
            : Tr("\nSe borra con todo lo que tiene dentro, sin pasar por la Papelera. NO SE PUEDE RECUPERAR.\n\n¿La borro?"));
    }

    private void Explore()
    {
        try
        {
            browser.ShowInExplorer(selectedRow!.Path);
        }
        catch (Exception error)
        {
            Message = Tr($"No se puede abrir el Explorador: {error.Message}");
        }
    }

    private DiskFolder? Find(string? path)
    {
        if (path is null || root is null || !path.StartsWith(root.Path, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var folder = root;
        foreach (var name in path[root.Path.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = folder?.Folders.FirstOrDefault(child => child.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        return folder;
    }

    private void Build(string? chosen)
    {
        Contents = current is null ? [] : DiskReport.GetContents(current);
        isRebuilding = true;
        Rows.Replace(current is null ? [] : list.List switch
        {
            DiskList.Folders => DiskReport.GetBiggestFolders(current),
            DiskList.Files => DiskReport.GetBiggestFiles(current),
            _ => Contents,
        });
        isRebuilding = false;
        SelectedRow = string.IsNullOrEmpty(chosen) ? null : Rows.FirstOrDefault(row => row.Path == chosen);
        Notify(nameof(Contents));
        Notify(nameof(MapRow));
        Notify(nameof(Empty));
    }

    private void RefreshState()
    {
        Notify(nameof(IsRunning));
        Notify(nameof(IsBusy));
        Notify(nameof(CanChoose));
        Notify(nameof(Empty));
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        foreach (var command in new[] { ScanCommand, RefreshCommand, CancelCommand, UpCommand, EnterCommand, ExploreCommand, RecycleCommand, DeleteCommand })
        {
            command.Refresh();
        }
    }
}
