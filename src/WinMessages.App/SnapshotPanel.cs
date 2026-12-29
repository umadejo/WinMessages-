namespace WinMessages.App;

/// <summary>Pestaña que muestra una toma del estado del equipo. Se lee al abrirla y cuando el usuario lo pide.</summary>
public abstract class SnapshotPanel<T> : Observable where T : class
{
    private readonly Func<T> read;
    private readonly Func<T, DateTime> getTime;
    private readonly string what;
    private T? snapshot;
    private CancellationTokenSource? reading;
    private Task current = Task.CompletedTask;
    private string status = "";

    /// <param name="what">Lo que se lee, para los avisos: «la red».</param>
    protected SnapshotPanel(Func<T> read, Func<T, DateTime> getTime, string what)
    {
        this.read = read;
        this.getTime = getTime;
        this.what = what;
        RefreshCommand = new Command(() => _ = RefreshAsync(), () => !IsReading);
        CancelCommand = new Command(() => reading?.Cancel(), () => IsReading);
    }

    public Command RefreshCommand { get; }

    public Command CancelCommand { get; }

    public bool IsReading => reading is not null;

    public bool HasReport => snapshot is not null;

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Texto para copiar.</summary>
    public abstract string Text { get; }

    protected T? Snapshot => snapshot;

    /// <summary>Primera lectura, al abrir la pestaña. Después, solo cuando el usuario la pide.</summary>
    public Task OpenAsync() => snapshot is null ? RefreshAsync() : Task.CompletedTask;

    /// <remarks>Si ya se está leyendo, espera a que termine esa lectura.</remarks>
    public Task RefreshAsync() => IsReading ? current : current = ReadAsync();

    private async Task ReadAsync()
    {
        using var cancellation = new CancellationTokenSource();
        SetReading(cancellation);
        Status = Tr("Leyendo…");
        try
        {
            // WaitAsync devuelve el control al cancelar, aunque Windows siga ocupado con la consulta.
            var next = await Task.Run(read, cancellation.Token).WaitAsync(cancellation.Token);
            var summary = Show(next, snapshot);
            snapshot = next;
            Status = Tr($"Toma de las {getTime(next):HH:mm:ss}{summary}");

            // Vacío: ha cambiado todo.
            Notify("");
            RefreshButtons();
        }
        catch (OperationCanceledException)
        {
            Status = snapshot is null ? Tr("Lectura cancelada.") : Tr($"Lectura cancelada. Se muestra la de las {getTime(snapshot):HH:mm:ss}.");
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede leer {what} ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            SetReading(null);
        }
    }

    /// <summary>Prepara lo que se muestra. Devuelve lo que se añade al estado.</summary>
    protected abstract string Show(T next, T? previous);

    /// <summary>Revisa los botones que dependen de la toma, cuando ya es la nueva.</summary>
    protected virtual void RefreshButtons()
    {
    }

    private void SetReading(CancellationTokenSource? value)
    {
        reading = value;
        Notify(nameof(IsReading));
        RefreshCommand.Refresh();
        CancelCommand.Refresh();
    }
}
