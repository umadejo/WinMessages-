using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

public sealed record IntervalOption(int Seconds)
{
    public string Label => Seconds == 60 ? Tr("1 minuto") : Seconds == 1 ? Tr("1 segundo") : Tr($"{Seconds} segundos");
}

/// <summary>Preguntas del registro, que se activa y se quita desde tres pestañas.</summary>
public static class RecorderQuestions
{
    public static (string Title, string Text) TurnOn(string folder) => (Tr("Activar registro"),
        Tr($"WinMessages se quedará en marcha, sin ventana, mientras tengas la sesión abierta. Anotará el procesador, la memoria, el disco, la red, los programas y las temperaturas.\n\n"
            + $"Se guarda en este equipo, en {folder}, un archivo comprimido por día. No se envía a ningún sitio, salvo a la carpeta que elijas. Lo que pasa de {JournalFormat.Days} días se borra solo.\n\n"
            + $"Para ello se crea una tarea programada, que se quita con el botón Desactivar registro. Mientras está activado, no se puede mover ni cambiar el archivo del programa.\n\n¿Lo activo?"));

    public static (string Title, string Text) TurnOff() => (Tr("Desactivar registro"),
        Tr("Se quita la tarea programada de WinMessages y deja de anotarse el consumo y las temperaturas. Lo anotado hasta ahora se conserva.\n\n¿Lo desactivo?"));
}

/// <summary>Activa el registro, elige cada cuánto se anota y dónde se copia, y prueba esa carpeta.</summary>
public sealed class JournalSetup : Observable
{
    // Lo que ocupa un día con una muestra por segundo, para calcular cuántos caben. Medido.
    private const long BytesPerDay = 8L << 20;
    private const int SharePort = 445;
    private static readonly TimeSpan FolderTimeout = TimeSpan.FromSeconds(40);

    private readonly IJournalStore store;
    private readonly IRecorderTask task;
    private readonly INetworkProbe probe;
    private readonly IBrowser browser;
    private readonly bool isAllowed;
    private CancellationTokenSource? testing;
    private JournalSettings settings = JournalSettings.Default;
    private JournalCopyState? copy;
    private RecorderState? recorder;
    private ObservableCollection<ProbeLine> lines = [];
    private string folderText = "";
    private string message = "";
    private string result = "";
    private bool hasFailed;
    private bool isRead;
    private bool isBusy;

    public JournalSetup(IJournalStore store, IRecorderTask task, INetworkProbe probe, IBrowser browser, bool isAllowed)
    {
        (this.store, this.task, this.probe, this.browser, this.isAllowed) = (store, task, probe, browser, isAllowed);
        RecordCommand = new Command(() => _ = ToggleAsync(), () => isAllowed && !isBusy && recorder is not null);
        TestCommand = new Command(() => _ = TestAsync(), () => isAllowed && !isBusy && testing is null && FolderText.Trim().Length > 0);
        CancelCommand = new Command(() => testing?.Cancel(), () => testing is not null);
        UseCommand = new Command(() => _ = UseAsync(FolderText), () => isAllowed && !isBusy && testing is null && FolderText.Trim().Length > 0 && !FolderText.Trim().Equals(settings.Folder, StringComparison.OrdinalIgnoreCase));
        ForgetCommand = new Command(() => _ = UseAsync(""), () => isAllowed && !isBusy && settings.Folder.Length > 0);
        OpenCommand = new Command(OpenFolder, () => isAllowed);
        ClearCommand = new Command(() => _ = ClearAsync(), () => isAllowed && !isBusy);
    }

    /// <summary>Ha cambiado algo que se ve en las gráficas o en las otras pestañas con registro.</summary>
    public event Action? Changed;

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public Command RecordCommand { get; }

    public Command TestCommand { get; }

    public Command CancelCommand { get; }

    /// <summary>Copia desde ahora los registros a la carpeta escrita.</summary>
    public Command UseCommand { get; }

    /// <summary>Deja de copiarlos.</summary>
    public Command ForgetCommand { get; }

    public Command OpenCommand { get; }

    public Command ClearCommand { get; }

