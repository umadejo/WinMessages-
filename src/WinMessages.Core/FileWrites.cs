using System.Buffers.Binary;
using System.Globalization;

namespace WinMessages.Core;

/// <param name="Path">Vacía si Windows no ha dicho el nombre.</param>
public readonly record struct FileBytes(int Id, string Path, long Written);

/// <summary>
/// Suma lo que cada proceso pide escribir en cada archivo, con los avisos de Windows. Del aviso solo se usan el proceso, el archivo y el tamaño:
/// el contenido no llega. Se puede usar desde varios hilos.
/// </summary>
public sealed class FileWriteTally
{
    /// <summary>Avisos de «Microsoft-Windows-Kernel-File»: se conoce un archivo, se deja de conocer y se escribe en uno.</summary>
    public const int NameCreate = 10;
    public const int NameDelete = 11;
    public const int Write = 16;

    /// <summary>Más archivos por segundo van juntos y sin nombre.</summary>
    public const int MaxFiles = 2000;

    private const int MaxNames = 1_000_000;

    // Lo que Windows pasa después de la memoria al disco: ya se ha contado cuando el programa lo pidió.
    private const uint Paging = 0x42;

    private readonly Lock gate = new();
    private readonly Dictionary<ulong, string> names = [];
    private Dictionary<(int, string), long> totals = [];
    private Dictionary<(int Id, ulong File), long> waiting = [];
    private bool knowsNames;

    /// <param name="pointerSize">Lo que ocupa una dirección en el aviso: 8 bytes, o 4 en un Windows de 32 bits.</param>
    public void Add(int eventId, int version, int process, ReadOnlySpan<byte> data, int pointerSize)
    {
        if (eventId is NameCreate or NameDelete)
        {
            if (data.Length > pointerSize)
            {
                var name = System.Text.Encoding.Unicode.GetString(data[pointerSize..][..((data.Length - pointerSize) & ~1)]).TrimEnd('\0');
                Rename(ReadPointer(data, pointerSize), name, isKnown: eventId == NameCreate);
            }

            return;
        }

        // Las dos formas que documenta Windows. Entre las direcciones, la primera lleva el hilo; la segunda lo lleva detrás.
        var fileAt = 8 + ((version == 0 ? 3 : 2) * pointerSize);
        var sizeAt = fileAt + pointerSize + (version == 0 ? 0 : 4);
        if (eventId != Write || version > 1 || process < 0 || data.Length < sizeAt + 8)
        {
            return;
        }

        var size = BinaryPrimitives.ReadUInt32LittleEndian(data[sizeAt..]);
        if (size == 0 || (BinaryPrimitives.ReadUInt32LittleEndian(data[(sizeAt + 4)..]) & Paging) != 0)
        {
            return;
        }

        var file = ReadPointer(data[fileAt..], pointerSize);
        lock (gate)
        {
            if (names.TryGetValue(file, out var name) || knowsNames)
            {
                Count(process, name ?? "", size);
            }
            else
            {
                waiting[(process, file)] = waiting.GetValueOrDefault((process, file)) + size;
            }
        }
    }

    /// <summary>Los archivos que ya estaban abiertos al empezar. Hasta que se saben, lo escrito en ellos espera.</summary>
    public void AddOpenFiles(IReadOnlyDictionary<ulong, string> open)
    {
        lock (gate)
        {
            foreach (var (file, name) in open)
            {
                // Lo que se ha visto después es más reciente.
                names.TryAdd(file, name);
            }

            foreach (var ((process, file), size) in waiting)
            {
                Count(process, names.GetValueOrDefault(file, ""), size);
            }

            (waiting, knowsNames) = ([], true);
        }
    }

    /// <summary>Lo contado desde la vez anterior.</summary>
    public IReadOnlyList<FileBytes> Take()
    {
        Dictionary<(int Id, string Path), long> taken;
        lock (gate)
        {
            (taken, totals) = (totals, []);
        }

        var files = taken.OrderByDescending(item => item.Value).Select(item => new FileBytes(item.Key.Id, item.Key.Path, item.Value)).ToList();
        return files.Count <= MaxFiles ? files
            : [.. files.Take(MaxFiles), .. files.Skip(MaxFiles).GroupBy(item => item.Id).Select(group => new FileBytes(group.Key, "", group.Sum(item => item.Written)))];
    }

