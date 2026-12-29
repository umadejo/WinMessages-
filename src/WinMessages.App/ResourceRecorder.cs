using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Anota el consumo y las temperaturas, y termina. Lo abre la tarea programada, sin ventana.</summary>
public static class ResourceRecorder
{
    /// <summary>Primer argumento de la copia que abre la tarea.</summary>
    public const string Switch = "--record";

    /// <summary>De los que más CPU usan y de los que más memoria.</summary>
    public const int Top = 15;

    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(2);

    /// <summary>Devuelve 0 si ha guardado las dos cosas.</summary>
    public static int Run()
    {
        var store = new HistoryStore();

        // Por separado: si una falla, la otra se anota igual.
        var isRecorded = Try(() => Record(new ResourceReader(), store, FirstWait));
        return Try(() => RecordTemperatures(new TemperatureReader(), store)) && isRecorded ? 0 : 1;
    }

    /// <remarks>Sin ninguna temperatura no hay nada que anotar.</remarks>
    public static void RecordTemperatures(ITemperatureReader reader, HistoryStore store)
    {
        if (reader.Read() is { Items.Count: > 0 } sample)
        {
            store.Add(sample);
        }
    }

    public static void Record(IResourceReader reader, HistoryStore store, TimeSpan firstWait)
    {
        var next = reader.Read();
        var previous = store.LoadState();
        if (previous is null || !ResourceSample.CanCompare(previous, next))
        {
            // La primera, o tras apagar o suspender el equipo: se mide un momento.
            previous = next;
            Thread.Sleep(firstWait);
            next = reader.Read();
        }

        store.Add(ResourceSample.Create(previous, next, Top));
        store.SaveState(next);
    }

    private static bool Try(Action record)
    {
        try
        {
            record();
            return true;
        }
        catch (Exception)
        {
            // Nadie lo ve: se pierde una muestra y la siguiente lo vuelve a intentar.
            return false;
        }
    }
}
