using System.Collections.ObjectModel;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Un programa abierto. Cambia por dentro: sustituir la fila en cada lectura quitaría la elección y el foco del teclado.</summary>
public sealed class QuotaItem(string path) : Observable
{
    public string Path => path;

    public string Name { get; } = QuotaReport.NameOf(path);

    /// <summary>La ruta, que puede llevar cualquier cosa, lista para verse.</summary>
    public string PathText { get; } = LineFormatter.ToSingleLine(path);

    public string Quota { get; private set; } = "";

    public string Cpu { get; private set; } = "";

    public string Memory { get; private set; } = "";

    public string Commit { get; private set; } = "";

    public int Count { get; private set; }

    public long CommitBytes { get; private set; }

    public bool IsLimited => Quota.Length > 0;

    public void Show(string quota, string cpu, long memory, long commit, int count)
    {
        (Quota, Cpu, Memory, Commit, Count, CommitBytes) = (quota, cpu, count == 0 ? "" : QuotaReport.Size(memory), count == 0 ? "" : QuotaReport.Size(commit), count, commit);
        Notify("");
    }
}

/// <summary>
/// Cuotas de procesador y de memoria de los programas que elige el usuario. Duran hasta que las quita o cierra la ventana.
/// Si activa las guardadas, la ventana solo escribe la lista: las pone <see cref="QuotaKeeper"/>, para que un programa no tenga dos topes a la vez.
/// </summary>
public sealed class QuotaPanel : Observable
{
    private readonly IQuotaReader reader;
    private readonly IQuotaJobs jobs;
    private readonly IQuotaStore store;
    private readonly IRecorderTask task;
    private readonly Func<bool> isKeeping;
    private readonly bool isAllowed;
    private readonly int cores;
    private readonly TimeSpan interval;
    private readonly Func<UsageWatcher>? createUsage;
    private readonly QuotaMeter meter;
    private readonly Dictionary<string, ActiveQuota> active = new(StringComparer.OrdinalIgnoreCase);

    // Lo guardado, si están activadas las cuotas guardadas. Si no, nulo.
    private Dictionary<string, Quota>? saved;
    private QuotaState state = QuotaState.Empty;
    private RecorderState? keeper;
    private bool wasKeeping;
    private bool isBusy;
    private UsageWatcher? usage;
    private UsageDay? today;
    private QuotaReading? reading;
    private CancellationTokenSource? watching;
    private QuotaItem? selected;
    private bool isVisible;
    private Task sampling = Task.CompletedTask;
    private bool isClosed;
    private bool asksAgain;
    private int changes;
    private string cpuText = "";
    private string memoryText = "";
    private string uploadText = "";
    private string minutesText = "";
    private string status = Tr("Leyendo…");
    private string message = "";

    public QuotaPanel(IQuotaReader reader, IQuotaJobs jobs, IQuotaStore store, IRecorderTask task, Func<bool> isKeeping, bool isAllowed, int cores, TimeSpan interval, Func<UsageWatcher>? createUsage = null)
    {
        this.reader = reader;
        this.jobs = jobs;
        this.store = store;
        this.task = task;
        this.isKeeping = isKeeping;
        this.isAllowed = isAllowed;
        this.cores = cores;
        this.interval = interval;
        this.createUsage = createUsage;
        meter = new QuotaMeter(cores);
        RefreshCommand = new Command(() => _ = RefreshAsync(), () => true);
        SetCommand = new Command(Set, () => isAllowed && !isBusy && selected is not null);
        RemoveCommand = new Command(() => Remove([selected!.Path]), () => !isBusy && selected is { IsLimited: true });
        RemoveAllCommand = new Command(() => Remove([.. Limited]), () => !isBusy && Limited.Any());
        SaveCommand = new Command(() => _ = ToggleSavedAsync(), () => isAllowed && !isBusy && keeper is not null);
    }

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public Command RefreshCommand { get; }

    public Command SetCommand { get; }

    public Command RemoveCommand { get; }

    public Command RemoveAllCommand { get; }

    /// <summary>Activa o desactiva las cuotas guardadas.</summary>
    public Command SaveCommand { get; }