    public bool IsAllowed => isAllowed;

    public bool IsBusy => isBusy;

    public bool IsOn => recorder == RecorderState.On;

    public string RecordLabel => IsOn ? Tr("Desactivar _registro…") : Tr("Activar _registro…");

    public IReadOnlyList<IntervalOption> Intervals { get; } = [.. JournalSettings.Seconds.Select(seconds => new IntervalOption(seconds))];

    /// <summary>Cada cuánto se anota. Si el registro está en marcha, cambia en unos segundos.</summary>
    public IntervalOption Interval
    {
        get => Intervals.First(option => option.Seconds == (int)settings.Interval.TotalSeconds);
        set
        {
            if (value is not null && value != Interval)
            {
                _ = ApplyAsync(() => store.SaveSettings(settings with { Interval = TimeSpan.FromSeconds(value.Seconds) }), Tr($"Se anotará cada {value.Label}."));
            }
        }
    }

    public string LocalFolder => store.Folder;

    public string FolderHint => Tr("Por ejemplo, D:\\Registros, \\\\NAS\\registros o \\\\192.168.1.50\\registros");

    public string FolderText
    {
        get => folderText;
        set
        {
            Set(ref folderText, value);
            RefreshButtons();
        }
    }

    /// <summary>Resultado del último cambio o, si no hay, el estado del registro.</summary>
    public string Message => message.Length > 0 ? message : !isRead ? "" : recorder switch
    {
        _ when !isAllowed => Tr("Como administrador no se cambia el registro ni se guarda nada. Abre el programa de la forma normal."),
        RecorderState.On => Tr($"Registro activado: se anota cada {Interval.Label}."),
        RecorderState.Elsewhere => Tr("El registro usa otra copia de WinMessages, una versión anterior o una que ya no existe. Pulsa Activar registro para que use esta."),
        RecorderState.Off => Tr("Registro desactivado."),
        _ => Tr("No se ha podido preguntar a Windows si el registro está activado."),
    };

    /// <summary>Dónde se copia y cómo fue la última vez.</summary>
    public string CopyText => settings.Folder.Length == 0 ? Tr("No se copian a ningún otro sitio.")
        : copy is null ? Tr($"Se copian a {settings.Folder}. Todavía no se ha hecho ninguna copia: se hace una al activar el registro y otra cada hora.")
        : copy.Error.Length == 0 ? Tr($"Se copian a {settings.Folder}. Última copia: {copy.Copied?.ToLocalTime():dd/MM/yyyy HH:mm}.")
        : Tr($"No se ha podido copiar a {settings.Folder}: {copy.Error} Se sigue anotando en este equipo y se vuelve a intentar cada 10 minutos.")
            + (copy.Copied is { } time ? Tr($" Última copia: {time.ToLocalTime():dd/MM/yyyy HH:mm}.") : "");

    public bool HasCopyError => settings.Folder.Length > 0 && copy?.Error.Length > 0;

    /// <summary>Pasos de la prueba de la carpeta.</summary>
    public ObservableCollection<ProbeLine> Lines => lines;

    /// <summary>Resumen de la prueba.</summary>
    public string Result => result;

    public bool HasResult => result.Length > 0;

    public bool HasFailed => hasFailed;

    /// <summary>Vuelve a leer los ajustes, la última copia y si el registro está activado.</summary>
    public async Task RefreshAsync()
    {
        var read = await Task.Run(() => (Try(store.LoadSettings) ?? JournalSettings.Default, Try(store.LoadCopyState), TryRead()));

        // Se mira ahora: el usuario puede haber escrito mientras se leía.
        var isEdited = !FolderText.Trim().Equals(settings.Folder, StringComparison.OrdinalIgnoreCase);
        (settings, copy, recorder) = read;
        isRead = true;
        if (!isEdited)
        {
            folderText = settings.Folder;
        }

        Notify("");
        RefreshButtons();
    }

