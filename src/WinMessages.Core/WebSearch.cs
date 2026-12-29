using System.Globalization;

namespace WinMessages.Core;

/// <summary>Dirección para buscar en internet un evento sin explicación. Aquí solo se escribe: no se abre ni se consulta.</summary>
public static class WebSearch
{
    /// <summary>Lo que hay que saber antes de fiarse de los resultados.</summary>
    public static string Warning =>
        Tr("Los resultados no están revisados y pueden venir de foros: no apliques una solución sin entenderla.");

    public static string Privacy => Tr("La búsqueda solo lleva el proveedor y el ID, nunca el mensaje.");

    private const string Address = "https://www.google.com/search?hl=";
    private const int MaxProviderLength = 100;

    /// <summary>
    /// <c>null</c> si el evento ya tiene explicación o no tiene ID, como los de CBS y DISM.
    /// No incluye el mensaje ni los datos, que pueden llevar usuarios, equipos o rutas.
    /// </summary>
    public static Uri? For(EventEntry entry) =>
        QueryFor(entry) is { } query ? new Uri($"{Address}{Languages.Current.Code}&q=" + Uri.EscapeDataString(query)) : null;

    /// <summary>Solo páginas web cifradas y sin credenciales: nunca archivos ni otros programas.</summary>
    public static bool IsSafe(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 && address.Host.Length > 0;

    /// <summary>Lo que se busca: solo el proveedor y el ID.</summary>
    internal static string? QueryFor(EventEntry entry)
    {
        var provider = CleanProvider(entry);
        if (entry.EventId is not { } id || provider.Length == 0 || EventExplanations.Find(entry) is not null)
        {
            return null;
        }

        return Tr($"qué significa el evento {id} de \"{provider}\" en Windows");
    }

    // Cualquier programa puede elegir su nombre de proveedor: se limpia y no puede salir de las comillas.
    internal static string CleanProvider(EventEntry entry)
    {
        var provider = LineFormatter.ToSingleLine(entry.Provider).Replace("\"", "", StringComparison.Ordinal).Trim();
        return provider.Length > MaxProviderLength ? provider[..MaxProviderLength] : provider;
    }
}
