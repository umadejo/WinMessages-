using System.IO;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Fichero de un día.</summary>
/// <param name="Path">Ruta completa.</param>
/// <param name="Size">Lo que ocupa, comprimido.</param>
/// <param name="IsLocal">Está en la carpeta de WinMessages, y no solo en la elegida.</param>
public sealed record JournalFile(DateTime Day, string Path, long Size, bool IsLocal);

/// <summary>Registros detallados guardados.</summary>
public interface IJournalStore
{
    /// <summary>La carpeta de este equipo donde se escribe siempre primero.</summary>
    string Folder { get; }

    JournalSettings LoadSettings();

    void SaveSettings(JournalSettings settings);

    JournalCopyState? LoadCopyState();

    /// <summary>Días guardados, del más reciente al más antiguo.</summary>
    IReadOnlyList<JournalFile> FindLocal();

    /// <summary>Los de la carpeta elegida, que puede estar en otro equipo y no contestar.</summary>
    IReadOnlyList<JournalFile> FindCopies(string folder);

    /// <summary>Lee un día. Si es el de hoy, también lo que todavía no se ha comprimido.</summary>
    JournalDay Load(string path, CancellationToken cancellation);

    /// <summary>Escribe un fichero de prueba, comprueba que se lee igual y lo borra.</summary>
    /// <returns>Bytes por segundo al escribir y al leer.</returns>
    (double Write, double Read) TryFolder(string folder);

    /// <summary>Borra los registros de la carpeta de WinMessages. Los de la carpeta elegida no se tocan.</summary>
    void Clear();
}

/// <summary>
/// Único archivo que guarda los registros detallados y sus ajustes, aprobado por el usuario, y solo si activa el registro. Escribe en una
/// carpeta propia y en la que elija el usuario, y de ellas solo borra sus ficheros, por su nombre exacto y su marca. Nunca como administrador.
/// </summary>
public sealed class JournalStore(string? folder = null, string? computer = null) : IJournalStore
{
    private const string SettingsFile = "ajustes.txt";
    private const string CopyFile = "ultima-copia.txt";
    private const string Temporary = ".tmp";
    private const int TestSize = 4 << 20;

    // Con esto basta para reconocer un fichero y para saber si dos son el mismo.
    private const int StartSize = 512;

    private readonly string computer = computer ?? Environment.MachineName;

    // La copia va en otro hilo, y no debe quitar un día mientras se le añade el último trozo.
    private readonly Lock changing = new();

    public string Folder { get; } = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Registros");

    public JournalSettings LoadSettings() => JournalSettings.Parse(ReadLines(SettingsFile));

    public void SaveSettings(JournalSettings settings) => WriteLines(SettingsFile, settings.Format());

    public JournalCopyState? LoadCopyState() => JournalCopyState.Parse([.. ReadLines(CopyFile)]);

    public void SaveCopyState(JournalCopyState state) => WriteLines(CopyFile, state.Format());

    public IReadOnlyList<JournalFile> FindLocal()
    {
        // El de hoy puede estar todavía sin comprimir, y entonces es el único fichero.
        var files = Find(Folder, JournalFormat.Extension);
        var open = Find(Folder, JournalFormat.OpenExtension).Where(item => files.All(file => file.Day != item.Day));
        return [.. files.Concat(open).OrderByDescending(file => file.Day)];
    }

    public IReadOnlyList<JournalFile> FindCopies(string folder) =>
        [.. Find(Path.Combine(folder, computer), JournalFormat.Extension).Select(file => file with { IsLocal = false }).OrderByDescending(file => file.Day)];

    public JournalDay Load(string path, CancellationToken cancellation)
    {
        var isOpen = path.EndsWith(JournalFormat.OpenExtension, StringComparison.OrdinalIgnoreCase);
        var closed = isOpen ? path + ".gz" : path;

        // El abierto, primero: si se comprime entre una lectura y la otra, ya está en el segundo, y lo repetido no cuenta.
        var last = isOpen || path.EndsWith(JournalFormat.Extension, StringComparison.OrdinalIgnoreCase) ? ReadIfExists(isOpen ? path : path[..^3]) : null;
        List<byte[]> files = !isOpen || last is null || File.Exists(closed) ? [ReadFile(closed)] : [];
        return JournalFormat.Read(last is null ? files : [.. files, last], cancellation);
    }

