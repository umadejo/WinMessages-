using System.Globalization;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Pone las cuotas guardadas cada vez que se abren sus programas, hasta que se le pide que pare. Lo abre la tarea programada, sin ventana.
/// </summary>
public sealed class QuotaKeeper(IQuotaReader reader, IQuotaJobs jobs, IQuotaStore store, int cores, UsageWatcher? usage = null)
{
    /// <summary>Primer argumento de la copia que abre la tarea.</summary>
    public const string Switch = "--quotas";

    public static readonly BackgroundCopy Copy = new("Cuotas");

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, ActiveQuota> active = new(StringComparer.OrdinalIgnoreCase);
    private readonly QuotaMeter meter = new(cores);
    private Dictionary<string, Quota> quotas = new(StringComparer.OrdinalIgnoreCase);

    // Los que dejó limitados una copia que no pudo quitar los topes. Otro encima se multiplicaría con el suyo.
    private HashSet<(int Id, long Start)>? leftovers;
    private string written = "";

    public static int Run()
    {
        // Para el aviso, que es lo único que se ve.
        Languages.Use(Languages.Choose(CultureInfo.CurrentUICulture));
        var store = new QuotaStore();
        return Copy.Run(stop => new QuotaKeeper(new QuotaJobs(), new QuotaJobs(), store, Environment.ProcessorCount, new(store, new ForegroundReader(), new UsageNotifier())).Run(stop));
    }

    public void Run(WaitHandle stop)
    {
        do
        {
            Try(Step);
        }
        while (!stop.WaitOne(Interval));

        Finish();
    }

    /// <summary>Revisa la lista y los programas abiertos.</summary>
    public void Step()
    {
        // Si ahora no se puede leer, siguen las de antes.
        Try(() => quotas = store.Load());
        leftovers ??= [.. store.LoadState().Limited];
        foreach (var path in active.Keys.Where(path => !quotas.ContainsKey(path)).ToList())
        {
            active.Remove(path, out var gone);
            Try(gone!.Lift);
        }

        QuotaReading? reading = quotas.Count == 0 ? null : reader.Read();
        Try(() => usage?.Step(reading ?? new(0, []), quotas));
        if (reading is null)
        {
            Write(leftovers, new Dictionary<(string, QuotaNotice), int>());
            return;
        }

        meter.Add(reading);
        var programs = reading.Processes.ToLookup(process => process.Path, StringComparer.OrdinalIgnoreCase);
        leftovers.IntersectWith(reading.Processes.Select(process => process.Key));

        var limited = new HashSet<(int, long)>(leftovers);
        var notices = new Dictionary<(string, QuotaNotice), int>();
        foreach (var (path, quota) in quotas)
        {
            var old = programs[path].Count(process => leftovers.Contains(process.Key));
            var processes = programs[path].Where(process => !leftovers.Contains(process.Key)).ToList();
            var item = active.GetValueOrDefault(path) ?? new ActiveQuota(path, jobs);

            item.Set(quota);
            active[path] = item;
            Try(() => item.Update(processes, meter.GetUse));

            limited.UnionWith(item.Limited);
            foreach (var (notice, count) in ((QuotaNotice, int)[])[(QuotaNotice.Refused, item.Missing), (QuotaNotice.MemoryWaits, item.MemoryWaits ? processes.Count : 0), (QuotaNotice.Leftover, old)])
            {
                if (count > 0)
                {
                    notices[(path, notice)] = count;
                }
            }
        }

        Write(limited, notices);
    }

    /// <summary>Quita todos los topes.</summary>
    public void Finish()
    {
        var kept = new HashSet<(int, long)>(leftovers ?? []);
        foreach (var item in active.Values)
        {
            var limited = item.Limited.ToList();
            try
            {
                item.Lift();
            }
            catch (Exception)
            {
                // Para que la siguiente copia no ponga otro tope encima.
                kept.UnionWith(limited);
            }
        }

        Try(() => usage?.Close());
        active.Keys.ToList().ForEach(path => active.Remove(path));
        Try(() => Write(kept, new Dictionary<(string, QuotaNotice), int>()));
    }

    // Solo cuando cambia algo: se revisa cada 2 segundos.
    private void Write(HashSet<(int, long)> limited, Dictionary<(string, QuotaNotice), int> notices)
    {
        var state = new QuotaState(limited, notices);
        var text = string.Join('\n', state.Format());
        if (text != written)
        {
            store.SaveState(state);
            written = text;
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Nadie lo ve. Se vuelve a intentar en la siguiente revisión.
        }
    }
}
