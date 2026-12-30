using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Lee lo que Windows Update encontró en su última búsqueda. Es el único archivo que lo usa, y solo consulta:
/// no se conecta, no busca de nuevo, y no descarga ni instala nada.
/// </summary>
public static class UpdateReader
{
    // Sin los que el usuario ha ocultado en Windows Update.
    private const string PendingDrivers = "IsInstalled=0 and IsHidden=0 and Type='Driver'";
    private const string PendingSystem = "IsInstalled=0 and IsHidden=0 and Type='Software'";

    // Las que Windows sigue teniendo en su lista. El historial no dice cuáles eran obligatorias.
    private const string InstalledSystem = "IsInstalled=1 and Type='Software'";
    private const int MaxHistory = 1000;
    private const int Removal = 2;

    public static (List<OfferedDriver> Offers, DateTime? LastSearch) Read()
    {
        var offers = new List<OfferedDriver>();
        foreach (var update in CreateSearcher().Search(PendingDrivers).Updates)
        {
            // Una misma actualización puede servir para varios dispositivos.
            var ids = new List<string>();
            foreach (var entry in update.WindowsDriverUpdateEntries)
            {
                ids.Add((string)entry.DriverHardwareID ?? "");
            }

            offers.Add(new((string)update.Title ?? "", update.DriverVerDate as DateTime?, ids));
        }

        return (offers, ReadLastSearch());
    }

    /// <summary>Actualizaciones del sistema que faltan y si hay que reiniciar, aprobado por el usuario.</summary>
    public static (List<PendingUpdate> Pending, DateTime? LastSearch, bool? NeedsRestart) ReadSystem()
    {
        var pending = new List<PendingUpdate>();
        foreach (var update in CreateSearcher().Search(PendingSystem).Updates)
        {
            var articles = new List<string>();
            foreach (var article in update.KBArticleIDs)
            {
                articles.Add((string)article ?? "");
            }

            var categories = new List<string>();
            foreach (var category in update.Categories)
            {
                categories.Add((string)category.CategoryID ?? "");
            }

            pending.Add(new(
                (string)update.Title ?? "", (string)update.Description ?? "", articles, categories, (string)update.MsrcSeverity ?? "",
                (bool)update.IsBeta, (bool)update.BrowseOnly, (bool)update.IsDownloaded, (int)update.InstallationBehavior.RebootBehavior)
            {
                IsMandatory = (bool)update.IsMandatory,
            });
        }

        return (pending, ReadLastSearch(), ReadRestart());
    }

    /// <summary>Lo que Windows Update ha instalado o no ha podido instalar, aprobado por el usuario.</summary>
    /// <param name="needs">Lo que da <see cref="ReadNeeds"/>.</param>
    public static List<InstalledUpdate> ReadHistory(Task<IReadOnlyDictionary<string, UpdateNeed>> needs)
    {
        var searcher = CreateSearcher();
        var items = new List<InstalledUpdate>();
        var count = Math.Min((int)searcher.GetTotalHistoryCount(), MaxHistory);
        if (count == 0)
        {
            return items;
        }

        foreach (var entry in searcher.QueryHistory(0, count))
        {
            items.Add(new(
                DateTime.SpecifyKind((DateTime)entry.Date, DateTimeKind.Utc).ToLocalTime(), (string)entry.Title ?? "",
                (int)entry.ResultCode, (int)entry.HResult, (string)entry.ServiceID ?? "", (int)entry.Operation == Removal)
            {
                Need = needs.GetAwaiter().GetResult().GetValueOrDefault((string)entry.UpdateIdentity.UpdateID ?? ""),
            });
        }

        return items;
    }

    /// <summary>Si era obligatoria cada una de las instaladas que Windows aún tiene en su lista, por su identificador.</summary>
    public static Dictionary<string, UpdateNeed> ReadNeeds()
    {
        var needs = new Dictionary<string, UpdateNeed>(StringComparer.OrdinalIgnoreCase);
        foreach (var update in CreateSearcher().Search(InstalledSystem).Updates)
        {
            needs[(string)update.Identity.UpdateID ?? ""] = UpdateReport.NeedOf((bool)update.IsMandatory, (bool)update.BrowseOnly);
        }

        return needs;
    }

    // Sin conexión: solo lo que Windows ya sabe.
    private static dynamic CreateSearcher()
    {
        dynamic searcher = Create("Microsoft.Update.Searcher");
        searcher.Online = false;
        return searcher;
    }

    private static bool? ReadRestart()
    {
        try
        {
            dynamic system = Create("Microsoft.Update.SystemInfo");
            return (bool)system.RebootRequired;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static DateTime? ReadLastSearch()
    {
        try
        {
            // Windows la da en UTC, sin decirlo.
            dynamic automatic = Create("Microsoft.Update.AutoUpdate");
            return automatic.Results.LastSearchSuccessDate is DateTime time ? DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static object Create(string name) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(name, throwOnError: true)!)!;
}
