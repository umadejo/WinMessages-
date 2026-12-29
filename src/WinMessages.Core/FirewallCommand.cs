using System.Globalization;

namespace WinMessages.Core;

/// <summary>Regla de entrada: quién puede conectarse a este equipo.</summary>
/// <param name="Ports">En forma normal: <c>80,443,8000-8005</c>.</param>
/// <param name="Program">Ruta completa, o vacío para cualquier programa.</param>
/// <param name="IsLocalOnly">Solo afecta a los equipos de la red local.</param>
public sealed record RuleRequest(bool Allows, bool IsTcp, string Ports, string Program, bool IsLocalOnly)
{
    private const int MaxPath = 260;

    public string Protocol => IsTcp ? "TCP" : "UDP";

    /// <param name="program">Ruta, o vacío si no se conoce.</param>
    public bool Covers(int port, bool isTcp, string program) =>
        isTcp == IsTcp && (Program.Length == 0 || Program.Equals(program, StringComparison.OrdinalIgnoreCase)) && Contains(Ports, [port]);

    /// <param name="ports">Lista de Windows, como <c>80,8000-8005</c>. Puede llevar también nombres, que no cuentan.</param>
    internal static bool Contains(string ports, IReadOnlyList<int> wanted) => ports.Split(',').Any(part =>
        part.Split('-') is var ends && int.TryParse(ends[0], out var first) && int.TryParse(ends[^1], out var last) && wanted.Any(port => port >= first && port <= last));

    /// <summary>Comprueba lo escrito. Lanza <see cref="FormatException"/> con el texto para el usuario.</summary>
    public static RuleRequest Create(bool allows, bool isTcp, string ports, string program, bool isLocalOnly)
    {
        program = program.Trim().Trim('"');

        // Windows cambia lo que va entre % por el valor de una variable: la regla sería para otro programa.
        if (program.Length > 0 && (program.Length > MaxPath || !Path.IsPathFullyQualified(program) || program.StartsWith(@"\\", StringComparison.Ordinal)
            || program.Any(letter => IsHidden(letter) || letter is '"' or '%' or '*' or '?' or '|' or '<' or '>')
            || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            throw new FormatException(Tr("Programa: escribe la ruta completa de un .exe de este equipo, como C:\\Programas\\juego.exe, o déjalo vacío."));
        }

        return new(allows, isTcp, Compact(ProbeRunner.ParsePorts(ports)), program, isLocalOnly);
    }

    // Los de formato no se ven y pueden invertir el texto: la confirmación enseñaría otra ruta.
    internal static bool IsHidden(char letter) => char.IsControl(letter) || char.GetUnicodeCategory(letter) == UnicodeCategory.Format;

    private static string Compact(IReadOnlyList<int> ports)
    {
        var parts = new List<string>();
        for (var index = 0; index < ports.Count; index++)
        {
            var first = ports[index];
            while (index + 1 < ports.Count && ports[index + 1] == ports[index] + 1)
            {
                index++;
            }

            parts.Add(first == ports[index] ? $"{first}" : $"{first}-{ports[index]}");
        }

        return string.Join(',', parts);
    }
}

public enum FirewallAction
{
    Add,
    Enable,
    Disable,
    Remove,

    /// <summary>Encender el cortafuegos entero.</summary>
    TurnOn,
    TurnOff,
}

/// <summary>Cambio que hace la copia elevada del programa. Viaja como argumentos y se comprueba de nuevo al llegar.</summary>
/// <param name="Rule">Solo al añadir.</param>
/// <param name="Name">Solo al activar, desactivar o quitar una regla.</param>
public sealed record FirewallCommand(FirewallAction Action, RuleRequest? Rule = null, string Name = "")
{
    /// <summary>Primer argumento, que distingue la copia elevada de la ventana normal.</summary>
    public const string Switch = "--firewall";

    /// <summary>Grupo de las reglas propias. Las demás no se tocan nunca.</summary>
    public const string Group = "WinMessages";

    private const string NamePrefix = Group + ": ";
    private const int MaxName = 200;

    public static bool IsOwn(string? name, string? group) =>
        group == Group && name is { Length: <= MaxName } && name.StartsWith(NamePrefix, StringComparison.Ordinal) && !name.Any(RuleRequest.IsHidden);

    /// <summary>Windows quita las reglas por su nombre, así que no puede haber dos iguales.</summary>
    public static string CreateName(RuleRequest rule) =>
        $"{NamePrefix}{(rule.Allows ? "permitir" : "bloquear")} {rule.Protocol} {rule.Ports} ({Guid.NewGuid():N})";

    public IReadOnlyList<string> ToArguments() => Action switch
    {
        FirewallAction.Add => [Switch, $"{Action}", Rule!.Allows ? "allow" : "block", Rule.IsTcp ? "tcp" : "udp", Rule.Ports, Rule.IsLocalOnly ? "lan" : "any", Rule.Program],
        FirewallAction.TurnOn or FirewallAction.TurnOff => [Switch, $"{Action}"],
        _ => [Switch, $"{Action}", Name],
    };

    /// <summary>Lanza <see cref="FormatException"/> con cualquier cosa que no haya podido escribir <see cref="ToArguments"/>.</summary>
    public static FirewallCommand Parse(IReadOnlyList<string> arguments)
    {
        var command = arguments switch
        {
            [Switch, nameof(FirewallAction.Add), "allow" or "block", "tcp" or "udp", var ports, "lan" or "any", var program] =>
                new(FirewallAction.Add, RuleRequest.Create(arguments[2] == "allow", arguments[3] == "tcp", ports, program, arguments[5] == "lan")),
            [Switch, nameof(FirewallAction.Enable), var name] => new(FirewallAction.Enable, null, name),
            [Switch, nameof(FirewallAction.Disable), var name] => new(FirewallAction.Disable, null, name),
            [Switch, nameof(FirewallAction.Remove), var name] => new(FirewallAction.Remove, null, name),
            [Switch, nameof(FirewallAction.TurnOn)] => new(FirewallAction.TurnOn),
            [Switch, nameof(FirewallAction.TurnOff)] => new FirewallCommand(FirewallAction.TurnOff),
            _ => throw new FormatException("Orden desconocida."),
        };
        return command.Action is FirewallAction.Enable or FirewallAction.Disable or FirewallAction.Remove && !IsOwn(command.Name, Group)
            ? throw new FormatException("Esa regla no es de WinMessages.")
            : command;
    }
}

/// <summary>Resultado de la copia elevada, además de los errores de Windows, que son negativos.</summary>
public static class FirewallResult
{
    public const int Done = 0;
    public const int Invalid = 2;
    public const int NotFound = 3;
    public const int NotElevated = 4;
    public const int NoProgram = 5;
}
