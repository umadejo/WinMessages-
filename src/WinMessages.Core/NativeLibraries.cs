using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;

// Las funciones de Windows, solo de su carpeta: si no, una biblioteca falsa con el mismo nombre junto al programa se cargaría antes.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace WinMessages.Core;

/// <summary>
/// Hace que las bibliotecas de Windows se carguen de su carpeta y no de la del programa, donde puede haber una falsa:
/// por ejemplo, si está en Descargas.
/// </summary>
public static class NativeLibraries
{
    private const uint OnlySystem32 = 0x800;

    // Un componente ajeno puede traer bibliotecas propias.
    private static readonly string[] Prefixes = ["System", "Microsoft.Win32", "WindowsBase", "Presentation", "UIAutomation", "WindowsFormsIntegration", "ReachFramework"];

    private static readonly string[] RuntimePrefixes = ["DOTNET_", "COMPlus_", "CORECLR_"];

    // El recolector de memoria, el compilador, el analizador de rendimiento y el canal de diagnóstico, que también lo puede cargar.
    private static readonly string[] Loaders = ["GCName", "GCPath", "AltJit", "AltJitName", "JitName", "ENABLE_PROFILING", "ENABLE_NOTIFICATION_PROFILERS", "DiagnosticPorts"];

    /// <summary>
    /// El atributo de arriba solo vale para el código de WinMessages. Esto cubre lo que cargan .NET, WPF y los componentes de Windows.
    /// Debe ser lo primero que hace el programa.
    /// </summary>
    public static void OnlyFromWindows()
    {
        // Si falla, el programa funciona igual, como antes de esta protección.
        _ = SetDefaultDllDirectories(OnlySystem32);

        // .NET busca primero, con la ruta completa, en la carpeta del programa.
        AppDomain.CurrentDomain.AssemblyLoad += (_, args) => Protect(args.LoadedAssembly);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Protect(assembly);
        }
    }

    /// <summary>
    /// Bibliotecas de esa carpeta que se llaman como una de Windows. Junto al programa no debería haber ninguna. Hace falta mirarlo porque
    /// .NET carga alguna, como bcrypt.dll, antes de que empiece el código del programa.
    /// </summary>
    public static IReadOnlyList<string> FindFakes(string folder) =>
    [
        .. Directory.EnumerateFiles(folder, "*.dll").Select(path => Path.GetFileName(path))
            .Where(name => File.Exists(Path.Combine(Environment.SystemDirectory, name))).Order(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>
    /// Variables que hacen que .NET cargue una biblioteca ajena antes de que empiece el código del programa. Cualquier programa del usuario
    /// puede ponerlas, y .NET no deja desactivarlas dentro del .exe. Las que pone un administrador para todo el equipo no cuentan.
    /// </summary>
    public static IReadOnlyList<string> FindLoaders() => FindLoaders(
        [Environment.GetEnvironmentVariables(), Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User)],
        Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Machine));

    /// <param name="places">Las del programa y las guardadas del usuario, que son las que recibe una copia elevada.</param>
    /// <param name="trusted">Las de todo el equipo.</param>
    public static IReadOnlyList<string> FindLoaders(IEnumerable<IDictionary> places, IDictionary trusted)
    {
        var known = Read(trusted).ToHashSet();
        return
        [
            .. places.SelectMany(Read).Where(item => !known.Contains(item) && item.Value.Trim() is not ("" or "0") && IsLoader(item.Name))
                .Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
        ];

        static IEnumerable<(string Name, string Value)> Read(IDictionary variables) =>
            variables.Keys.Cast<string>().Select(name => (name, $"{variables[name]}"));
    }

    private static bool IsLoader(string name) =>
        RuntimePrefixes.FirstOrDefault(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } found
        && Loaders.Contains(name[found.Length..], StringComparer.OrdinalIgnoreCase);

    private static void Protect(Assembly assembly)
    {
        if (assembly.GetName().Name is { } name && Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            try
            {
                NativeLibrary.SetDllImportResolver(assembly, LoadFromWindows);
            }
            catch (InvalidOperationException)
            {
                // Ya tiene su propia forma de buscarlas.
            }
        }
    }

    // Cero: que .NET siga con su búsqueda. Pasa con las que no son de Windows, como las de WPF.
    private static nint LoadFromWindows(string name, Assembly assembly, DllImportSearchPath? paths)
    {
        var file = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".drv", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll";
        var path = Path.Combine(Environment.SystemDirectory, Path.GetFileName(file));
        return File.Exists(path) && NativeLibrary.TryLoad(path, out var handle) ? handle : 0;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int SetDefaultDllDirectories(uint folders);
}
