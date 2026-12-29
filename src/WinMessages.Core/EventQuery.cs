using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace WinMessages.Core;

/// <summary>Traduce un filtro al subconjunto de XPath que admite Event Log.</summary>
public static class EventQuery
{
    /// <summary>Windows rechaza la consulta si un mismo criterio tiene más de 23 valores.</summary>
    public const int MaxValues = 20;

    public static string Build(EventFilter filter)
    {
        var time = $"@SystemTime >= '{ToUtc(filter.Since)}'";
        if (filter.Until is { } until)
        {
            time += $" and @SystemTime <= '{ToUtc(until)}'";
        }

        List<string> conditions = [$"TimeCreated[{time}]"];

        if (filter.Levels.Count > 0)
        {
            conditions.Add(AnyOf(filter.Levels.Select(LevelCondition)));
        }

        if (filter.Providers.Count > 0)
        {
            conditions.Add($"Provider[{AnyOf(filter.Providers.Select(name => $"@Name={Quote(name)}"))}]");
        }

        if (filter.Ids.Count > 0)
        {
            conditions.Add(AnyOf(filter.Ids.Select(id => string.Create(CultureInfo.InvariantCulture, $"EventID={id}"))));
        }

        return $"*[System[{string.Join(" and ", conditions)}]]";
    }

    /// <summary>Este XPath no tiene forma de escapar comillas: no se puede expresar un texto con los dos tipos.</summary>
    public static bool CanQuote(string value) => !(value.Contains('\'') && value.Contains('"'));

    private static string Quote(string value)
    {
        if (!CanQuote(value))
        {
            throw new ArgumentException(Tr("El valor mezcla comillas simples y dobles."), nameof(value));
        }

        return value.Contains('\'') ? $"\"{value}\"" : $"'{value}'";
    }

    /// <summary>Marca que pone Windows a las auditorías fallidas.</summary>
    public const long AuditFailure = (long)StandardEventKeywords.AuditFailure;

    // Debe incluir todo lo que SeverityExtensions.ToSeverity da a esa severidad. Puede traer de más, porque Windows
    // no admite excluir una marca: el origen descarta el resto con EventFilter.MatchesLevel.
    private static string LevelCondition(Severity severity) => severity switch
    {
        Severity.Crit => "Level=1",
        Severity.Error => "Level=2",
        Severity.Warn => string.Create(CultureInfo.InvariantCulture, $"Level=3 or band(Keywords,{AuditFailure})"),
        Severity.Debug => "Level=5",
        _ => "Level=0 or Level=4 or Level>5",
    };

    private static string AnyOf(IEnumerable<string> conditions) => $"({string.Join(" or ", conditions)})";

    private static string ToUtc(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
