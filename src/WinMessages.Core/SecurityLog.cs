namespace WinMessages.Core;

/// <summary>Registro Security: exige permisos y contiene los datos más delicados.</summary>
public static class SecurityLog
{
    public const string Channel = "Security";

    public static string ExportWarning =>
        Tr("Incluye eventos de Security, con usuarios, equipos y direcciones. Revisa el archivo antes de compartirlo.");

    public static bool IsSecurity(string channel) => channel.Equals(Channel, StringComparison.OrdinalIgnoreCase);

    public static bool IsDenied(ChannelFailure failure) => failure.IsAccessDenied && IsSecurity(failure.Channel);

    public static bool IsIncluded(IEnumerable<EventEntry> events) => events.Any(entry => IsSecurity(entry.Channel));
}
