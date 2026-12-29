using System.Text;

namespace WinMessages.Core;

/// <summary>Tipo de red de Windows. Cada uno tiene su propio interruptor del cortafuegos.</summary>
public sealed record FirewallProfile(string Name, bool IsActive, bool IsOn);

/// <summary>Regla creada con WinMessages.</summary>
public sealed record OwnRule(string Name, RuleRequest Request, bool IsEnabled);

/// <summary>Regla de entrada activa que bloquea, de cualquier origen.</summary>
/// <param name="Protocol">Número: 6 es TCP, 17 es UDP y 256, todos.</param>
/// <param name="Ports">Como los da Windows; <c>*</c> o vacío son todos.</param>
public sealed record BlockRule(string Name, string Program, int Protocol, string Ports);

/// <param name="IsManaged">Una directiva de la organización decide, y los cambios de aquí pueden no tener efecto.</param>
public sealed record FirewallSnapshot(
    DateTime Time, IReadOnlyList<FirewallProfile> Profiles, IReadOnlyList<OwnRule> Rules, IReadOnlyList<BlockRule> Blocks, bool IsManaged = false)
{
    /// <summary>Puertos abiertos, o <c>null</c> si no se han podido leer.</summary>
    public IReadOnlyList<OpenPort>? Ports { get; init; }

    /// <summary>Apagado en la red en la que está ahora el equipo.</summary>
    public bool IsUnprotected => Profiles.Any(profile => profile is { IsActive: true, IsOn: false });

    public bool IsAllOn => Profiles.All(profile => profile.IsOn);
}

public sealed record RuleRow(OwnRule Rule)
{
    public string Action => Rule.Request.Allows ? Tr("Permitir") : Tr("Bloquear");

    public string Protocol => Rule.Request.Protocol;

    public string Ports => Rule.Request.Ports;

    public string Program => Rule.Request.Program.Length == 0 ? Tr("(cualquiera)") : Rule.Request.Program;

    public string Scope => FirewallReport.DescribeScope(Rule.Request);

    public string State => Rule.IsEnabled ? Tr("Activa") : Tr("Desactivada");
}

/// <summary>Textos del cortafuegos.</summary>
public static class FirewallReport
{
    public static string TurnOffQuestion =>
        Tr("Vas a apagar el cortafuegos de Windows en todas las redes: domésticas, públicas y de empresa.\n\n"
        + "Otros equipos de tu red podrán intentar conectarse a cualquier puerto abierto de este. Todas las reglas dejan de aplicarse, también las que bloquean.\n\n"
        + "Seguirá apagado hasta que lo enciendas, aunque cierres WinMessages o reinicies.\n\n¿Lo apago?");

    public static string TurnOnQuestion => Tr("Vas a encender el cortafuegos de Windows en todas las redes. Las reglas vuelven a aplicarse.\n\n¿Lo enciendo?");

    public static string DescribeScope(RuleRequest rule) => rule.IsLocalOnly ? Tr("Equipos de tu red local") : Tr("Cualquier equipo");

    public static string DescribeState(FirewallSnapshot snapshot) =>
        string.Join(" · ", snapshot.Profiles.Select(profile => $"{profile.Name}: {(profile.IsOn ? Tr("encendido") : Tr("APAGADO"))}{(profile.IsActive ? Tr(" (la que usas ahora)") : "")}"));

    /// <summary>Lo que se va a crear, con sus consecuencias, para confirmarlo.</summary>
    public static string Ask(RuleRequest rule, FirewallSnapshot? snapshot)
    {
        var text = new StringBuilder()
            .AppendLine(rule.Allows ? Tr("Vas a PERMITIR que se conecten a este equipo:") : Tr("Vas a BLOQUEAR las conexiones que lleguen a este equipo:"))
            .AppendLine()
            .AppendLine(Tr($"Protocolo y puertos: {rule.Protocol} {rule.Ports}"))
            .AppendLine(Tr($"Programa: {(rule.Program.Length == 0 ? Tr("cualquiera") : rule.Program)}"))
            .AppendLine($"{(rule.Allows ? Tr("Quién podrá conectarse") : Tr("A quién se bloquea"))}: {DescribeScope(rule).ToLowerInvariant()}")
            .AppendLine(Tr("Redes: todas, en casa y fuera"))
            .AppendLine();
        foreach (var note in GetNotes(rule, snapshot))
        {
            text.AppendLine($"• {note}");
        }

        return text.AppendLine().Append(Tr("Windows pedirá permiso de administrador. ¿Creo la regla?")).ToString();
    }

