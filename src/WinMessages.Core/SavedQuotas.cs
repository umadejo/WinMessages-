using System.Globalization;

namespace WinMessages.Core;

/// <summary>La lista de cuotas guardadas, una por línea. El archivo lo puede haber cambiado otro programa: lo que no encaja se ignora.</summary>
public static class SavedQuotas
{
    public const int Max = 50;
    private const string Mark = "WinMessages cuotas 2";

    // La de la 3.42.0, sin subida ni aviso.
    private const string OldMark = "WinMessages cuotas 1";
    private const string None = "-";

    public static IEnumerable<string> Format(IReadOnlyDictionary<string, Quota> quotas) => quotas
        .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
        .Select(item => string.Join('\t', [.. QuotaReport.ToFields(item.Value).Select(field => field.Length == 0 ? None : field), item.Key]))
        .Prepend(Mark);

    /// <exception cref="InvalidDataException">No es una lista de cuotas.</exception>
    public static Dictionary<string, Quota> Parse(IEnumerable<string> lines)
    {
        var quotas = new Dictionary<string, Quota>(StringComparer.OrdinalIgnoreCase);
        var isFirst = true;
        foreach (var line in lines)
        {
            if (isFirst)
            {
                isFirst = line is Mark or OldMark ? false : throw new InvalidDataException(Tr("El archivo de cuotas no es de WinMessages o es de otra versión."));
                continue;
            }

            // Un archivo o una ruta no pueden llevar tabuladores.
            if (quotas.Count < Max && line.Split('\t') is [var cpu, var memory, .. var rest, var path] && rest.Length is 0 or 2 && Path.IsPathFullyQualified(path) && TryParse([cpu, memory, .. rest]) is { } quota)
            {
                quotas[path] = quota;
            }
        }

        return quotas;
    }

    private static Quota? TryParse(string[] fields)
    {
        try
        {
            var texts = fields.Select(field => field == None ? "" : field).ToArray();
            return texts.Length == 2 ? QuotaReport.Parse(texts[0], texts[1]) : QuotaReport.Parse(texts[0], texts[1], texts[2], texts[3]);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

public enum QuotaNotice
{
    /// <summary>Windows no deja limitar algunos de sus procesos.</summary>
    Refused,

    /// <summary>Ya ha pedido más memoria que el tope: ponérselo lo haría fallar.</summary>
    MemoryWaits,

    /// <summary>Tiene puesto el tope de una vez anterior, que acabó sin quitarlo.</summary>
    Leftover,
}

/// <summary>Lo que la copia en segundo plano cuenta a la ventana y a la copia siguiente.</summary>
/// <param name="Limited">Procesos con tope, por número y hora de inicio.</param>
/// <param name="Notices">Cuántos procesos afecta cada aviso de cada programa.</param>
public sealed record QuotaState(IReadOnlySet<(int Id, long Start)> Limited, IReadOnlyDictionary<(string Path, QuotaNotice Notice), int> Notices)
{
    private const string ProcessLine = "proceso";
    private const string NoticeLine = "aviso";
    private const int MaxLines = 20_000;

    public static QuotaState Empty { get; } = new(new HashSet<(int, long)>(), new Dictionary<(string, QuotaNotice), int>());

    public int Get(string path, QuotaNotice notice) => Notices.FirstOrDefault(item => item.Key.Notice == notice && item.Key.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Value;

    public IReadOnlyList<string> Format() =>
    [
        .. Limited.Order().Select(process => string.Create(CultureInfo.InvariantCulture, $"{ProcessLine}\t{process.Id}\t{process.Start}")),
        .. Notices.OrderBy(item => item.Key.Path, StringComparer.Ordinal).ThenBy(item => item.Key.Notice).Select(item => string.Create(CultureInfo.InvariantCulture, $"{NoticeLine}\t{item.Key.Notice}\t{item.Value}\t{item.Key.Path}")),
    ];

    public static QuotaState Parse(IEnumerable<string> lines)
    {
        var limited = new HashSet<(int, long)>();
        var notices = new Dictionary<(string, QuotaNotice), int>();
        foreach (var line in lines.Take(MaxLines))
        {
            switch (line.Split('\t'))
            {
                case [ProcessLine, var id, var start] when int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && long.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out var time):
                    limited.Add((number, time));
                    break;
                case [NoticeLine, var kind, var count, var path] when Enum.TryParse<QuotaNotice>(kind, out var notice) && Enum.IsDefined(notice) && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var processes):
                    notices[(path, notice)] = processes;
                    break;
            }
        }

        return new(limited, notices);
    }
}