    public string SaveLabel => saved is not null ? Tr("Dejar de _guardar cuotas…") : Tr("_Guardar cuotas…");

    /// <summary>Se está haciendo un cambio en Windows.</summary>
    public bool IsBusy => isBusy;

    /// <summary>Cuánto duran.</summary>
    public string Intro => saved is null ? Tr("Una cuota pone un tope a lo que puede usar un programa que tengas abierto. WinMessages nunca lo cierra. Las cuotas se quitan solas al cerrar esta ventana.")
        : Tr("Cuotas guardadas: se ponen solas cada vez que abres el programa, también con esta ventana cerrada. WinMessages nunca lo cierra. Duran hasta que las quites.");

    /// <summary>Primero, los que tienen cuota. Dentro de cada parte, por nombre, para que las filas no bailen.</summary>
    public ObservableCollection<QuotaItem> Items { get; } = [];

    /// <summary>Hay algún programa limitado.</summary>
    public bool HasQuotas => Limited.Any();

    private IEnumerable<string> Limited => saved?.Keys ?? (IEnumerable<string>)active.Keys;

    public QuotaItem? Selected
    {
        get => selected;
        set
        {
            // Lo escrito para un programa no debe acabar en otro.
            var isOther = value?.Path != selected?.Path;
            Set(ref selected, value);
            if (isOther)
            {
                var quota = (value is null ? null : GetQuota(value.Path)) ?? new(null, null);
                var fields = QuotaReport.ToFields(quota);
                (CpuText, MemoryText, UploadText, MinutesText) = (fields[0], fields[1], fields[2], fields[3]);
                Report("");
            }

            NotifyChoice();
        }
    }

    public string CpuText
    {
        get => cpuText;
        set
        {
            Set(ref cpuText, value);
            Notify(nameof(Hint));
        }
    }

    public string MemoryText
    {
        get => memoryText;
        set => Set(ref memoryText, value);
    }

    public string UploadText
    {
        get => uploadText;
        set => Set(ref uploadText, value);
    }

    public string MinutesText
    {
        get => minutesText;
        set => Set(ref minutesText, value);
    }

    public string Hint => QuotaReport.DescribeCpu(cpuText, cores);

    public string Title => selected is null ? Tr("Elige un programa de la lista") : Tr($"Cuota para {selected.Name}");

    public string Detail
    {
        get
        {
            if (selected is null)
            {
                return "";
            }

            return GetQuota(selected.Path) is null ? selected.PathText : $"{selected.PathText}\n{(saved is null ? DescribeOwn(selected, active[selected.Path]) : DescribeSaved(selected))}{DescribeTime(selected.Path)}";
        }
    }

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Resultado de lo último que se ha pedido.</summary>
    public string Message => message.Length > 0 ? message
        : !isAllowed ? Tr("Como administrador no se ponen cuotas. Abre el programa de la forma normal.")
        : keeper == RecorderState.Elsewhere ? ElsewhereText : "";

    private static string ElsewhereText => Tr("Las cuotas guardadas las pone otra copia de WinMessages, o una que ya no existe. Pulsa Guardar cuotas para que las ponga esta.");

    /// <summary>Para copiar.</summary>
    public string Text => string.Join(Environment.NewLine, Items
        .Select(item => string.Join('\t', item.Name, item.Quota, item.Cpu, item.Memory, item.Commit, item.Count, item.PathText))
        .Prepend(string.Join('\t', Tr("Programa"), Tr("Cuota"), Tr("CPU ahora"), Tr("Memoria RAM"), Tr("Memoria pedida"), Tr("Procesos"), Tr("Ruta"))));

    /// <summary>Se lee mientras la pestaña está a la vista. Con cuotas puestas, siempre: hay que limitar los procesos que el programa abra.</summary>
    public void Watch(bool isVisible)
    {
        this.isVisible = isVisible;
        UpdateWatch();
    }

    /// <remarks>Si ya se está leyendo, espera a que termine esa lectura.</remarks>
    public Task SampleAsync() => isClosed || !sampling.IsCompleted ? sampling : sampling = ReadAsync();

