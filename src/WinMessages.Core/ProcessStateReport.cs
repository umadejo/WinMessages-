using System.Globalization;

namespace WinMessages.Core;

/// <param name="Path">Identifica la fila entre una toma y otra. Vacía en la de los que no se dejan ver.</param>
public sealed record EndedRow(string Path, string Program, int Count, string Since, string Last, string ExitCode, string Holder, string Detail, bool IsMany);

public sealed record StuckRow(int Id, string Program, string State, string Advice, string Detail, bool IsWarning);

/// <summary>Reglas y textos de los procesos terminados que Windows conserva y de los que están parados.</summary>
public sealed class ProcessStateReport
{
    /// <summary>Terminados de un mismo programa a partir de los que conviene mirarlo. Es orientativo: Windows no fija ninguno.</summary>
    public const int Many = 200;

    private const int MaxListed = 8;

    private ProcessStateReport(IReadOnlyList<EndedRow> ended, IReadOnlyList<StuckRow> stuck, string summary, bool isWarning) =>
        (Ended, Stuck, Summary, IsWarning) = (ended, stuck, summary, isWarning);

    public IReadOnlyList<EndedRow> Ended { get; }

    public IReadOnlyList<StuckRow> Stuck { get; }

    public string Summary { get; }

    public bool IsWarning { get; }

