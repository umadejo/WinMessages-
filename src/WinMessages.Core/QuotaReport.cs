using System.Globalization;

namespace WinMessages.Core;

/// <summary>Límites y textos de las cuotas.</summary>
public static class QuotaReport
{
    public const int MaxCpu = 99;
    public const int MinMemory = 50;
    public const int MinUpload = 10;
    public const int MaxUpload = 1_000_000;
    public const int MaxMinutes = 24 * 60;
    private const long Kilobyte = 1 << 10;
    private const long Megabyte = 1 << 20;
    private const int MaxListed = 10;

    // Un programa de 32 bits no puede pedir a Windows un tope mayor.
    public static readonly int MaxMemory = nint.Size == 4 ? 4_000 : 1_000_000;

    public static string NameOf(string path)
    {
        var name = LineFormatter.ToSingleLine(Path.GetFileName(path));
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <exception cref="FormatException">Con el texto para el usuario.</exception>
    public static Quota Parse(string cpu, string memory, string upload = "", string minutes = "")
    {
        var quota = new Quota(
            ParseNumber(cpu, 1, MaxCpu) is var percent && percent != -1 ? percent : throw new FormatException(Tr($"El tope de procesador es un número entero del 1 al {MaxCpu}.")),
            ParseNumber(memory, MinMemory, MaxMemory) is var size && size != -1 ? size * Megabyte
                : throw new FormatException(Tr($"El tope de memoria es un número entero de MB, entre {MinMemory} y {MaxMemory}.")),
            ParseNumber(upload, MinUpload, MaxUpload) is var speed && speed != -1 ? speed * Kilobyte
                : throw new FormatException(Tr($"El tope de subida es un número entero de KB por segundo, entre {MinUpload} y {MaxUpload}.")),
            ParseNumber(minutes, 1, MaxMinutes) is var time && time != -1 ? time : throw new FormatException(Tr($"El aviso es un número entero de minutos, del 1 al {MaxMinutes}.")));
        return quota is { HasLimits: false, Minutes: null } ? throw new FormatException(Tr("Escribe al menos un tope, o los minutos del aviso.")) : quota;
    }

    /// <returns>Por qué no se debe poner, o vacío.</returns>
    /// <param name="commit">Lo que el programa ya ha pedido.</param>
    public static string Reject(Quota quota, long commit) => quota.Memory is { } bytes && bytes <= commit
        ? Tr($"Ya ha pedido {Size(commit)}. Con un tope menor fallaría al momento: pon uno mayor, o ciérralo, vuelve a abrirlo y pon entonces la cuota.")
        : "";

    public static string Describe(Quota quota) => string.Join(" · ", new[]
    {
        quota.Cpu is { } cpu ? Tr($"CPU {cpu} %") : "",
        quota.Memory is { } bytes ? Tr($"memoria {bytes / Megabyte} MB") : "",
        quota.Upload is { } speed ? Tr($"subida {speed / Kilobyte} KB/s") : "",
        quota.Minutes is { } minutes ? Tr($"aviso {minutes} min") : "",
    }.Where(text => text.Length > 0));

    /// <summary>Lo que supone un porcentaje de todo el equipo, que en un procesador con muchos núcleos engaña.</summary>
    public static string DescribeCpu(string cpu, int cores) => ParseNumber(cpu, 1, MaxCpu) is > 0 and var percent
        ? Tr($"El {percent} % de todo el equipo es como {(percent * cores / 100.0).ToString("0.#", Languages.Current.Culture)} de sus {cores} núcleos.")
        : "";

    public static string Percent(double use) => use.ToString("0.0", Languages.Current.Culture) + " %";

    public static string Size(long bytes) => ResourceReport.Size(bytes);

    /// <summary>Lo que se escribe en cada campo: procesador, memoria, subida y minutos.</summary>
    public static IReadOnlyList<string> ToFields(Quota quota) =>
        [.. new[] { quota.Cpu, quota.Memory / Megabyte, quota.Upload / Kilobyte, quota.Minutes }.Select(value => value?.ToString(CultureInfo.InvariantCulture) ?? "")];

    /// <returns><c>null</c> si está vacío y -1 si no vale.</returns>
    private static int? ParseNumber(string text, int min, int max) => string.IsNullOrWhiteSpace(text) ? null
        : int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number : -1;

    public static string MemoryWaits => Tr("El tope de memoria aún no está puesto: el programa ya ha pedido más, y fallaría. Se pone cuando baje, o la próxima vez que lo abras.");

    public static string DescribeUsed(TimeSpan used, bool isMuted) => (isMuted ? Tr($"Hoy lleva {(int)used.TotalMinutes} min con su ventana delante. No avisa más hoy.") : Tr($"Hoy lleva {(int)used.TotalMinutes} min con su ventana delante."));

    /// <summary>El aviso de tiempo de uso.</summary>
    public static (string Title, string Text) Notice(string path, TimeSpan used) => (Tr($"{NameOf(path)}: {(int)used.TotalMinutes} min hoy"),
        Tr($"Es el aviso que pusiste en Cuotas. WinMessages no lo cierra ni lo frena. Se repite tras otros {(int)UsageCounter.Repeat.TotalMinutes} minutos de uso."));

    public static (string Title, string Text) AskTurnOn(IReadOnlyDictionary<string, Quota> quotas) => (Tr("Guardar cuotas"),
        Tr($"WinMessages se quedará en marcha, sin ventana, mientras tengas la sesión abierta. Cada vez que abras un programa con cuota, se la pondrá.\n\n"
            + $"La lista se guarda en este equipo, en %LOCALAPPDATA%\\WinMessages\\Cuotas. Para ello se crea una tarea programada, que se quita con el botón Dejar de guardar cuotas. Mientras está activado, no se puede mover ni cambiar el archivo del programa.\n\n")
        + (quotas.Count == 0 ? Tr("Ahora no hay ninguna cuota: ponlas después.") : Tr($"Se pondrán estas:\n{List(quotas)}")) + "\n\n" + Tr("¿Las activo?"));

    public static (string Title, string Text) AskTurnOff() => (Tr("Dejar de guardar cuotas"),
        Tr("Se quita la tarea programada, y también los topes de los programas abiertos. La lista se conserva, por si vuelves a activarlas.\n\n¿Las desactivo?"));

    private static string List(IReadOnlyDictionary<string, Quota> quotas) => string.Join('\n', quotas
        .OrderBy(item => NameOf(item.Key), StringComparer.CurrentCultureIgnoreCase).Take(MaxListed).Select(item => $"• {NameOf(item.Key)}: {Describe(item.Value)}")
        .Concat(quotas.Count > MaxListed ? [Tr($"… y {quotas.Count - MaxListed} más")] : []));

    /// <param name="isSaved">Se pondrá sola cada vez que se abra el programa.</param>
    public static (string Title, string Text) Ask(string path, Quota quota, bool isSaved)
    {
        var lines = new List<string> { Tr($"Programa: {NameOf(path)}"), LineFormatter.ToSingleLine(path), "" };
        if (quota.Cpu is { } cpu)
        {
            lines.Add(Tr($"• Procesador: como mucho el {cpu} % de todo el equipo. Irá más lento."));
        }

        if (quota.Memory is { } bytes)
        {
            lines.Add(Tr($"• Memoria: como mucho {bytes / Megabyte} MB. Si llega al tope, Windows no le dará más: puede fallar o cerrarse, y perderías lo que no hayas guardado."));
        }

        if (quota.Upload is { } speed)
        {
            lines.Add(Tr($"• Subida a internet: como mucho {speed / Kilobyte} KB por segundo. Solo cuenta para las conexiones nuevas: para frenar las que ya tiene, cierra el programa y vuelve a abrirlo. La descarga no cambia."));
        }

        if (quota.Minutes is { } minutes)
        {
            lines.Add(Tr($"• Aviso: cuando lleve {minutes} minutos hoy con su ventana delante, y después cada {(int)UsageCounter.Repeat.TotalMinutes}. No lo cierra ni lo frena. Los minutos de hoy se guardan en este equipo."));
        }

        if (quota.HasLimits)
        {
            lines.AddRange(["", Tr("Si es un juego con sistema antitrampas, no lo limites: podría tomarlo como una manipulación.")]);
        }

        lines.AddRange(["", isSaved ? Tr("La cuota se guarda y se pone sola cada vez que abras el programa, hasta que la quites. ¿La pongo?") : Tr("La cuota dura hasta que la quites o cierres esta ventana. ¿La pongo?")]);
        return (Tr("Poner cuota"), string.Join('\n', lines));
    }
}