    private async Task ReadAsync()
    {
        try
        {
            // Otra ventana puede haber activado o quitado las guardadas.
            var asks = isAllowed && (keeper is null || asksAgain || isKeeping() != wasKeeping);
            asksAgain = false;
            var stamp = changes;
            var (next, found) = await Task.Run(() => (reader.Read(), ReadSaved(asks, keeper)));
            if (isClosed)
            {
                return;
            }

            reading = next;
            meter.Add(next);
            // Mientras se cambiaba algo, lo leído puede ser de antes.
            if (!isBusy && stamp == changes)
            {
                TakeSaved(found);
            }

            // Si uno falla, los demás siguen limitados. Se reintenta en la siguiente lectura.
            var problem = "";
            foreach (var quota in active.Values)
            {
                try
                {
                    Apply(quota);
                }
                catch (Exception error)
                {
                    problem = Tr($"No se ha podido limitar {QuotaReport.NameOf(quota.Path)}: {error.Message}");
                }
            }

            CountTime(found.Today);

            Show();
            Status = problem.Length > 0 ? problem : Tr($"En directo · {DateTime.Now:HH:mm:ss} · Con cuota: {Limited.Count()}");
        }
        catch (Exception error)
        {
            // Se reintenta en la siguiente. Las cuotas puestas siguen.
            Status = Tr($"No se pueden revisar los programas ({error.GetType().Name}): {error.Message}");
        }
    }

    /// <summary>Sigue con las cuotas de una ventana que se va a cerrar, sin quitarlas.</summary>
    public void TakeFrom(QuotaPanel previous)
    {
        foreach (var (path, quota) in previous.active.ToList())
        {
            active[path] = quota;
            previous.active.Remove(path);
        }


        previous.Close();
        UpdateWatch();
    }

    /// <summary>Al cerrar la ventana se quitan todas: nadie quedaría vigilándolas.</summary>
    public void Close()
    {
        isClosed = true;
        foreach (var quota in active.Values)
        {
            try
            {
                quota.Lift();
            }
            catch (Exception)
            {
                // La ventana ya no está para decirlo. El tope acaba al cerrar el programa limitado.
            }
        }

        foreach (var path in active.Keys.ToList())
        {
            active.Remove(path);
        }

        StopCounting();
        UpdateWatch();
    }

    private void Set()
    {
        Report("");
        var target = selected!;
        Quota quota;
        try
        {
            quota = QuotaReport.Parse(CpuText, MemoryText, UploadText, MinutesText);
        }
        catch (FormatException error)
        {
            Report(error.Message);
            return;
        }

        if (QuotaReport.Reject(quota, target.CommitBytes) is { Length: > 0 } problem)
        {
            Report(problem);
            return;
        }

        if (saved is null && wasKeeping)
        {
            // La otra copia puede haberle puesto ya un tope, y los dos se multiplicarían.
            Report(ElsewhereText);
            return;
        }

        if (saved is not null && !saved.ContainsKey(target.Path) && saved.Count >= SavedQuotas.Max)
        {
            Report(Tr($"Solo se pueden guardar {SavedQuotas.Max} cuotas. Quita antes alguna."));
            return;
        }

        var (title, text) = Languages.Official(() => QuotaReport.Ask(target.Path, quota, isSaved: saved is not null));
        if (!Confirm(title, text))
        {
            return;
        }

        // Mientras se preguntaba, la lista se ha podido leer otra vez y el programa puede haber pedido más.
        if (QuotaReport.Reject(quota, target.CommitBytes) is { Length: > 0 } late)
        {
            Report(late);
            return;
        }

        if (saved is not null)
        {
            Save(new(saved, saved.Comparer) { [target.Path] = quota }, Tr($"Cuota guardada: {QuotaReport.Describe(quota)}. Se pone en unos segundos."));
            return;
        }

        var isNew = !active.TryGetValue(target.Path, out var item);
        item ??= new ActiveQuota(target.Path, jobs);
        item.Set(quota);
        try
        {
            Apply(item);
            if (target.Count > 0 && item.Missing >= target.Count)
            {
                Forget(item);
                Report(Tr("Windows no deja limitar este programa. No se ha cambiado nada."));
                return;
            }

            active[target.Path] = item;
            Report(item.Missing == 0 ? Tr($"Cuota puesta: {QuotaReport.Describe(quota)}.")
                : Tr($"Cuota puesta: {QuotaReport.Describe(quota)}. Windows no deja limitar {item.Missing} de sus {target.Count} procesos."));
        }
        catch (Exception error)
        {
            // A medias no se queda: o la cuota entera, o ninguna.
            Forget(item);
            Report(isNew ? Tr($"No se ha podido poner la cuota: {error.Message}") : Tr($"No se ha podido cambiar la cuota, y se ha quitado la anterior: {error.Message}"));
        }
        finally
        {
            Show();
            UpdateWatch();
        }
    }