    public static IReadOnlyList<string> GetNotes(RuleRequest rule, FirewallSnapshot? snapshot)
    {
        var notes = new List<string>();
        var ports = ProbeRunner.ParsePorts(rule.Ports);
        if (rule.Allows)
        {
            if (!rule.IsLocalOnly)
            {
                notes.Add(Tr("Cualquier equipo podrá intentarlo, también desde internet si tu router deja pasar ese puerto."));
            }

            if (rule.Program.Length == 0)
            {
                notes.Add(Tr("Vale para cualquier programa que use ese puerto, ahora o más adelante."));
            }

            var blocks = snapshot?.Blocks.Where(block => Overlaps(block, rule, ports)).Select(block => block.Name).Distinct().ToList() ?? [];
            if (blocks.Count > 0)
            {
                notes.Add(Tr($"Ya hay una regla que bloquea y tiene prioridad, así que esta puede no servir: {LineFormatter.ToSingleLine(string.Join(", ", blocks.Take(3)))}{(blocks.Count > 3 ? "…" : "")}."));
            }

            notes.Add(Tr("No abre el puerto en el router."));
        }
        else
        {
            notes.AddRange(ports.Select(port => DescribeLoss(rule.IsTcp, port)).OfType<string>().Distinct());
            if (rule.IsLocalOnly)
            {
                notes.Add(Tr("Solo se bloquea a los equipos de tu red. Los de fuera siguen como estaban."));
            }

            notes.Add(Tr("No afecta a las conexiones que salen de este equipo."));
        }

        if (snapshot?.IsUnprotected == true)
        {
            notes.Add(Tr("El cortafuegos está apagado: la regla no tendrá efecto hasta que lo enciendas."));
        }

        return notes;
    }

    /// <param name="code"><c>null</c> si el usuario no ha dado el permiso.</param>
    public static string DescribeResult(int? code) => code switch
    {
        null => Tr("No se ha dado el permiso: no se ha cambiado nada."),
        FirewallResult.Done => Tr("Hecho."),
        FirewallResult.Invalid => Tr("La orden no es válida: no se ha cambiado nada."),
        FirewallResult.NotFound => Tr("Esa regla ya no existe. Pulsa Actualizar para ver las que hay."),
        FirewallResult.NotElevated => Tr("Windows no ha dado permisos de administrador: no se ha cambiado nada."),
        FirewallResult.NoProgram => Tr("No se encuentra ese programa: no se ha creado la regla."),
        _ => Tr($"Windows no ha hecho el cambio (error 0x{code:X8})."),
    };

    // Solo lo que se rompe con una regla de entrada.
    private static string? DescribeLoss(bool isTcp, int port) => (isTcp, port) switch
    {
        (true, 445 or 139) or (false, 137 or 138) => Tr("Otros equipos dejarán de ver las carpetas e impresoras que compartes."),
        (_, 3389) => Tr("No podrás entrar en este equipo por Escritorio remoto."),
        (true, 135) => Tr("La administración remota de este equipo dejará de funcionar."),
        (false, 68 or 546) => Tr("ATENCIÓN: este equipo puede quedarse sin dirección IP y sin red."),
        (false, 5353 or 5355 or 1900 or 3702) => Tr("Este equipo puede dejar de encontrar impresoras, televisores y otros dispositivos de la red."),
        _ => null,
    };

    private static bool Overlaps(BlockRule block, RuleRequest rule, IReadOnlyList<int> ports)
    {
        if (block.Protocol != 256 && block.Protocol != (rule.IsTcp ? 6 : 17))
        {
            return false;
        }

        if (block.Program.Length > 0 && rule.Program.Length > 0 && !block.Program.Equals(rule.Program, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return block.Ports is "" or "*" || RuleRequest.Contains(block.Ports, ports);
    }
}
