using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <param name="Info"><c>null</c> si no se ha podido leer.</param>
/// <param name="Problem">Por qué no se ha podido leer, para el usuario.</param>
/// <param name="IsDenied">Se podría leer como administrador.</param>
public sealed record DumpFile(string Path, DateTime Modified, long Size, DumpInfo? Info, string Problem = "", bool IsDenied = false);

/// <param name="Blocked">Carpetas que no se han podido revisar.</param>
public sealed record DumpSnapshot(DateTime Time, IReadOnlyList<DumpFile> Files, IReadOnlyList<string> Blocked);

/// <summary>Volcado tal como se muestra.</summary>
public sealed record DumpRow(DumpFile File, DateTime Time, string Kind, string What, string Error, string Module, string Detail, string Modules)
{
    public string TimeText => Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string SizeText => DumpReport.DescribeSize(File.Size);

    public long Size => File.Size;

    public string FileName => System.IO.Path.GetFileName(File.Path);
}

/// <summary>Explica los volcados. Dice dónde falló, pero no quién tuvo la culpa: eso no lo asegura un volcado.</summary>
public static class DumpReport
{
    // Partes de Windows que salen en casi todas las pilas y no dicen nada por sí solas.
    private static readonly HashSet<string> WindowsDrivers = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntoskrnl.exe", "hal.dll", "win32k.sys", "win32kbase.sys", "win32kfull.sys", "ntfs.sys", "fltmgr.sys", "tcpip.sys", "ndis.sys", "netio.sys", "afd.sys",
        "dxgkrnl.sys", "dxgmms1.sys", "dxgmms2.sys", "watchdog.sys", "storport.sys", "classpnp.sys", "disk.sys", "partmgr.sys", "volmgr.sys", "volsnap.sys", "acpi.sys", "pci.sys",
        "wdf01000.sys", "ci.dll", "cng.sys", "ksecdd.sys", "clfs.sys", "stornvme.sys", "storahci.sys", "usbxhci.sys", "usbhub3.sys", "ucx01000.sys", "hidclass.sys", "ks.sys", "portcls.sys",
        "http.sys", "srv2.sys", "mrxsmb.sys", "rdbss.sys", "intelppm.sys", "amdppm.sys", "fwpkclnt.sys", "wcifs.sys", "cldflt.sys", "fileinfo.sys", "wof.sys", "bowser.sys", "msrpc.sys",
    };

    public static IReadOnlyList<DumpRow> Create(DumpSnapshot snapshot) =>
        [.. snapshot.Files.Select(Describe).OrderByDescending(row => row.Time)];

    public static DumpRow Describe(DumpFile file)
    {
        var path = LineFormatter.ToSingleLine(file.Path);
        var place = Tr($"Fichero: {path} ({DescribeSize(file.Size)})");
        if (file.Info is not { } info)
        {
            return new(file, file.Modified, Tr("Sin leer"), "", LineFormatter.ToSingleLine(file.Problem), "",
                $"{LineFormatter.ToSingleLine(file.Problem)}{Environment.NewLine}{Environment.NewLine}{place}", Tr("No se ha podido leer la lista de módulos."));
        }

        var isLive = path.Contains(@"\LiveKernelReports\", StringComparison.OrdinalIgnoreCase) || (info.Kind == DumpKind.System && info.Code == 0x117);
        var kind = info.Kind == DumpKind.Program ? Tr("Programa") : isLive ? Tr("Aviso del sistema") : Tr("Pantallazo azul");
        var known = info.Code is { } code ? DumpCodes.Find(info.Kind, code) : null;
        var error = info.Code is { } number ? $"0x{number:X}{(known is null ? "" : $" ({known.Name})")}" : Tr("Sin error");
        var program = info.Kind == DumpKind.Program ? info.Modules.FirstOrDefault()?.Name ?? "" : "Windows";
        var address = info.Kind == DumpKind.Program ? info.FaultAddress
            : known is { AddressParameter: > 0 and var place2 } && place2 <= info.Parameters.Count ? info.Parameters[place2 - 1]
            : null;
        var module = address is { } at ? info.Modules.FirstOrDefault(item => item.Contains(at)) : null;
        var time = info.Time ?? file.Modified;
        return new(file, time, kind, program.Length > 0 ? program : Tr("(sin nombre)"), error, module?.Name ?? "",
            DescribeDetail(info, known, kind, program, error, module, time, place), DescribeModules(info));
    }

    public static string DescribeSize(long size) => size switch
    {
        < 0 => Tr("tamaño desconocido"),
        < 1024 * 1024 => $"{Math.Max(1, size / 1024)} KB",
        < 1024L * 1024 * 1024 => string.Create(Languages.Current.Culture, $"{size / 1048576.0:0.0} MB"),
        _ => string.Create(Languages.Current.Culture, $"{size / 1073741824.0:0.0} GB"),
    };

    private static string DescribeDetail(DumpInfo info, DumpCode? known, string kind, string program, string error, DumpModule? module, DateTime time, string place)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{kind}{(info.Kind == DumpKind.Program ? $": {program}" : "")}, {time:yyyy-MM-dd HH:mm:ss}").AppendLine();
        text.AppendLine(Tr($"Error: {error}"));
        if (info.Code is null)
        {
            text.AppendLine(Tr("Qué significa: no guarda ningún error. Se hizo a mano o lo pidió otro programa, por ejemplo porque no respondía."));
        }
        else
        {
            text.AppendLine(Tr($"Qué significa: {known?.Meaning ?? Tr("este código no tiene explicación en el programa. Búscalo por su número.")}"));
            if (DescribeAccess(info) is { Length: > 0 } access)
            {
                text.AppendLine(access);
            }

            if (known is not null)
            {
                text.AppendLine(Tr($"Qué mirar: {known.Check}"));
            }

            text.AppendLine().AppendLine(DescribeClue(info, module));
        }

        text.AppendLine().AppendLine($"Windows: {info.Windows}{(info.Architecture.Length > 0 ? $", {info.Architecture}" : "")}{(info.Processors > 0 ? Tr($", {info.Processors} procesadores") : "")}");
        if (info.Uptime is { } uptime)
        {
            text.AppendLine(Tr($"Llevaba encendido: {(uptime.TotalDays >= 1 ? $"{(int)uptime.TotalDays} d {uptime.Hours} h" : $"{uptime.Hours} h {uptime.Minutes} min")}"));
        }

        if (info.ProcessId is { } id)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"PID: {id}");
        }

        if (info.Kind == DumpKind.Program && info.Modules.Count > 0)
        {
            text.AppendLine(Tr($"Programa: {info.Modules[0].Path}{(info.Modules[0].Version.Length > 0 ? Tr($", versión {info.Modules[0].Version}") : "")}"));
        }

        if (info.Parameters.Count > 0)
        {
            text.AppendLine(Tr($"Parámetros del error: {string.Join(", ", info.Parameters.Select(value => $"0x{value:X}"))}"));
        }

        text.AppendLine(place);
        if (known is not null)
        {
            text.AppendLine(Tr($"Fuente: {known.Source}"));
        }

        return text.ToString();
    }

    // Un programa que lee, escribe o ejecuta donde no debe: los dos primeros datos dicen qué hacía y dónde.
    private static string DescribeAccess(DumpInfo info) =>
        info is { Kind: DumpKind.Program, Code: 0xC0000005, Parameters.Count: >= 2 }
            ? (info.Parameters[0] switch { 0 => Tr("Intentaba leer"), 1 => Tr("Intentaba escribir"), 8 => Tr("Intentaba ejecutar"), _ => Tr("Intentaba usar") })
                + Tr($" la dirección 0x{info.Parameters[1]:X}{(info.Parameters[1] < 0x10000 ? Tr(", casi cero: suele ser un dato que el programa daba por hecho y no existía") : "")}.")
            : "";

    private static string DescribeClue(DumpInfo info, DumpModule? module)
    {
        var text = new StringBuilder();
        text.AppendLine(module is null
            ? Tr("Dónde falló: el volcado no permite saber en qué módulo.")
            : Tr($"Dónde falló: en {module.Name}{(module.Version.Length > 0 ? Tr($" (versión {module.Version})") : "")}.")
                + (IsWindows(info.Kind, module) ? Tr(" Es parte de Windows: a menudo solo es donde se nota el error, no quien lo causa.") : ""));
        if (info.Stack.Count == 0)
        {
            return text.Append(Tr("Pila del fallo: este volcado no la guarda de una forma que el programa pueda leer.")).ToString();
        }

        text.AppendLine(Tr($"Módulos en la pila del fallo, del más reciente al más antiguo: {string.Join(", ", info.Stack.Select(item => item.Name))}."));
        var others = info.Stack.Where(item => !IsWindows(info.Kind, item)).Select(item => item.Name).ToList();
        return text.Append(others.Count == 0
            ? Tr("Todos son de Windows, así que no señalan a ningún otro programa o controlador.")
            : Tr($"No reconocidos como parte de Windows: {string.Join(", ", others)}. Son los primeros que conviene mirar, pero estar en la pila no demuestra que sean la causa.")).ToString();
    }

    private static bool IsWindows(DumpKind kind, DumpModule module) => kind == DumpKind.System
        ? WindowsDrivers.Contains(module.Name)
        : module.Path.Contains(@":\Windows\", StringComparison.OrdinalIgnoreCase);

    private static string DescribeModules(DumpInfo info)
    {
        if (info.Modules.Count == 0)
        {
            return Tr("Este volcado no lleva la lista de módulos.");
        }

        var text = new StringBuilder().AppendLine(Tr($"{info.Modules.Count} módulos cargados:")).AppendLine();
        foreach (var module in info.Modules.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            text.AppendLine(module.Version.Length > 0 ? $"{module.Path}  {module.Version}" : module.Path);
        }

        return text.ToString();
    }
}