    /// <summary>Activa o desactiva las cuotas guardadas, tras preguntarlo.</summary>
    public async Task ToggleSavedAsync()
    {
        var turnsOff = saved is not null;
        Dictionary<string, Quota> next;
        try
        {
            // Las que quedaron de la vez anterior, y encima las que están puestas ahora.
            next = turnsOff ? [] : await Task.Run(store.Load);
        }
        catch (Exception error)
        {
            Report(Tr($"No se pueden leer las cuotas guardadas: {error.Message}"));
            return;
        }

        foreach (var (path, quota) in active)
        {
            next[path] = quota.Quota;
        }

        var (title, text) = Languages.Official(() => turnsOff ? QuotaReport.AskTurnOff() : QuotaReport.AskTurnOn(next));
        if (isBusy || !isAllowed || !Confirm(title, text))
        {
            return;
        }

        SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                if (turnsOff)
                {
                    task.TurnOff();
                    return;
                }

                store.Save(next);
                task.TurnOn();
            });

            // Las pone la otra copia dentro de unos segundos. Con las dos a la vez, los topes se multiplicarían.
            var problems = turnsOff ? 0 : LiftOwn([.. active.Keys]);
            StopCounting();
            (saved, state, keeper) = turnsOff ? (null, QuotaState.Empty, RecorderState.Off) : (next, QuotaState.Empty, RecorderState.On);
            Report(problems > 0 ? NotLifted
                : turnsOff && isKeeping() ? Tr("La tarea ya está quitada, pero WinMessages sigue en marcha en segundo plano y no contesta. Terminará al cerrar la sesión de Windows.")
                : turnsOff ? Tr("Cuotas quitadas. WinMessages ya no sigue en marcha para ponerlas.") : Tr("Cuotas guardadas activadas. Se ponen en menos de un minuto."));
        }
        catch (Exception error)
        {
            asksAgain = true;
            Report(Tr($"No se ha podido hacer el cambio ({error.GetType().Name}): {error.Message}"));
        }

        SetBusy(false);
        Show();
        UpdateWatch();
    }

    /// <summary>Lee la lista y vuelve a preguntar a Windows por la tarea.</summary>
    public async Task RefreshAsync()
    {
        asksAgain = true;
        await SampleAsync();
    }

    private sealed record SavedReading(RecorderState? Keeper, bool IsKeeping, Dictionary<string, Quota>? Quotas, QuotaState State, UsageDay? Today);

    private SavedReading ReadSaved(bool asks, RecorderState? known)
    {
        var found = asks ? Try(() => (RecorderState?)task.Read(), null) : known;
        if (asks && found != RecorderState.On)
        {
            Try(ForgetOldDays, false);
        }

        return found == RecorderState.On ? new(found, isKeeping(), Try(store.Load, null), Try(store.LoadState, QuotaState.Empty), Try(store.LoadUsage, null)) : new(found, isKeeping(), null, QuotaState.Empty, null);
    }

    // Sin nadie contando, los minutos de otro día se quedarían ahí.
    private bool ForgetOldDays()
    {
        var day = DateOnly.FromDateTime(DateTime.Now);
        if (store.LoadUsage() is { Programs.Count: > 0 } old && old.Day != day)
        {
            store.SaveUsage(UsageDay.Create(day));
        }

        return true;
    }

    // Con las guardadas activadas cuenta la otra copia, y aquí solo se lee.
    private void CountTime(UsageDay? kept)
    {
        if (saved is not null)
        {
            StopCounting();
            today = kept;
            return;
        }

        var quotas = active.ToDictionary(item => item.Key, item => item.Value.Quota, StringComparer.OrdinalIgnoreCase);
        if (usage is null && !quotas.Values.Any(quota => quota.Minutes is not null))
        {
            today = null;
            return;
        }

        usage ??= createUsage?.Invoke();
        usage?.Step(reading!, quotas);
        today = usage?.Current;
    }

    private void StopCounting()
    {
        usage?.Close();
        usage = null;
    }

    private string DescribeTime(string path) => GetQuota(path)?.Minutes is null ? ""
        : "\n" + (today is { } day && day.Day == DateOnly.FromDateTime(DateTime.Now) && day.Programs.GetValueOrDefault(path) is { } time ? QuotaReport.DescribeUsed(time.Used, time.IsMuted) : QuotaReport.DescribeUsed(TimeSpan.Zero, false));

    private void TakeSaved(SavedReading found)
    {
        (keeper, wasKeeping) = (found.Keeper, found.IsKeeping);
        if (found.Keeper == RecorderState.On)
        {
            // Si ahora no se puede leer, sigue la de antes.
            (saved, state) = (found.Quotas ?? saved ?? new(StringComparer.OrdinalIgnoreCase), found.State);
            if (active.Count > 0)
            {
                // Las ha activado otra ventana: de las de esta se encarga ella.
                foreach (var item in active.Values.ToList())
                {
                    Forget(item);
                }
            }
        }
        else
        {
            saved = null;
        }

        Notify(nameof(SaveLabel));
        Notify(nameof(Intro));
        Notify(nameof(Message));
    }

    private void Save(Dictionary<string, Quota> next, string done)
    {
        try
        {
            store.Save(next);
            saved = next;
            changes++;
            Report(done);
        }
        catch (Exception error)
        {
            Report(Tr($"No se ha podido guardar: {error.Message}"));
        }

        Show();
    }

    private Quota? GetQuota(string path) => saved is not null ? saved.GetValueOrDefault(path) : active.TryGetValue(path, out var quota) ? quota.Quota : null;

    private static string DescribeOwn(QuotaItem item, ActiveQuota quota) =>
        item.Count == 0 ? Tr("Ahora está cerrado. Si lo abres con esta ventana abierta, la cuota se le pone sola.")
        : quota.Missing > 0 ? Tr($"Cuota puesta, pero Windows no deja limitar {quota.Missing} de sus {item.Count} procesos.")
        : quota.MemoryWaits ? QuotaReport.MemoryWaits
        : !quota.Quota.HasLimits ? NoticeOnly
        : Tr("Cuota puesta en todos sus procesos.");

    private static string NoticeOnly => Tr("Aviso puesto. No tiene ningún tope.");

    private string DescribeSaved(QuotaItem item) =>
        !wasKeeping ? Tr("Guardada. WinMessages todavía no está en marcha en segundo plano: se pone en menos de un minuto.")
        : item.Count == 0 ? Tr("Guardada. Ahora está cerrado: se pone sola cuando lo abras.")
        : state.Get(item.Path, QuotaNotice.Leftover) is > 0 and var old ? Tr($"Guardada, pero {old} de sus procesos siguen con el tope de antes, porque WinMessages se cerró sin quitarlo. Cierra el programa y vuelve a abrirlo.")
        : state.Get(item.Path, QuotaNotice.Refused) is > 0 and var refused ? Tr($"Guardada, pero Windows no deja limitar {refused} de sus {item.Count} procesos.")
        : state.Get(item.Path, QuotaNotice.MemoryWaits) > 0 ? QuotaReport.MemoryWaits
        : saved![item.Path].HasLimits ? Tr("Guardada y puesta por WinMessages en segundo plano.") : NoticeOnly;

    private static T Try<T>(Func<T> read, T other)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return other;
        }
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        changes++;
        Notify("");
        NotifyChoice();
    }

    private void Forget(ActiveQuota item)
    {
        active.Remove(item.Path);
        try
        {
            item.Lift();
        }
        catch (Exception)
        {
            // Ya se está contando el fallo que ha traído hasta aquí.
        }
    }

    private void Remove(IReadOnlyList<string> paths)
    {
        if (saved is not null)
        {
            Save(new(saved.Where(item => !paths.Contains(item.Key)), saved.Comparer), paths.Count == 1 ? Tr("Cuota quitada.") : Tr("Cuotas quitadas."));
            return;
        }

        Report(LiftOwn(paths) > 0 ? NotLifted : paths.Count == 1 ? Tr("Cuota quitada.") : Tr("Cuotas quitadas."));
        Show();
        UpdateWatch();
    }

    private static string NotLifted => Tr("No se ha podido quitar del todo. El límite acaba al cerrar el programa y volver a abrirlo.");

    /// <returns>Cuántas no se han podido quitar.</returns>
    private int LiftOwn(IReadOnlyList<string> paths)
    {
        var problems = 0;
        foreach (var path in paths)
        {
            if (active.Remove(path, out var quota))
            {
                try
                {
                    quota.Lift();
                }
                catch (Exception)
                {
                    problems++;
                }
            }
        }

        return problems;
    }

    private void Apply(ActiveQuota quota) =>
        quota.Update([.. (reading?.Processes ?? []).Where(process => process.Path.Equals(quota.Path, StringComparison.OrdinalIgnoreCase))], meter.GetUse);

    private void Show()
    {
        if (reading is null)
        {
            return;
        }

        var programs = reading.Processes.ToLookup(process => process.Path, StringComparer.OrdinalIgnoreCase);
        var known = Items.ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
        var next = new List<QuotaItem>();
        foreach (var path in programs.Select(program => program.Key).Union(Limited, StringComparer.OrdinalIgnoreCase))
        {
            var item = known.GetValueOrDefault(path) ?? new QuotaItem(path);
            var processes = programs[path].ToList();
            item.Show(
                GetQuota(path) is { } quota ? QuotaReport.Describe(quota) : "",
                processes.Count == 0 ? Tr("cerrado") : !meter.HasUse ? "" : QuotaReport.Percent(processes.Sum(meter.GetUse)),
                processes.Sum(process => process.Memory), processes.Sum(process => process.Commit), processes.Count);
            next.Add(item);
        }

        next = [.. next.OrderByDescending(item => item.IsLimited).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)];

        // Solo se toca lo que cambia de sitio: la fila elegida conserva el foco.
        var kept = next.ToHashSet();
        for (var index = Items.Count - 1; index >= 0; index--)
        {
            if (!kept.Contains(Items[index]))
            {
                Items.RemoveAt(index);
            }
        }

        for (var index = 0; index < next.Count; index++)
        {
            var place = Items.IndexOf(next[index]);
            if (place < 0)
            {
                Items.Insert(index, next[index]);
            }
            else if (place != index)
            {
                Items.Move(place, index);
            }
        }

        if (selected is not null && !kept.Contains(selected))
        {
            Selected = null;
        }

        NotifyChoice();
        Notify(nameof(HasQuotas));
    }

    private void NotifyChoice()
    {
        Notify(nameof(Title));
        Notify(nameof(Detail));
        SetCommand.Refresh();
        RemoveCommand.Refresh();
        RemoveAllCommand.Refresh();
        SaveCommand.Refresh();
    }

    private void Report(string text)
    {
        message = text;
        Notify(nameof(Message));
    }

    private void UpdateWatch()
    {
        var needed = !isClosed && (isVisible || active.Count > 0);
        if (needed && watching is null)
        {
            watching = new CancellationTokenSource();
            _ = WatchAsync(watching.Token);
        }
        else if (!needed && watching is { } current)
        {
            watching = null;
            current.Cancel();
            current.Dispose();
        }
    }

    private async Task WatchAsync(CancellationToken cancellation)
    {
        try
        {
            // Hacen falta dos lecturas para medir: la primera cifra sale enseguida.
            await SampleAsync();
            await Task.Delay(interval / 4, cancellation);
            while (true)
            {
                await SampleAsync();
                await Task.Delay(interval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // Ni se ve ni hay cuotas.
        }
    }
}
