using System.Globalization;

namespace WinMessages.Core;

/// <summary>Lo que lleva hoy un programa con aviso.</summary>
/// <param name="Used">Con su ventana delante.</param>
/// <param name="LastNotice">Lo que llevaba al salir el último aviso.</param>
/// <param name="IsMuted">El usuario ha pedido que no le avise más hoy.</param>
public sealed record ProgramTime(TimeSpan Used, TimeSpan? LastNotice, bool IsMuted);

/// <summary>El tiempo de un solo día, que es lo único que se guarda. El archivo lo puede haber cambiado otro programa: lo que no encaja se ignora.</summary>
public sealed record UsageDay(DateOnly Day, IReadOnlyDictionary<string, ProgramTime> Programs)
{
    private const string DayLine = "dia";
    private const string ProgramLine = "programa";
    private const string None = "-";
    private const int MaxSeconds = 24 * 60 * 60;

    public static UsageDay Create(DateOnly day) => new(day, new Dictionary<string, ProgramTime>(StringComparer.OrdinalIgnoreCase));

    public IReadOnlyList<string> Format() =>
    [
        string.Create(CultureInfo.InvariantCulture, $"{DayLine}\t{Day:yyyy-MM-dd}"),
        .. Programs.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Select(item => string.Join('\t', ProgramLine, Write(item.Value.Used), item.Value.LastNotice is { } last ? Write(last) : None, item.Value.IsMuted ? "1" : "0", item.Key)),
    ];

    /// <returns><c>null</c> si no dice de qué día es.</returns>
    public static UsageDay? Parse(IEnumerable<string> lines)
    {
        DateOnly? day = null;
        var programs = new Dictionary<string, ProgramTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Take(SavedQuotas.Max + 1))
        {
            switch (line.Split('\t'))
            {
                case [DayLine, var text] when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var found):
                    day = found;
                    break;
                case [ProgramLine, var used, var last, "0" or "1", var path] when Read(used) is { } time:
                    programs[path] = new(time, Read(last), line.Split('\t')[3] == "1");
                    break;
            }
        }

        return day is { } known ? new(known, programs) : null;
    }

    private static string Write(TimeSpan time) => ((int)time.TotalSeconds).ToString(CultureInfo.InvariantCulture);

    private static TimeSpan? Read(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds <= MaxSeconds ? TimeSpan.FromSeconds(seconds) : null;
}

/// <summary>Cuenta cuánto tiempo está delante cada programa con aviso, y dice cuándo toca avisar.</summary>
public sealed class UsageCounter(UsageDay start)
{
    /// <summary>Cada cuánto se repite el aviso, contando solo el tiempo de uso.</summary>
    public static readonly TimeSpan Repeat = TimeSpan.FromMinutes(30);

    // Más que esto entre dos revisiones es que el equipo ha estado suspendido: no se sabe qué pasó.
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(10);

    private Dictionary<string, ProgramTime> programs = new(start.Programs, StringComparer.OrdinalIgnoreCase);
    private DateOnly day = start.Day;
    private TimeSpan? previous;

    public UsageDay Current => new(day, new Dictionary<string, ProgramTime>(programs, programs.Comparer));

    /// <param name="clock">Un reloj que no cambia al ajustar la hora.</param>
    /// <param name="front">El programa que está delante, si se sabe.</param>
    /// <param name="quotas">Los que tienen aviso. De los demás no se guarda nada.</param>
    /// <returns>El programa del que hay que avisar ahora, o <c>null</c>.</returns>
    public string? Add(DateOnly today, TimeSpan clock, string? front, IReadOnlyDictionary<string, Quota> quotas)
    {
        var gap = previous is { } last ? clock - last : TimeSpan.Zero;
        previous = clock;
        if (today != day)
        {
            day = today;
            programs = new(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var path in programs.Keys.Where(path => quotas.GetValueOrDefault(path)?.Minutes is null).ToList())
        {
            programs.Remove(path);
        }

        if (front is null || quotas.GetValueOrDefault(front)?.Minutes is not { } minutes)
        {
            return null;
        }

        var time = programs.GetValueOrDefault(front) ?? new(TimeSpan.Zero, null, false);
        time = time with { Used = time.Used + (gap > TimeSpan.Zero && gap <= MaxGap ? gap : TimeSpan.Zero) };
        var limit = TimeSpan.FromMinutes(minutes);

        // Si el usuario ha subido los minutos después de un aviso, vuelve a contar hasta los nuevos.
        var isDue = !time.IsMuted && time.Used >= limit && (time.LastNotice is not { } noticed || noticed < limit || time.Used >= noticed + Repeat);
        programs[front] = isDue ? time with { LastNotice = time.Used } : time;
        return isDue ? front : null;
    }

    /// <summary>No avisa más de este programa hasta mañana.</summary>
    public void Mute(string path)
    {
        if (programs.TryGetValue(path, out var time))
        {
            programs[path] = time with { IsMuted = true };
        }
    }
}