    /// <summary>Añade líneas al trozo de ese día.</summary>
    public void Append(DateTime day, string text)
    {
        ThrowIfElevated();
        Directory.CreateDirectory(Folder);
        AppendWhole(Path.Combine(Folder, JournalFormat.OpenFileName(day)), Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Comprime los trozos abiertos y los añade al fichero de su día.</summary>
    public void Close()
    {
        ThrowIfElevated();
        foreach (var open in Find(Folder, JournalFormat.OpenExtension))
        {
            var data = JournalFormat.Compress(ReadFile(open.Path));
            using var _ = changing.EnterScope();
            AppendWhole(open.Path + ".gz", data);

            // Si se corta justo aquí, el trozo se repite: al leer, lo repetido no cuenta.
            File.Delete(open.Path);
        }
    }

    /// <summary>
    /// Copia lo que falte a la subcarpeta de este equipo. Los días terminados se quitan de aquí cuando la copia se ha leído y es igual.
    /// </summary>
    /// <param name="today">En hora local.</param>
    public void Copy(string folder, DateTime today)
    {
        ThrowIfElevated();
        var target = Path.Combine(JournalFolder.Resolve(folder), computer);
        Directory.CreateDirectory(target);
        var problem = "";
        foreach (var file in Find(Folder, JournalFormat.Extension))
        {
            var data = ReadFile(file.Path);
            var copy = Path.Combine(target, Path.GetFileName(file.Path));
            var old = File.Exists(copy) ? new FileInfo(copy).Length : 0;
            if (old > 0 && (old > data.Length || !ReadStart(copy).AsSpan().SequenceEqual(data.AsSpan(0, (int)Math.Min(StartSize, old)))))
            {
                // Ese día se deja como está, pero los demás se copian.
                problem = Tr($"En la carpeta elegida ya hay otro registro distinto del {file.Day:dd/MM/yyyy}. No se toca: el de este equipo se queda aquí.");
                continue;
            }

            if (old != data.Length)
            {
                // Con otro nombre hasta terminar: si se corta, la copia anterior sigue entera.
                File.WriteAllBytes(copy + Temporary, data);
                File.Move(copy + Temporary, copy, overwrite: true);
            }

            if (file.Day < today.Date && ReadFile(copy).AsSpan().SequenceEqual(data))
            {
                using var _ = changing.EnterScope();
                if (!File.Exists(file.Path[..^3]) && new FileInfo(file.Path) is { Exists: true } current && current.Length == data.Length)
                {
                    File.Delete(file.Path);
                }
            }
        }

        RemoveOld(target, today);
        if (problem.Length > 0)
        {
            throw new IOException(problem);
        }
    }

    /// <summary>Quita los que pasan de los días que se guardan.</summary>
    public void RemoveOld(DateTime today) => RemoveOld(Folder, today);

    public (double Write, double Read) TryFolder(string folder)
    {
        ThrowIfElevated();
        var path = Path.Combine(folder, $"prueba-WinMessages-{Guid.NewGuid():N}.tmp");
        var data = new byte[TestSize];
        Random.Shared.NextBytes(data);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            File.WriteAllBytes(path, data);
            var write = watch.Elapsed.TotalSeconds;
            watch.Restart();
            if (!ReadFile(path).AsSpan().SequenceEqual(data))
            {
                throw new IOException(Tr("Lo que se ha leído no es lo que se escribió."));
            }

            return (data.Length / Math.Max(0.001, write), data.Length / Math.Max(0.001, watch.Elapsed.TotalSeconds));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void Clear()
    {
        ThrowIfElevated();
        foreach (var file in Find(Folder, JournalFormat.Extension).Concat(Find(Folder, JournalFormat.OpenExtension)))
        {
            File.Delete(file.Path);
        }
    }

    /// <summary>Añade todo o nada: si el disco se llena a medias, lo escrito se quita, porque se volverá a intentar entero.</summary>
    public static void AppendWhole(Stream stream, byte[] data)
    {
        var length = stream.Length;
        stream.Position = length;
        try
        {
            stream.Write(data);
        }
        catch (IOException)
        {
            stream.SetLength(length);
            throw;
        }
    }

    private static void AppendWhole(string path, byte[] data)
    {
        // Sin memoria intermedia: el error tiene que salir al escribir, y no al cerrar.
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 0);
        AppendWhole(stream, data);
    }

    private static void RemoveOld(string place, DateTime today)
    {
        ThrowIfElevated();
        foreach (var file in Find(place, JournalFormat.Extension).Where(file => file.Day < today.Date.AddDays(-JournalFormat.Days) && JournalFormat.IsOurs(ReadStart(file.Path))))
        {
            File.Delete(file.Path);
        }
    }

    private static List<JournalFile> Find(string place, string extension) => !Directory.Exists(place) ? [] :
    [
        // El tamaño viene con la lista: preguntarlo después fallaría si el fichero se acaba de comprimir.
        .. from file in new DirectoryInfo(place).EnumerateFiles()
           let day = JournalFormat.ReadDay(file.Name, extension)
           where day is not null
           select new JournalFile(day.Value, file.FullName, file.Length, true),
    ];

    private static byte[] ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > JournalFormat.MaxSize)
        {
            throw new InvalidDataException(Tr("El fichero es demasiado grande para ser un registro de WinMessages."));
        }

        var data = new byte[stream.Length];
        var length = stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        return length == data.Length ? data : data[..length];
    }

    private static byte[]? ReadIfExists(string path)
    {
        try
        {
            return File.Exists(path) ? ReadFile(path) : null;
        }
        catch (FileNotFoundException)
        {
            // Se acaba de comprimir.
            return null;
        }
    }

    private static byte[] ReadStart(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var data = new byte[StartSize];
        return data[..stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false)];
    }

    // La ventana y el registro usan los mismos ficheros, y Windows no deja sustituir uno que se está leyendo: se espera un momento.
    private static T Retry<T>(Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception error) when (attempt < 50 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(10);
            }
        }
    }

    private string[] ReadLines(string name) => Retry<string[]>(() =>
    {
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path) || new FileInfo(path).Length > 100_000)
        {
            return [];
        }

        var lines = new List<string>();
        using var text = new StringReader(Encoding.UTF8.GetString(ReadFile(path)));
        while (text.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return [.. lines];
    });

    private void WriteLines(string name, IReadOnlyList<string> lines)
    {
        ThrowIfElevated();
        Directory.CreateDirectory(Folder);

        // Con otro nombre hasta terminar, para que nadie lo lea a medias.
        var path = Path.Combine(Folder, name);
        File.WriteAllLines(path + Temporary, lines);
        Retry(() =>
        {
            File.Move(path + Temporary, path, overwrite: true);
            return true;
        });
    }

    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se guardan ni se borran registros."));
        }
    }
}
