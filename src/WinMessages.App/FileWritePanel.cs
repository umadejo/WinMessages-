using WinMessages.Core;

namespace WinMessages.App;

/// <summary>En qué archivos escribe cada proceso, segundo a segundo.</summary>
public interface IFileWrites
{
    /// <summary>Avisa de cada medida hasta que se cancela.</summary>
    /// <returns>Un código de <see cref="TrafficResult"/>, o <c>null</c> si el usuario no da el permiso.</returns>
    Task<int?> RunAsync(Action<FileWriteFrame> add, CancellationToken cancellation);

    /// <summary>Nombre de cada proceso, por su número.</summary>
    IReadOnlyDictionary<int, string> ReadNames();
}

/// <summary>Abre la copia auxiliar y escucha lo que mide. La ventana sigue sin permisos.</summary>
public sealed class FileWriteClient(IAdminTask admin) : IFileWrites
{
    private readonly PagingReader processes = new();

    public Task<int?> RunAsync(Action<FileWriteFrame> add, CancellationToken cancellation)
    {
        var files = new List<FileBytes>();
        return HelperPipe.RunAsync(
            admin,
            FileWriteCommand.Create,
            line =>
            {
                if (FileWriteFrame.Add(line, files) is { } frame)
                {
                    add(frame);
                }
            },
            cancellation);
    }

    public IReadOnlyDictionary<int, string> ReadNames() => (processes.Read() ?? []).ToDictionary(process => process.Id, process => TrafficReport.NameOf(process.Name));
}

/// <summary>Los archivos en los que se escribe. Solo se miran si el usuario lo pide y da el permiso. No se guardan.</summary>
public sealed class FileWritePanel : Observable
{
    /// <summary>Con más, la lista no ayuda.</summary>
    public const int MaxRows = 300;

    private readonly IFileWrites source;
    private FileWriteLog log = new();
    private Dictionary<int, string> names = [];
    private CancellationTokenSource? running;
    private string? program;
    private DateTime? since;
    private bool isVisible;
    private string message = "";

    public FileWritePanel(IFileWrites source)
    {
        this.source = source;
        StartCommand = new Command(() => _ = RunAsync(), () => !IsRunning);
        StopCommand = new Command(() => running?.Cancel(), () => IsRunning);
    }

    /// <summary>El usuario ha pedido ver los archivos.</summary>
    public event Action? Started;

    public Command StartCommand { get; }

    public Command StopCommand { get; }

    public bool IsRunning => running is not null;

    /// <summary>Por qué no se puede mirar, o cómo va.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public LiveList<FileWriteRow> Items { get; } = new(row => row.Key);

    /// <summary>Solo los de este programa, o <c>null</c> para verlos todos.</summary>
    public string? Program
    {
        get => program;
        set
        {
            program = value;
            Build();
        }
    }

    /// <summary>Con la lista escondida se sigue contando, pero no se prepara nada para verla.</summary>
    public bool IsVisible
    {
        get => isVisible;
        set
        {
            isVisible = value;
            Build();
        }
    }

    public string Title
    {
        get
        {
            if (since is not { } start)
            {
                return "";
            }

            var who = program ?? Tr("todos los programas");
            var stopped = IsRunning ? "" : Tr(" · Ya no se está mirando");
            return Tr($"Archivos en los que se ha pedido escribir desde las {start:HH:mm:ss}: {who}{stopped}{(Items.Count < MaxRows ? "" : Tr($" · Los {MaxRows} con más"))}");
        }
    }

    public string Empty => Items.Count > 0 ? ""
        : since is null ? Tr("Pulsa Ver en qué archivos para saberlo. Windows pedirá permiso.")
        : IsRunning && log.Count == 0 ? Tr("Midiendo…")
        : program is null ? Tr("Nadie ha escrito en ningún archivo todavía.")
        : Tr($"{program} no ha escrito en ningún archivo desde que se empezó a mirar.");

    public string Text => FileWriteReport.ToText(Title, Items.Select(item => item.Row));

    public async Task RunAsync()
    {
        if (IsRunning)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        running = cancellation;
        Message = Tr("Windows va a pedir permiso para ver en qué archivos se escribe…");
        Refresh();
        Started?.Invoke();
        try
        {
            // Las medidas llegan en este hilo, de una en una.
            var frames = System.Threading.Channels.Channel.CreateUnbounded<FileWriteFrame>();
            var measuring = CompleteAsync();
            var isFirst = true;
            await foreach (var frame in frames.Reader.ReadAllAsync(cancellation.Token))
            {
                if (isFirst)
                {
                    // Lo de antes se conserva hasta que hay algo nuevo: el usuario puede no dar el permiso.
                    (isFirst, log, since, Message) = (false, new(), DateTime.Now, "");
                    Refresh();
                }

                await AddAsync(frame);
            }

            Message = FileWriteReport.Describe(await measuring);

            async Task<int?> CompleteAsync()
            {
                try
                {
                    return await source.RunAsync(frame => frames.Writer.TryWrite(frame), cancellation.Token);
                }
                finally
                {
                    frames.Writer.TryComplete();
                }
            }
        }
        catch (OperationCanceledException)
        {
            Message = "";
        }
        catch (Exception error)
        {
            Message = Tr($"No se puede ver en qué archivos se escribe: {LineFormatter.ToSingleLine(error.Message)}");
        }
        finally
        {
            running = null;
            Build();
            Refresh();
        }
    }

    /// <summary>Vuelve a contar desde ahora.</summary>
    public void Forget()
    {
        (log, since) = (new(), IsRunning && since is not null ? DateTime.Now : null);
        Build();
    }

    private async Task AddAsync(FileWriteFrame frame)
    {
        IReadOnlyDictionary<int, string> found;
        try
        {
            found = await Task.Run(source.ReadNames);
        }
        catch (Exception)
        {
            // Sin nombre, lo escrito cuenta igual.
            found = new Dictionary<int, string>();
        }

        // Un programa que se acaba de cerrar aún puede tener algo en la cuenta. Los demás se olvidan: Windows reutiliza los números.
        var next = found.ToDictionary();
        foreach (var file in frame.Files)
        {
            if (names.TryGetValue(file.Id, out var name))
            {
                next.TryAdd(file.Id, name);
            }
        }

        names = next;
        log.Add(frame, id => names.GetValueOrDefault(id, TrafficReport.Unknown));
        Build();
    }

    private void Build()
    {
        if (isVisible)
        {
            Items.Place(log.GetRows(program, MaxRows));
            Notify(nameof(Title));
            Notify(nameof(Empty));
        }
    }

    private void Refresh()
    {
        Notify(nameof(IsRunning));
        Notify(nameof(Title));
        Notify(nameof(Empty));
        StartCommand.Refresh();
        StopCommand.Refresh();
    }
}