    private static ulong ReadPointer(ReadOnlySpan<byte> data, int size) =>
        size == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);

    private void Rename(ulong file, string name, bool isKnown)
    {
        lock (gate)
        {
            if (!isKnown)
            {
                // Windows reutiliza el identificador para otro archivo: lo que esperaba era de este.
                foreach (var key in waiting.Keys.Where(key => key.File == file).ToList())
                {
                    Count(key.Id, name, waiting[key]);
                    waiting.Remove(key);
                }

                names.Remove(file);
            }
            else if (names.Count < MaxNames)
            {
                names[file] = name;
            }
        }
    }

    private void Count(int process, string name, long size) => totals[(process, name)] = totals.GetValueOrDefault((process, name)) + size;
}

/// <summary>Lo que la copia auxiliar cuenta a la ventana cada segundo: una línea por archivo y otra que lo cierra.</summary>
public sealed record FileWriteFrame(int Milliseconds, IReadOnlyList<FileBytes> Files)
{
    private const int MaxLines = FileWriteTally.MaxFiles * 5;
    private const int MaxMilliseconds = 60_000;
    private const int MaxPath = 1000;

    public IEnumerable<string> ToLines() =>
    [
        .. Files.Select(file => string.Create(CultureInfo.InvariantCulture, $"{file.Id}\t{file.Written}\t{Clean(file.Path)}")),
        Milliseconds.ToString(CultureInfo.InvariantCulture),
    ];

    /// <param name="files">Lo leído desde el envío anterior. Se vacía al terminar cada uno.</param>
    /// <returns>El envío, cuando llega su última línea. Lo que no tiene la forma exacta se ignora.</returns>
    public static FileWriteFrame? Add(string line, List<FileBytes> files)
    {
        var parts = line.Split('\t');
        if (parts is [var time])
        {
            if (!int.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) || milliseconds is 0 or > MaxMilliseconds)
            {
                return null;
            }

            var frame = new FileWriteFrame(milliseconds, [.. files]);
            files.RemoveRange(0, files.Count);
            return frame;
        }

        if (parts is [var id, var size, var path] && files.Count < MaxLines
            && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var process)
            && long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var written) && written < 1L << 48)
        {
            files.Add(new(process, Clean(path), written));
        }

        return null;
    }

    // El nombre de un archivo lo pone cualquiera: es texto no fiable.
    private static string Clean(string path) => LineFormatter.ToSingleLine(path.Length > MaxPath ? path[..MaxPath] : path);
}

/// <summary>Archivo en la lista de en qué se escribe.</summary>
/// <param name="Written">Bytes por segundo, ahora.</param>
/// <param name="Total">Bytes desde que se empezó a mirar.</param>
public sealed record FileWriteRow(string Path, string Program, double Written, double Total)
{
    /// <summary>Lo distingue en la lista: dos programas pueden escribir en el mismo.</summary>
    public string Key => $"{Path}|{Program}";

    public string Name => Path.Length == 0 ? Tr("(sin nombre)") : Path[(Path.LastIndexOf('\\') + 1)..];

    public string Folder => Path.LastIndexOf('\\') is > 0 and var cut ? Path[..cut] : "";

    public string WrittenText => DiskActivityReport.Rate(Written);

    public string TotalText => TrafficReport.Size(Total);
}

/// <summary>Junta los envíos por programa y archivo.</summary>
public sealed class FileWriteLog
{
    /// <summary>Al pasar de aquí, los que menos llevan escrito se juntan sin nombre: un programa puede crear miles por minuto.</summary>
    public const int MaxFiles = 20_000;

    // Los programas escriben a golpes.
    private const double Average = 3000;

    private readonly Queue<(int Milliseconds, Dictionary<(string, string), double> Files)> recent = new();
    private Dictionary<(string Program, string Path), double> totals = new(NameComparer.Instance);

    public int Count => totals.Count;

