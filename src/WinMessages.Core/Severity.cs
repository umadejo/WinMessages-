namespace WinMessages.Core;

/// <summary>Severidad que se muestra y por la que se filtra.</summary>
public enum Severity
{
    Crit,
    Error,
    Warn,
    Info,
    Debug,
}

public static class SeverityExtensions
{
    /// <summary>
    /// Severidad de un nivel de Windows. El 0 y los niveles propios de un proveedor cuentan como información.
    /// Los eventos de Security no traen nivel: una auditoría fallida cuenta al menos como aviso.
    /// </summary>
    public static Severity ToSeverity(this byte level, bool isAuditFailure = false) => level switch
    {
        1 => Severity.Crit,
        2 => Severity.Error,
        3 => Severity.Warn,
        _ when isAuditFailure => Severity.Warn,
        5 => Severity.Debug,
        _ => Severity.Info,
    };

    public static string ToLabel(this Severity severity) => severity.ToString().ToUpperInvariant();
}
