using System.IO;
using System.IO.Enumeration;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Busca los volcados de memoria del equipo y lee sus datos técnicos.</summary>
public interface IDumpReader
{
    DumpSnapshot Read();

    /// <summary>Lee un volcado que ha elegido el usuario.</summary>
    DumpFile Open(string path);
}

/// <summary>Solo lee, y solo ficheros de volcado. Nunca los cambia, copia ni borra.</summary>
public sealed class DumpReader : IDumpReader
{
    // Los más recientes: una carpeta con miles de volcados no debe parar el programa.
    private const int MaxFiles = 300;
    private static readonly string[] Extensions = [".dmp", ".mdmp", ".hdmp"];

    private readonly Lazy<IReadOnlyList<string>> places;

    // Se averiguan al leer: preguntar a WMI retrasaría la ventana al abrirse.
    public DumpReader() => places = new(FindPlaces);

    /// <param name="places">Carpetas, que se revisan con sus subcarpetas, o ficheros sueltos.</param>
    public DumpReader(IReadOnlyList<string> places) => this.places = new(places);

    public DumpSnapshot Read()
    {
        var blocked = new List<string>();
        var found = places.Value.SelectMany(place => Find(place, blocked)).DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(item => item.Modified).Take(MaxFiles);
        return new(DateTime.Now, [.. found.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(item => ReadFile(item.Path, item.Modified, item.Size))], blocked);
    }

    public DumpFile Open(string path) => ReadFile(Path.GetFullPath(path), File.GetLastWriteTime(path), -1);

    private static DumpFile ReadFile(string path, DateTime modified, long size)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            size = stream.Length;
            return new(path, modified, size, DumpParser.Parse(stream));
        }
        catch (UnauthorizedAccessException)
        {
            return new(path, modified, size, null, Tr("Sin permiso para leerlo."), IsDenied: true);
        }
        catch (InvalidDataException error)
        {
            return new(path, modified, size, null, error.Message);
        }
        catch (Exception error)
        {
            return new(path, modified, size, null, Tr($"No se puede leer ({error.GetType().Name}): {error.Message}"));
        }
    }

    private static List<(string Path, DateTime Modified, long Size)> Find(string place, List<string> blocked)
    {
        try
        {
            // Sin seguir enlaces: podrían llevar a otra carpeta.
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 4 };
            var isFile = Extensions.Contains(Path.GetExtension(place), StringComparer.OrdinalIgnoreCase);
            var folder = isFile ? Path.GetDirectoryName(place)! : place;
            if (!Directory.Exists(folder))
            {
                return [];
            }

            options.RecurseSubdirectories = !isFile;
            var isBlocked = false;
            using var finder = new Finder(folder, options, isFile ? Path.GetFileName(place) : null, () => isBlocked = true);
            var files = new List<(string, DateTime, long)>();
            while (finder.MoveNext())
            {
                files.Add(finder.Current);
            }

            if (isBlocked)
            {
                blocked.Add(place);
            }

            return files;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            blocked.Add(place);
            return [];
        }
    }

    // Donde los guarda Windows. Las dos primeras se pueden cambiar en la configuración del sistema.
    private static List<string> FindPlaces()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        List<string> places =
        [
            Path.Combine(windows, "Minidump"),
            Path.Combine(windows, "MEMORY.DMP"),
            Path.Combine(windows, "LiveKernelReports"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"),
            Path.Combine(windows, "System32", "config", "systemprofile", "AppData", "Local", "CrashDumps"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER"),
        ];
        try
        {
            foreach (var (folder, file) in WmiReader.Query(
                @"root\cimv2",
                "SELECT ExpandedMiniDumpDirectory, ExpandedDebugFilePath FROM Win32_OSRecoveryConfiguration",
                item => (item("ExpandedMiniDumpDirectory") as string ?? "", item("ExpandedDebugFilePath") as string ?? "")))
            {
                places.AddRange(new[] { folder, file }.Where(Path.IsPathFullyQualified).Except(places, StringComparer.OrdinalIgnoreCase).ToList());
            }
        }
        catch (Exception)
        {
            // Quedan las habituales.
        }

        return places;
    }

    private sealed class Finder(string folder, EnumerationOptions options, string? only, Action deny)
        : FileSystemEnumerator<(string Path, DateTime Modified, long Size)>(folder, options)
    {
        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry)
        {
            if (entry.IsDirectory)
            {
                return false;
            }

            var name = entry.FileName.ToString();
            return only is null ? Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) : name.Equals(only, StringComparison.OrdinalIgnoreCase);
        }

        protected override (string Path, DateTime Modified, long Size) TransformEntry(ref FileSystemEntry entry) =>
            (entry.ToFullPath(), entry.LastWriteTimeUtc.LocalDateTime, entry.Length);

        // 5 es "acceso denegado": se anota y se sigue con las demás carpetas.
        protected override bool ContinueOnError(int error)
        {
            if (error == 5)
            {
                deny();
            }

            return true;
        }
    }
}
