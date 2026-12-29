using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Pestaña con historial. El registro es uno para todas: la tarea programada anota a la vez el consumo y las temperaturas.
/// </summary>
public abstract class RecorderPanel<T> : SnapshotPanel<T> where T : class
{
    private const string Folder = @"%LOCALAPPDATA%\WinMessages";

    private readonly IHistoryStore store;
    private readonly IRecorderTask task;
    private readonly bool isAllowed;
    private string message = "";
    private bool isBusy;

    protected RecorderPanel(Func<T> read, Func<T, DateTime> getTime, string what, IHistoryStore store, IRecorderTask task, bool isAllowed)
        : base(read, getTime, what)
    {
        this.store = store;
        this.task = task;
        this.isAllowed = isAllowed;
        RecordCommand = new Command(() => _ = ToggleRecorderAsync(), () => isAllowed && !isBusy && Recorder is not null);
        ClearCommand = new Command(() => _ = ClearAsync(), () => isAllowed && !isBusy && StoredCount > 0);
    }

    /// <summary>Ha cambiado el registro o el historial, que también enseña la otra pestaña.</summary>
    public event Action? RecorderChanged;

    /// <summary>Se está haciendo un cambio en Windows o en el historial.</summary>
    public bool IsBusy => isBusy;

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    /// <summary>Activa o desactiva el registro.</summary>
    public Command RecordCommand { get; }

    /// <summary>Borra el historial.</summary>
    public Command ClearCommand { get; }

    public string RecordLabel => Recorder == RecorderState.On ? Tr("Desactivar _registro…") : Tr("Activar _registro…");

    /// <summary>Resultado del último cambio o, si no hay, el estado del registro.</summary>
    public string Message => message.Length > 0 ? message : !HasReport ? "" : Recorder switch
    {
        _ when !isAllowed => Tr("Como administrador no se cambia el registro ni se borra el historial. Abre el programa de la forma normal."),
        _ when HistoryError.Length > 0 => Tr($"No se puede leer el historial: {HistoryError}"),
        RecorderState.On => Tr("Registro activado: aquí se ve una anotación cada 5 minutos. El detalle, segundo a segundo, está en la pestaña Registros."),
        RecorderState.Elsewhere => Tr("El registro usa otra copia de WinMessages, una versión anterior o una que ya no existe. Pulsa Activar registro para que use esta."),
        RecorderState.Off when StoredCount > 0 => Tr("Registro desactivado: la gráfica no recibe datos nuevos."),
        RecorderState.Off => Tr("Registro desactivado. Actívalo para tener la gráfica de los últimos días."),
        _ => Tr("No se ha podido preguntar a Windows si el registro está activado."),
    };

    /// <summary><c>null</c> si no se ha podido preguntar a Windows, o todavía no se ha hecho.</summary>
    protected abstract RecorderState? Recorder { get; }

    /// <summary>Por qué no se ha podido leer el historial, o vacío.</summary>
    protected abstract string HistoryError { get; }

    protected abstract int StoredCount { get; }

    public async Task ToggleRecorderAsync()
    {
        if (Recorder == RecorderState.On)
        {
            await ApplyAsync(
                RecorderQuestions.TurnOff,
                task.TurnOff,
                Tr("Registro desactivado."));
        }
        else
        {
            await ApplyAsync(
                () => RecorderQuestions.TurnOn(Folder),
                task.TurnOn,
                Tr("Registro activado. Actualiza dentro de un minuto para ver la primera anotación."));
        }
    }

    public Task ClearAsync() => ApplyAsync(
        () => (Tr("Borrar historial"),
            Tr($"Se borra todo el historial guardado en este equipo: el de recursos y el de temperaturas. No se puede recuperar.\n\nAnotaciones guardadas: {StoredCount}\n\n¿Lo borro?")),
        store.Clear,
        Tr("Historial borrado."));

    /// <summary>Lee lo guardado y el estado de la tarea. Si algo falla, el resto de la toma se puede ver igual.</summary>
    protected static (IReadOnlyList<TItem> History, RecorderState? Recorder, string Error) ReadStored<TItem>(Func<IReadOnlyList<TItem>> load, IRecorderTask task)
    {
        IReadOnlyList<TItem> history = [];
        var error = "";
        try
        {
            history = load();
        }
        catch (Exception problem)
        {
            error = problem.Message;
        }

        RecorderState? state = null;
        try
        {
            state = task.Read();
        }
        catch (Exception)
        {
            // El aviso lo da Message.
        }

        return (history, state, error);
    }

    /// <summary>Hay una toma nueva: el resultado del cambio anterior ya no viene a cuento.</summary>
    protected void ForgetResult() => message = "";

    protected override void RefreshButtons()
    {
        RecordCommand.Refresh();
        ClearCommand.Refresh();
    }

    private async Task ApplyAsync(Func<(string Title, string Text)> question, Action change, string done)
    {
        var (title, text) = Languages.Official(question);
        if (isBusy || !isAllowed || !Confirm(title, text))
        {
            return;
        }

        SetBusy(true);
        string result;
        try
        {
            await Task.Run(change);

            // Una lectura empezada antes del cambio no lo enseñaría.
            if (IsReading)
            {
                await RefreshAsync();
            }

            await RefreshAsync();
            result = done;
            RecorderChanged?.Invoke();
        }
        catch (Exception error)
        {
            result = Tr($"No se ha podido hacer el cambio ({error.GetType().Name}): {error.Message}");
        }

        message = result;
        Notify(nameof(Message));
        SetBusy(false);
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }
}