    public async Task ToggleAsync()
    {
        var turnsOff = IsOn;
        var (title, text) = Languages.Official(() => turnsOff ? RecorderQuestions.TurnOff() : RecorderQuestions.TurnOn(store.Folder));
        if (!isBusy && isAllowed && Confirm(title, text))
        {
            await ApplyAsync(turnsOff ? task.TurnOff : task.TurnOn, turnsOff ? Tr("Registro desactivado.") : Tr("Registro activado. Las primeras muestras se ven en unos 20 segundos: pulsa Actualizar registro."));
        }
    }

    public async Task ClearAsync()
    {
        var (title, text) = Languages.Official(() => (Tr("Borrar registros"),
            Tr($"Se borran los registros detallados guardados en {store.Folder}. No se pueden recuperar.\n\nLos copiados a otra carpeta no se tocan, ni tampoco el historial de las pestañas Recursos y Temperaturas.\n\n¿Los borro?")));
        if (!isBusy && isAllowed && Confirm(title, text))
        {
            await ApplyAsync(store.Clear, Tr("Registros borrados."));
        }
    }

    /// <summary>Comprueba la carpeta escrita paso a paso, y para en el primero que falla.</summary>
    public async Task TestAsync()
    {
        if (testing is not null || !isAllowed)
        {
            return;
        }

        using var cancellation = testing = new CancellationTokenSource();
        lines = [];
        Notify(nameof(Lines));
        SetMessage("");
        SetResult(Tr("Probando…"), failed: false);
        RefreshButtons();
        try
        {
            var isGood = await RunStepsAsync(cancellation.Token);
            SetResult(isGood ? Tr("La carpeta funciona. Pulsa Usar esta carpeta para copiar ahí los registros.") : Tr("La carpeta no se puede usar todavía. Mira el paso marcado."), !isGood);
        }
        catch (OperationCanceledException)
        {
            SetResult(Tr("Prueba cancelada."), failed: false);
        }
        finally
        {
            testing = null;
            RefreshButtons();
        }
    }

    /// <summary>La prueba, para copiar.</summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder().AppendLine(Message).AppendLine(CopyText);
            foreach (var line in Lines)
            {
                text.Append(line.Name).Append('\t').AppendLine(line.Value);
            }