    public static ProcessStateReport Create(ProcessStateSnapshot snapshot)
    {
        var holders = snapshot.Holders?.ToLookup(holder => holder.EndedId);
        var ended = snapshot.Ended
            .GroupBy(process => process.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => ToRow(group.Key, [.. group], holders))
            .OrderByDescending(row => row.Count).ThenBy(row => row.Program, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (snapshot.Hidden > 0)
        {
            ended.Add(new("", Tr("(sin permiso para ver cuáles)"), snapshot.Hidden, "", "", "", "",
                Tr("Windows sabe que existen, pero no deja ver de qué programa son sin permisos de administrador. Suelen ser de Windows o de programas abiertos como administrador."),
                snapshot.Hidden >= Many));
        }

        var stuck = snapshot.Stuck.OrderBy(process => IsNormal(process)).ThenBy(process => process.Kind).ThenBy(process => process.Name, StringComparer.CurrentCultureIgnoreCase).Select(ToRow).ToList();
        return new(ended, stuck, Summarize(snapshot, ended, stuck), ended.Exists(row => row.IsMany) || stuck.Exists(row => row.IsWarning));
    }

    public string ToText() => string.Join(Environment.NewLine, Ended
        .Select(row => string.Join('\t', row.Program, row.Count, row.Since, row.Last, row.ExitCode, row.Holder))
        .Prepend(string.Join('\t', Tr("Terminados que siguen ahí"), Tr("Cuántos"), Tr("Desde"), Tr("El último"), Tr("Código de salida"), Tr("Quién los retiene")))
        .Append("")
        .Append(string.Join('\t', Tr("Parados o sin responder"), "PID", Tr("Estado"), Tr("Conviene saber")))
        .Concat(Stuck.Select(row => string.Join('\t', row.Program, row.Id, row.State, row.Advice)))
        .Prepend(Summary));

    /// <summary>Un código de salida como se busca: los pequeños, en decimal; los de Windows, en hexadecimal.</summary>
    public static string ExitText(int code) => code is >= 0 and < 0x10000 ? code.ToString(CultureInfo.InvariantCulture) : $"0x{code:X8}";

    private static EndedRow ToRow(string path, IReadOnlyList<EndedProcess> processes, ILookup<int, ProcessHolder>? holders)
    {
        var (first, last) = (processes.Min(process => process.End), processes.Max(process => process.End));
        var codes = processes.GroupBy(process => process.ExitCode).OrderByDescending(group => group.Count()).ToList();
        var found = holders is null ? [] : processes
            .SelectMany(process => holders[process.Id].DistinctBy(holder => holder.Id))
            .GroupBy(holder => (holder.Id, holder.Name))
            .OrderByDescending(group => group.Count())
            .ToList();
        var lines = new List<string>
        {
            WithoutVolume(path),
            processes.Count == 1 ? Tr($"Terminó el {Format(first)}. Código de salida: {ExitText(codes[0].Key)}.")
                : Tr($"{processes.Count} procesos, terminados entre el {Format(first)} y el {Format(last)}. Códigos de salida: {List(codes.Select(group => codes.Count == 1 ? ExitText(group.Key) : $"{ExitText(group.Key)} ({group.Count()})"))}."),
        };
        lines.Add(holders is null ? Tr("Quién los retiene no se mira con la ventana abierta como administrador, o Windows no ha dado la lista.")
            : found.Count == 0 ? Tr("Quién los retiene: ninguno de los programas que se pueden mirar sin permisos. Lo más probable es que sea un servicio de Windows, el antivirus u otro programa con más permisos.")
            : Tr($"Los retiene: {List(found.Select(group => Tr($"{Clean(group.Key.Name)} (PID {group.Key.Id}, {group.Count()} de ellos)")))}. Al cerrarlo del todo, desaparecen. Si vuelven a acumularse, busca una versión más nueva de ese programa."));
        lines.Add(processes.Count >= Many ? Tr("Son muchos: el programa que los retiene seguramente tiene un fallo. Cada uno ocupa poca memoria, pero juntos pueden notarse.")
            : Tr("Ya no trabajan ni gastan procesador, y no se pueden cerrar porque ya están cerrados. Unas decenas son normales."));

        var names = found.Select(group => Clean(group.Key.Name)).Distinct().ToList();
        return new(path, NameOf(path), processes.Count, Format(first), Format(last), codes.Count == 1 ? ExitText(codes[0].Key) : Tr("varios"),
            holders is null || names.Count == 0 ? Tr("no se puede saber") : List(names), string.Join('\n', lines), processes.Count >= Many);
    }

    private static StuckRow ToRow(StuckProcess process)
    {
        var (state, advice) = process.Kind switch
        {
            StuckKind.NotResponding => (Tr("No responde"), Tr("Puede estar ocupado: espera un poco y actualiza. Si sigue igual, está bloqueado.")),
            StuckKind.Closing => (Tr("A medio cerrar"), Tr("Ha terminado, pero Windows aún no lo ha soltado. Si sigue así un rato, se va al reiniciar.")),
            _ when IsNormal(process) => (Tr("Suspendido"), Tr("Normal: Windows detiene las aplicaciones de la Tienda que no usas, para ahorrar.")),
            _ => (Tr("Suspendido"), Tr("Está parado a propósito, por otro programa o por él mismo. No trabaja hasta que lo reanuden.")),
        };
        var path = WithoutVolume(process.Path);
        return new(process.Id, Clean(process.Name), state, advice, $"{(path.Length > 0 ? path : Clean(process.Name))}\nPID {process.Id} · {state}\n{advice}", !IsNormal(process));
    }

    private static bool IsNormal(StuckProcess process) => process.Kind == StuckKind.Suspended
        && (process.Path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || process.Path.Contains(@"\SystemApps\", StringComparison.OrdinalIgnoreCase)
            || process.Path.Contains(@"\ImmersiveControlPanel\", StringComparison.OrdinalIgnoreCase));

    private static string Summarize(ProcessStateSnapshot snapshot, IReadOnlyList<EndedRow> ended, IReadOnlyList<StuckRow> stuck)
    {
        var total = snapshot.Ended.Count + snapshot.Hidden;
        var many = ended.Where(row => row.IsMany).Select(row => row.Program).ToList();
        var problems = stuck.Count(row => row.IsWarning);
        return string.Join(' ', new[]
        {
            total == 0 ? Tr("Ningún proceso terminado sigue ahí.") : total == 1 ? Tr($"1 proceso ya terminado sigue ahí, y hay {snapshot.Running} en marcha.") : Tr($"{total} procesos ya terminados siguen ahí, y hay {snapshot.Running} en marcha."),
            many.Count > 0 ? Tr($"Se acumulan demasiados de: {List(many)}.") : total > 0 ? Tr("Es una cantidad normal.") : "",
            problems == 0 ? Tr("Ningún programa parece atascado.") : problems == 1 ? Tr("1 programa parece atascado.") : Tr($"{problems} programas parecen atascados."),
        }.Where(text => text.Length > 0));
    }

    private static string List(IEnumerable<string> items)
    {
        var all = items.ToList();
        return string.Join(", ", all.Count > MaxListed ? all.Take(MaxListed).Append("…") : all);
    }

    private static string Format(long time) => time is > 0 and < 2_650_467_743_999_999_999 ? DateTime.FromFileTimeUtc(time).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "?";

    private static string NameOf(string path) => path.Length == 0 ? Tr("(sin nombre)") : Clean(path[(path.LastIndexOf('\\') + 1)..]);

    /// <summary>«\Device\HarddiskVolume3» no le dice nada a nadie.</summary>
    private static string WithoutVolume(string path)
    {
        const string Volume = @"\Device\HarddiskVolume";
        var end = path.StartsWith(Volume, StringComparison.OrdinalIgnoreCase) ? path.IndexOf('\\', Volume.Length) : -1;
        return Clean(end < 0 ? path : path[end..]);
    }

    private static string Clean(string text) => LineFormatter.ToSingleLine(text);
}
