using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Pregunta a Windows qué actualizaciones del sistema faltan y cuáles se han instalado.</summary>
public interface ISystemUpdateReader
{
    UpdateSnapshot Read();
}

public sealed class SystemUpdateReader : ISystemUpdateReader
{
    public UpdateSnapshot Read()
    {
        var time = DateTime.Now;
        var windows = Task.Run(ReadWindows);
        var history = Task.Run(ReadHistory);
        var (pending, lastSearch, needsRestart) = UpdateReader.ReadSystem();
        var (items, problem) = history.GetAwaiter().GetResult();
        return new(time, windows.GetAwaiter().GetResult(), pending, items, lastSearch, needsRestart, problem);
    }

    private static (IReadOnlyList<InstalledUpdate> Items, string Problem) ReadHistory()
    {
        try
        {
            // A la vez que lo demás: las dos preguntas tardan un par de segundos.
            var needs = Task.Run(ReadNeeds);
            return (UpdateReader.ReadHistory(needs), "");
        }
        catch (Exception error)
        {
            // Lo pendiente se puede ver igual.
            return ([], Tr($"No se puede leer el historial ({error.GetType().Name}): {LineFormatter.ToSingleLine(error.Message)}"));
        }
    }

    private static IReadOnlyDictionary<string, UpdateNeed> ReadNeeds()
    {
        try
        {
            return UpdateReader.ReadNeeds();
        }
        catch (Exception)
        {
            // El historial se ve igual, sin ese dato.
            return new Dictionary<string, UpdateNeed>();
        }
    }

    private static string ReadWindows()
    {
        try
        {
            return WmiReader.Query(@"root\cimv2", "SELECT Caption, Version FROM Win32_OperatingSystem", item => Tr($"{item("Caption")} · versión {item("Version")}")).FirstOrDefault() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }
}
