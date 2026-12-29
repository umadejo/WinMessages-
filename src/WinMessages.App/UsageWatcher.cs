using WinMessages.Core;

namespace WinMessages.App;

public interface IUsageNotifier
{
    /// <param name="mute">Se llama si el usuario pide no recibir más hoy, desde cualquier hilo.</param>
    void Show(string path, TimeSpan used, Action mute);

    /// <summary>Quita el aviso que esté a la vista.</summary>
    void Close();
}

/// <summary>Cuenta el tiempo de los programas con aviso, lo guarda una vez por minuto y avisa. La usan la ventana o la copia en segundo plano, nunca las dos a la vez.</summary>
public sealed class UsageWatcher(IQuotaStore store, IForegroundReader foreground, IUsageNotifier notifier, Func<DateTime>? now = null, Func<TimeSpan>? clock = null)
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);

    private readonly Func<DateTime> now = now ?? (() => DateTime.Now);
    private readonly Func<TimeSpan> clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));

    // El aviso puede contestar desde su propio hilo.
    private readonly Lock gate = new();
    private UsageCounter? counter;
    private TimeSpan savedAt;
    private string saved = "";

    public UsageDay? Current
    {
        get
        {
            lock (gate)
            {
                return counter?.Current;
            }
        }
    }

    public void Step(QuotaReading reading, IReadOnlyDictionary<string, Quota> quotas)
    {
        var id = quotas.Values.Any(quota => quota.Minutes is not null) ? foreground.Read() : null;
        var front = id is null ? null : reading.Processes.FirstOrDefault(process => process.Id == id)?.Path;
        string? due;
        ProgramTime? time = null;
        lock (gate)
        {
            var today = DateOnly.FromDateTime(now());
            counter ??= new(store.LoadUsage() ?? UsageDay.Create(today));
            var before = counter.Current;
            due = counter.Add(today, clock(), front, quotas);
            var after = counter.Current;
            if (due is not null)
            {
                time = after.Programs[due];
            }

            if (due is not null || clock() - savedAt >= SaveEvery || after.Day != before.Day || before.Programs.Keys.Except(after.Programs.Keys).Any())
            {
                Save();
            }
        }

        if (due is not null)
        {
            notifier.Show(due, time!.Used, () => Mute(due));
        }
    }

    /// <summary>Guarda lo que falte y deja de avisar.</summary>
    public void Close()
    {
        notifier.Close();
        lock (gate)
        {
            Save();
        }
    }

    private void Mute(string path)
    {
        lock (gate)
        {
            counter?.Mute(path);
            Save();
        }
    }

    private void Save()
    {
        if (counter is null)
        {
            return;
        }

        savedAt = clock();
        var day = counter.Current;
        var text = string.Join('\n', day.Format());

        // Sin ningún programa y sin nada escrito antes, no se crea el archivo.
        if (text == saved || (day.Programs.Count == 0 && saved.Length == 0 && store.LoadUsage() is not { Programs.Count: > 0 }))
        {
            return;
        }

        try
        {
            store.SaveUsage(day);
            saved = text;
        }
        catch (Exception)
        {
            // Se sigue contando, y se vuelve a intentar al minuto siguiente.
        }
    }
}
