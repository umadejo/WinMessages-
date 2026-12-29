using System.Globalization;

namespace WinMessages.Core;

/// <summary>Límites y textos de las cuotas.</summary>
public static class QuotaReport
{
    public const int MaxCpu = 99;
    public const int MinMemory = 50;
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
    public static Quota Parse(string cpu, string memory)
    {
        var quota = new Quota(
            ParseNumber(cpu, 1, MaxCpu) is var percent && percent != -1 ? percent : throw new FormatException(Tr($"El tope de procesador es un número entero del 1 al {MaxCpu}.")),
            ParseNumber(memory, MinMemory, MaxMemory) is var size && size != -1 ? size * Megabyte
                : throw new FormatException(Tr($"El tope de memoria es un número entero de MB, entre {MinMemory} y {MaxMemory}.")));
        return quota is { Cpu: null, Memory: null } ? throw new FormatException(Tr("Escribe al menos un tope: el de procesador, el de memoria o los dos.")) : quota;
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
    }.Where(text => text.Length > 0));

    /// <summary>Lo que supone un porcentaje de todo el equipo, que en un procesador con muchos núcleos engaña.</summary>
    public static string DescribeCpu(string cpu, int cores) => ParseNumber(cpu, 1, MaxCpu) is > 0 and var percent
        ? Tr($"El {percent} % de todo el equipo es como {(percent * cores / 100.0).ToString("0.#", Languages.Current.Culture)} de sus {cores} núcleos.")
        : "";

    public static string Percent(double use) => use.ToString("0.0", Languages.Current.Culture) + " %";

    public static string Size(long bytes) => ResourceReport.Size(bytes);

    public static string ToField(long? bytes) => bytes is { } size ? (size / Megabyte).ToString(CultureInfo.InvariantCulture) : "";

    /// <returns><c>null</c> si está vacío y -1 si no vale.</returns>
    private static int? ParseNumber(string text, int min, int max) => string.IsNullOrWhiteSpace(text) ? null
        : int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number : -1;

    public static string MemoryWaits => Tr("El tope de memoria aún no está puesto: el programa ya ha pedido más, y fallaría. Se pone cuando baje, o la próxima vez que lo abras.");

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

        lines.AddRange(["", Tr("Si es un juego con sistema antitrampas, no lo limites: podría tomarlo como una manipulación."), "",
            isSaved ? Tr("La cuota se guarda y se pone sola cada vez que abras el programa, hasta que la quites. ¿La pongo?") : Tr("La cuota dura hasta que la quites o cierres esta ventana. ¿La pongo?")]);
        return (Tr("Poner cuota"), string.Join('\n', lines));
    }
}