            return text.Append(Result).ToString();
        }
    }

    private async Task<bool> RunStepsAsync(CancellationToken cancellation)
    {
        string path;
        try
        {
            path = JournalFolder.Normalize(FolderText);

            // Una letra de red no dice a qué equipo lleva: se averigua antes, si contesta.
            path = await RunAsync(() => Path.GetPathRoot(path) is [not '\\', ..] root && new DriveInfo(root).DriveType == DriveType.Network ? JournalFolder.Resolve(path) : path, cancellation);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Fail(Tr("Ruta"), JournalFolder.DescribeError(error));
        }

        var computer = JournalFolder.GetComputer(path);
        if (computer.Length > 0 && !await TestComputerAsync(computer, cancellation))
        {
            return false;
        }

        string folder;
        try
        {
            folder = await RunAsync(() => JournalFolder.Resolve(path), cancellation);
            Add(Tr("Entrar en la carpeta"), Tr($"Se puede entrar: {folder}"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Fail(Tr("Entrar en la carpeta"), $"{JournalFolder.DescribeError(error)} {JournalFolder.Advise(error)}");
        }

        try
        {
            var (write, read) = await RunAsync(() => store.TryFolder(folder), cancellation);
            Add(Tr("Escribir y leer"), Tr($"El archivo de prueba se ha escrito, se ha leído igual y se ha borrado. Escribe a {JournalReport.DiskRate(write)} y lee a {JournalReport.DiskRate(read)}."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Fail(Tr("Escribir y leer"), $"{JournalFolder.DescribeError(error)} {Tr("Ese usuario necesita permiso para escribir y borrar en la carpeta.")}");
        }

        var free = await RunAsync(() => FolderSpace.Read(folder), cancellation);
        if (free is { } bytes)
        {
            Add(Tr("Espacio"), JournalFolder.DescribeSpace(bytes, BytesPerDay), bytes < BytesPerDay * JournalFormat.Days);
        }
        else
        {
            Add(Tr("Espacio"), Tr("Ese equipo no dice cuánto espacio queda."));
        }

        return true;
    }

    private async Task<bool> TestComputerAsync(string computer, CancellationToken cancellation)
    {
        ProbeTarget target;
        try
        {
            target = await probe.FindAsync(computer, cancellation);
            Add(Tr("Encontrar el equipo"), $"{computer} → {target.Address}");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Fail(Tr("Encontrar el equipo"), Tr($"No se encuentra {computer}. Comprueba el nombre y que esté encendido. Si es un NAS, prueba con su dirección IP, como \\\\192.168.1.50\\registros."));
        }

        var port = await probe.ConnectAsync(target, SharePort, cancellation);
        if (port.Outcome == PortOutcome.Open)
        {
            Add(Tr("Compartir archivos"), Tr($"El equipo contesta en el puerto {SharePort}, el de las carpetas compartidas."));
            return true;
        }

        return Fail(Tr("Compartir archivos"), Tr($"El equipo está, pero no contesta en el puerto {SharePort}, el de las carpetas compartidas. En un NAS, activa SMB. En Windows, comparte la carpeta y revisa que la red esté como privada."));
    }

    private bool Fail(string step, string text)
    {
        Add(step, text, isWarning: true);
        return false;
    }

    private void Add(string step, string text, bool isWarning = false) => Lines.Add(new($"{Lines.Count + 1}. {step}", text, isWarning));

    private async Task UseAsync(string text)
    {
        if (isBusy || !isAllowed)
        {
            return;
        }

        var next = "";
        if (text.Trim().Length > 0)
        {
            try
            {
                next = await RunAsync(() => JournalFolder.Resolve(text), CancellationToken.None);
            }
            catch (Exception error)
            {
                SetMessage(Tr($"No se puede usar esa carpeta: {JournalFolder.DescribeError(error)} Pulsa Probar carpeta para saber qué falla."));
                return;
            }

            // La de siempre: no hay nada que copiar.
            next = next.Equals(TryResolve(store.Folder), StringComparison.OrdinalIgnoreCase) ? "" : next;
        }

        folderText = next;
        await ApplyAsync(
            () => store.SaveSettings(settings with { Folder = next }),
            next.Length == 0 ? Tr("Los registros se quedan solo en este equipo. Los ya copiados siguen donde están.") : Tr($"Los registros se copiarán a {next}, en una carpeta con el nombre de este equipo."));
    }

    private static string TryResolve(string folder)
    {
        try
        {
            return JournalFolder.Resolve(folder);
        }
        catch (Exception)
        {
            return folder;
        }
    }

    private void OpenFolder()
    {
        try
        {
            var text = FolderText.Trim();
            browser.OpenFolder(text.Length > 0 ? JournalFolder.Normalize(text) : store.Folder);
        }
        catch (Exception error)
        {
            SetMessage(Tr($"No se puede abrir la carpeta: {error.Message}"));
        }
    }

    private async Task ApplyAsync(Action change, string done)
    {
        SetBusy(true);
        try
        {
            await Task.Run(change);
            await RefreshAsync();
            SetMessage(done);
            Changed?.Invoke();
        }
        catch (Exception error)
        {
            SetMessage(Tr($"No se ha podido hacer el cambio ({error.GetType().Name}): {error.Message}"));
        }

        Notify(nameof(Interval));
        SetBusy(false);
    }

    // Windows puede tardar mucho en rendirse con un equipo que no contesta, y no se puede interrumpir: se deja de esperar.
    private static Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellation) => Task.Run(action, cancellation).WaitAsync(FolderTimeout, cancellation);

    private static T? Try<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private RecorderState? TryRead()
    {
        try
        {
            return task.Read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void SetMessage(string text)
    {
        message = text;
        Notify(nameof(Message));
    }

    private void SetResult(string text, bool failed)
    {
        (result, hasFailed) = (text, failed);
        Notify(nameof(Result));
        Notify(nameof(HasResult));
        Notify(nameof(HasFailed));
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        foreach (var command in (Command[])[RecordCommand, TestCommand, CancelCommand, UseCommand, ForgetCommand, OpenCommand, ClearCommand])
        {
            command.Refresh();
        }
    }
}
