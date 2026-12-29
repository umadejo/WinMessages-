using System.Management;

namespace WinMessages.App;

/// <summary>Consultas de lectura a WMI. Es el único archivo que lo usa.</summary>
public static class WmiReader
{
    // Por si el servicio no contesta.
    private static readonly EnumerationOptions Limits = new() { Timeout = TimeSpan.FromSeconds(10), ReturnImmediately = true };

    /// <param name="read">Recibe cada resultado como una función que da el valor de una columna.</param>
    public static List<T> Query<T>(string scope, string query, Func<Func<string, object?>, T> read)
    {
        using var searcher = new ManagementObjectSearcher(scope, query, Limits);
        using var results = searcher.Get();
        var items = new List<T>();
        foreach (var result in results)
        {
            using (result)
            {
                items.Add(read(name => result[name]));
            }
        }

        return items;
    }
}