    /// <param name="findName">Nombre del programa de cada proceso.</param>
    public void Add(FileWriteFrame frame, Func<int, string> findName)
    {
        var files = new Dictionary<(string, string), double>(NameComparer.Instance);
        foreach (var file in frame.Files)
        {
            var key = (findName(file.Id), file.Path);
            files[key] = files.GetValueOrDefault(key) + file.Written;
            totals[key] = totals.GetValueOrDefault(key) + file.Written;
        }

        recent.Enqueue((frame.Milliseconds, files));
        while (recent.Sum(item => item.Milliseconds) - recent.Peek().Milliseconds >= Average)
        {
            recent.Dequeue();
        }

        if (totals.Count > MaxFiles)
        {
            var kept = new Dictionary<(string, string), double>(NameComparer.Instance);
            var index = 0;
            foreach (var ((program, path), total) in totals.OrderByDescending(item => item.Value))
            {
                var key = (program, index++ < MaxFiles / 2 ? path : "");
                kept[key] = kept.GetValueOrDefault(key) + total;
            }

            totals = kept;
        }
    }

    /// <summary>Los que más llevan escrito.</summary>
    /// <param name="program"><c>null</c> para verlos de todos.</param>
    public IReadOnlyList<FileWriteRow> GetRows(string? program, int count)
    {
        var seconds = Math.Max(0.001, recent.Sum(item => item.Milliseconds) / 1000.0);
        return
        [
            .. totals.Where(item => program is null || item.Key.Program.Equals(program, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.Value).ThenBy(item => item.Key.Path, StringComparer.OrdinalIgnoreCase).Take(count)
                .Select(item => new FileWriteRow(item.Key.Path, item.Key.Program, recent.Sum(frame => frame.Files.GetValueOrDefault(item.Key)) / seconds, item.Value)),
        ];
    }

    // Windows no distingue mayúsculas en los nombres.
    private sealed class NameComparer : IEqualityComparer<(string, string)>
    {
        public static readonly NameComparer Instance = new();

        public bool Equals((string, string) first, (string, string) second) =>
            first.Item1.Equals(second.Item1, StringComparison.OrdinalIgnoreCase) && first.Item2.Equals(second.Item2, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string, string) names) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(names.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(names.Item2));
    }
}

/// <summary>Cómo pide la ventana a su copia auxiliar que mire en qué archivos se escribe.</summary>
public static class FileWriteCommand
{
    public const string Switch = "--files";

    public static IReadOnlyList<string> Create(string id) => [Switch, id];

    /// <returns>El nombre del canal con la ventana, o <c>null</c> si los argumentos no tienen la forma exacta.</returns>
    public static string? Parse(IReadOnlyList<string> arguments) => arguments is [Switch, var id] ? TrafficCommand.Parse(TrafficCommand.Create(id)) : null;
}

/// <summary>Textos de en qué archivos se escribe.</summary>
public static class FileWriteReport
{
    /// <param name="code">El de <see cref="TrafficResult"/>, o <c>null</c> si el usuario no ha dado el permiso.</param>
    public static string Describe(int? code) => code switch
    {
        TrafficResult.Done => "",
        null => Tr("Sin el permiso, Windows no dice en qué archivos se escribe. La lista de programas funciona igual."),
        -5 or TrafficResult.NotElevated => Tr("Windows no ha dado el permiso para ver los archivos."),
        -1450 => Tr("Windows no admite más seguimientos a la vez. Cierra otros programas que midan el disco o la red y vuelve a probar."),
        TrafficResult.Interrupted => Tr("Se ha dejado de mirar: otra ventana de WinMessages u otro programa ha parado el seguimiento de los archivos."),
        _ => Tr($"No se ha podido ver en qué archivos se escribe (código {code})."),
    };

    public static string ToText(string title, IEnumerable<FileWriteRow> rows) => string.Join(
        Environment.NewLine,
        [title, Tr("Archivo\tPrograma\tPide escribir\tTotal que ha pedido escribir"), .. rows.Select(row => string.Join('\t', row.Path.Length == 0 ? row.Name : row.Path, row.Program, row.WrittenText, row.TotalText))]);
}
