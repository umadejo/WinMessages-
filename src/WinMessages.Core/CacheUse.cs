using System.Globalization;
using System.Runtime.InteropServices;

namespace WinMessages.Core;

public enum CacheKind
{
    /// <summary>Memoria propia de un programa, que no usa desde hace un rato.</summary>
    Program,

    /// <summary>Archivos leídos o escritos hace poco.</summary>
    Files,

    /// <summary>Archivos que Windows ya no sabe nombrar, y otros datos sueltos.</summary>
    Unnamed,
}

/// <param name="Name">Programa o, en los archivos, la carpeta a la que pertenecen.</param>
/// <param name="Largest">El archivo que más ocupa.</param>
public sealed record CacheItem(CacheKind Kind, string Name, long Bytes, string Largest = "", long LargestBytes = 0)
{
    /// <summary>Línea para pasarlo de la copia auxiliar a la ventana.</summary>
    public override string ToString() => string.Join('\t', $"{(int)Kind}", Text(Bytes), Text(LargestBytes), LineFormatter.ToSingleLine(Name), LineFormatter.ToSingleLine(Largest));

    /// <returns><c>null</c> si la línea no es exactamente lo que se espera.</returns>
    public static CacheItem? Parse(string line)
    {
        const int MaxLine = 40_000;
        return line.Length <= MaxLine
            && line.Split('\t') is [var kind, var bytes, var largestBytes, var name, var largest]
            && int.TryParse(kind, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Enum.IsDefined((CacheKind)number)
            && long.TryParse(bytes, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            && long.TryParse(largestBytes, NumberStyles.None, CultureInfo.InvariantCulture, out var largestSize) && largestSize <= size
                ? new((CacheKind)number, LineFormatter.ToSingleLine(name), size, LineFormatter.ToSingleLine(largest), largestSize)
                : null;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Cómo pide la ventana a su copia auxiliar que lea la caché.</summary>
public static class CacheCommand
{
    public const string Switch = "--cache";

    public static IReadOnlyList<string> Create(string id) => [Switch, id];

    /// <returns>El nombre del canal con la ventana, o <c>null</c> si los argumentos no tienen la forma exacta.</returns>
    public static string? Parse(IReadOnlyList<string> arguments) => arguments is [Switch, var id] ? TrafficCommand.Parse([TrafficCommand.Switch, id]) : null;
}

/// <summary>Con qué acaba la copia auxiliar. Un número negativo es un error de Windows.</summary>
public static class CacheResult
{
    public const int Done = 0;
    public const int NotElevated = 2;
    public const int BadArguments = 3;
    public const int NoWindow = 4;
    public const int NotAvailable = 6;
    public const int Not64Bit = 7;

    /// <param name="code"><c>null</c> si el usuario no ha dado el permiso.</param>
    public static string Describe(int? code) => code switch
    {
        Done => "",
        null => Tr("Sin el permiso, Windows no dice quién ocupa la caché."),
        NotElevated => Tr("Windows no ha dado el permiso para leer la caché."),
        NotAvailable => Tr("No disponible: esta versión de Windows no da el dato como se esperaba."),
        Not64Bit => Tr("No disponible en la versión de 32 bits del programa."),
        _ => Tr($"No se ha podido leer la caché (código {code})."),
    };
}

/// <summary>
/// Cuenta la memoria en espera a partir de la descripción de cada página de la RAM. Microsoft no documenta ese formato:
/// <see cref="IsPlausible"/> lo contrasta con el contador normal.
/// </summary>
public sealed class CacheTally
{
    public const int EntrySize = 24;

    private const long PageSize = 4096;
    private const int Standby = 2;
    private const int PrivateUse = 0;
    private const int FileUse = 1;
    private const int MetafileUse = 8;
    private const int MaxFolders = 150;

    private readonly Dictionary<int, long> programs = [];
    private readonly Dictionary<ulong, long> files = [];
    private long unknownPrograms;
    private long rest;

    public long Total => (programs.Values.Sum() + files.Values.Sum() + unknownPrograms + rest) * PageSize;

    public bool HasFile(ulong key) => files.ContainsKey(key);

    /// <param name="entries">MMPFN_IDENTITY, una detrás de otra: descripción, número de página y a quién pertenece.</param>
    public void Add(ReadOnlySpan<byte> entries)
    {
        var values = MemoryMarshal.Cast<byte, ulong>(entries);
        for (var index = 0; index + 2 < values.Length; index += 3)
        {
            var description = values[index];
            if (((description >> 4) & 7) != Standby)
            {
                continue;
            }

            switch ((int)(description & 15))
            {
                case PrivateUse when ((description >> 9) & 0xFFFF_FFFF_FFFF) is > 0 and <= int.MaxValue and var id:
                    programs[(int)id] = programs.GetValueOrDefault((int)id) + 1;
                    break;
                case PrivateUse when ((description >> 9) & 0xFFFF_FFFF_FFFF) > int.MaxValue:
                    // En versiones antiguas de Windows es una dirección: se sabe que es de un programa, pero no de cuál.
                    unknownPrograms++;
                    break;
                case FileUse or MetafileUse:
                    files[values[index + 2]] = files.GetValueOrDefault(values[index + 2]) + 1;
                    break;
                default:
                    rest++;
                    break;
            }
        }
    }

    /// <param name="expected">Bytes en espera según el contador de Windows. Entre una lectura y otra puede cambiar algo.</param>
    /// <param name="isProcess">Si existe un proceso con ese número.</param>
    public bool IsPlausible(long expected, Func<int, bool> isProcess) =>
        expected > 0
        && Math.Abs(Total - expected) <= (expected / 10) + (256L << 20)
        && programs.Keys.Count(id => !isProcess(id)) * 10 <= programs.Count;

    /// <summary>De mayor a menor. Los archivos van juntos por la carpeta a la que pertenecen.</summary>
    /// <param name="paths">Ruta de cada archivo, con la letra de la unidad.</param>
    public IReadOnlyList<CacheItem> ToItems(Func<int, string> findName, IReadOnlyDictionary<ulong, string> paths)
    {
        var folders = files.Where(file => paths.ContainsKey(file.Key))
            .Select(file => (Path: paths[file.Key], Bytes: file.Value * PageSize))
            .GroupBy(file => CacheFolder.Of(file.Path), StringComparer.OrdinalIgnoreCase)
            .Select(group => (Largest: group.MaxBy(file => file.Bytes), Name: group.Key, Bytes: group.Sum(file => file.Bytes)))
            .Select(group => new CacheItem(CacheKind.Files, group.Name, group.Bytes, group.Largest.Path, group.Largest.Bytes))
            .OrderByDescending(item => item.Bytes)
            .ToList();
        var small = folders.Skip(MaxFolders).Sum(item => item.Bytes);
        var unnamed = (files.Where(file => !paths.ContainsKey(file.Key)).Sum(file => file.Value) + rest) * PageSize;
        List<CacheItem> items =
        [
            .. programs.GroupBy(program => findName(program.Key), StringComparer.OrdinalIgnoreCase)
                .Select(group => new CacheItem(CacheKind.Program, group.Key, group.Sum(program => program.Value) * PageSize)),
            .. folders.Take(MaxFolders),
        ];
        if (small > 0)
        {
            items.Add(new(CacheKind.Files, Tr("Otras carpetas"), small));
        }

        if (unknownPrograms > 0)
        {
            items.Add(new(CacheKind.Program, Tr("(programas: esta versión de Windows no dice cuáles)"), unknownPrograms * PageSize));
        }

        if (unnamed > 0)
        {
            items.Add(new(CacheKind.Unnamed, Tr("(archivos cerrados o borrados)"), unnamed));
        }

        return [.. items.OrderByDescending(item => item.Bytes)];
    }
}

/// <summary>A qué programa o carpeta pertenece un archivo, por su ruta. No dice quién lo ha leído: Windows no lo anota.</summary>
public static class CacheFolder
{
    // Carpetas con programas distintos dentro: su nombre solo no aclara nada.
    private static readonly string[] Shared = ["Microsoft", "Google", "Common Files", "Programs", "NVIDIA Corporation", "NVIDIA", "Adobe", "JetBrains"];

    public static string Of(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return Tr("Sistema de archivos");
        }

        var drive = parts[0];
        var folders = parts[1..^1];

        // Índices propios de NTFS, como $Mft.
        if (parts[1].StartsWith('$') && !Is(parts[1], "$Recycle.Bin"))
        {
            return Tr("Sistema de archivos");
        }

        // Los juegos de Steam van cada uno en su carpeta, en cualquier unidad.
        for (var index = 0; index + 2 < folders.Length; index++)
        {
            if (Is(folders[index], "steamapps") && Is(folders[index + 1], "common"))
            {
                return folders[index + 2];
            }
        }

        return folders switch
        {
            [] => Tr($"{drive}\\ (sin carpeta)"),
            [var windows, ..] when Is(windows, "Windows") => "Windows",
            [var root, var apps, var package, ..] when Is(root, "Program Files") && Is(apps, "WindowsApps") => PackageName(package),
            [var root, .. var rest] when (Is(root, "Program Files") || Is(root, "Program Files (x86)") || Is(root, "ProgramData")) && rest.Length > 0 => Name(rest),
            [var users, _, var data, _, var packages, var package, ..] when Is(users, "Users") && Is(data, "AppData") && Is(packages, "Packages") => PackageName(package),
            [var users, _, var data, _, .. var rest] when Is(users, "Users") && Is(data, "AppData") && rest.Length > 0 => Name(rest),
            [var users, _, var folder, ..] when Is(users, "Users") => Tr($"Tu carpeta {folder}"),
            [var first, ..] => $@"{drive}\{first}",
        };
    }

    private static string Name(string[] folders) => folders.Length > 1 && Shared.Contains(folders[0], StringComparer.OrdinalIgnoreCase) ? $"{folders[0]} {folders[1]}" : folders[0];

    // «Fabricante.Programa_1.2.3_x64__clave».
    private static string PackageName(string package) => package.Split('_')[0];

    private static bool Is(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Fila de la lista de la caché.</summary>
/// <param name="Share">De 0 a 1, de toda la caché.</param>
/// <param name="BarShare">De 0 a 1, para la barra: la más larga es la del que más ocupa.</param>
public sealed record CacheRow(CacheItem Item, double Share, double BarShare)
{
    public string Name => Item.Name;

    public long Bytes => Item.Bytes;

    public string KindText => Item.Kind switch
    {
        CacheKind.Program => Tr("Programa"),
        CacheKind.Files => Tr("Archivos"),
        _ => Tr("Sin nombre"),
    };

    public string SizeText => ResourceReport.Size(Bytes);

    public string ShareText => ResourceReport.Percent(Share * 100);

    public string LargestText => Item.Largest.Length == 0 ? "" : $"{ResourceReport.Size(Item.LargestBytes)} · {Item.Largest}";
}

public static class CacheReport
{
    public static string Note => Tr("«Archivos» son los leídos o escritos hace poco, juntos por la carpeta del programa al que pertenecen: Windows no anota quién los leyó. «Programa» es memoria suya que no usa desde hace un rato.");

    public static IReadOnlyList<CacheRow> Create(IReadOnlyList<CacheItem> items)
    {
        var total = (double)items.Sum(item => item.Bytes);
        var most = (double)items.Select(item => item.Bytes).DefaultIfEmpty().Max();
        return [.. items.Where(item => item.Bytes > 0).OrderByDescending(item => item.Bytes).Select(item => new CacheRow(item, item.Bytes / total, item.Bytes / most))];
    }

    public static string Describe(IReadOnlyList<CacheItem> items)
    {
        string Sum(CacheKind kind) => ResourceReport.Size(items.Where(item => item.Kind == kind).Sum(item => item.Bytes));
        return Tr($"{ResourceReport.Size(items.Sum(item => item.Bytes))}: archivos {Sum(CacheKind.Files)}, programas {Sum(CacheKind.Program)}, sin nombre {Sum(CacheKind.Unnamed)}");
    }

    public static string ToText(string title, IEnumerable<CacheRow> rows) =>
        string.Join(Environment.NewLine, [title, .. rows.Select(row => string.Join('\t', row.Name, row.KindText, row.SizeText, row.ShareText, row.LargestText))]);
}
