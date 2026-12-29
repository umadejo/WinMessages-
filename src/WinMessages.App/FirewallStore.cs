using System.IO;
using System.Reflection;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee el cortafuegos de Windows.</summary>
public interface IFirewallReader
{
    FirewallSnapshot Read();
}

/// <summary>
/// Único archivo que habla con el cortafuegos de Windows, y el único que cambia algo del sistema, aprobado por el usuario.
/// Los cambios solo los hace la copia elevada del programa, tras confirmarlos, y de las reglas solo toca las de WinMessages.
/// </summary>
public sealed class FirewallStore : IFirewallReader
{
    // HNetCfg.FwPolicy2 y HNetCfg.FWRule, por su identificador: el nombre se podría desviar a otro componente.
    private const string PolicyClass = "E2B3C97F-6AE1-41AC-817A-F6F92166D7DD";
    private const string RuleClass = "2C5BC43E-3369-4C33-AB0C-BE9469677AF4";
    private const int Inbound = 1;
    private const int Block = 0;
    private const int Allow = 1;
    private const int Tcp = 6;
    private const int Udp = 17;
    private const int AllProfiles = int.MaxValue;
    private const string LocalSubnet = "LocalSubnet";
    private const string Everyone = "*";

    private static (int Id, string Name)[] Profiles => [(2, Tr("Privada")), (4, Tr("Pública")), (1, Tr("Empresa"))];

    public FirewallSnapshot Read()
    {
        dynamic policy = Create(PolicyClass);
        var active = (int)policy.CurrentProfileTypes;
        var own = new List<OwnRule>();
        var blocks = new List<BlockRule>();
        foreach (var rule in policy.Rules)
        {
            if ((int)rule.Direction != Inbound)
            {
                continue;
            }

            string name = (string?)rule.Name ?? "", program = (string?)rule.ApplicationName ?? "";
            var allows = (int)rule.Action == Allow;
            var protocol = (int)rule.Protocol;
            var isEnabled = (bool)rule.Enabled;
            if (!allows && isEnabled)
            {
                blocks.Add(new(name, program, protocol, (string?)rule.LocalPorts ?? ""));
            }

            if (FirewallCommand.IsOwn(name, (string?)rule.Grouping))
            {
                own.Add(new(
                    name,
                    new(allows, protocol == Tcp, LineFormatter.ToSingleLine((string?)rule.LocalPorts ?? ""), LineFormatter.ToSingleLine(program), (string?)rule.RemoteAddresses == LocalSubnet),
                    isEnabled));
            }
        }

        return new(
            DateTime.Now,
            [.. Profiles.Select(item => new FirewallProfile(item.Name, (active & item.Id) != 0, IsOn(policy, item.Id)))],
            [.. own.OrderBy(rule => rule.Name, StringComparer.Ordinal)],
            blocks,
            (int)policy.LocalPolicyModifyState != 0);
    }

    /// <summary>Hace un solo cambio y devuelve un código de <see cref="FirewallResult"/> o el error de Windows. Solo en la copia elevada.</summary>
    public static int Apply(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return FirewallResult.NotElevated;
        }

        try
        {
            var command = FirewallCommand.Parse(arguments);
            dynamic policy = Create(PolicyClass);
            return command.Action switch
            {
                FirewallAction.Add => Add(policy, command.Rule!),
                FirewallAction.TurnOn => Switch(policy, true),
                FirewallAction.TurnOff => Switch(policy, false),
                _ => Change(policy, command),
            };
        }
        catch (FormatException)
        {
            return FirewallResult.Invalid;
        }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            return error.InnerException.HResult;
        }
        catch (Exception error)
        {
            return error.HResult;
        }
    }

    /// <summary>Prepara la regla en memoria. No cambia nada hasta añadirla.</summary>
    private static object Build(RuleRequest request)
    {
        dynamic rule = Create(RuleClass);
        rule.Name = FirewallCommand.CreateName(request);
        rule.Description = "Creada con WinMessages.";
        rule.Grouping = FirewallCommand.Group;
        rule.Direction = Inbound;
        rule.Action = request.Allows ? Allow : Block;
        rule.Protocol = request.IsTcp ? Tcp : Udp;
        rule.LocalPorts = request.Ports;
        rule.RemoteAddresses = request.IsLocalOnly ? LocalSubnet : Everyone;
        rule.Profiles = AllProfiles;
        if (request.Program.Length > 0)
        {
            rule.ApplicationName = request.Program;
        }

        rule.Enabled = true;
        return rule;
    }

    /// <summary>Enciende o apaga el cortafuegos en un tipo de red.</summary>
    private static void SetOn(object policy, int profile, bool isOn) =>
        policy.GetType().InvokeMember("FirewallEnabled", BindingFlags.SetProperty, null, policy, [profile, isOn]);

    private static bool IsOn(object policy, int profile) =>
        (bool)policy.GetType().InvokeMember("FirewallEnabled", BindingFlags.GetProperty, null, policy, [profile])!;

    private static object Create(string id) =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(id), throwOnError: true)!)!;

    private static int Add(dynamic policy, RuleRequest request)
    {
        if (request.Program.Length > 0 && !File.Exists(request.Program))
        {
            return FirewallResult.NoProgram;
        }

        policy.Rules.Add((dynamic)Build(request));
        return FirewallResult.Done;
    }

    private static int Switch(object policy, bool isOn)
    {
        foreach (var (id, _) in Profiles)
        {
            SetOn(policy, id, isOn);
        }

        return FirewallResult.Done;
    }

    private static int Change(dynamic policy, FirewallCommand command)
    {
        // Windows quita por el nombre: tiene que ser una sola regla y del grupo de WinMessages.
        dynamic? found = null;
        foreach (var rule in policy.Rules)
        {
            if (!string.Equals((string?)rule.Name, command.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found is not null || !FirewallCommand.IsOwn((string?)rule.Name, (string?)rule.Grouping))
            {
                return FirewallResult.Invalid;
            }

            found = rule;
        }

        if (found is null)
        {
            return FirewallResult.NotFound;
        }

        if (command.Action == FirewallAction.Remove)
        {
            policy.Rules.Remove(command.Name);
        }
        else
        {
            found.Enabled = command.Action == FirewallAction.Enable;
        }

        return FirewallResult.Done;
    }
}
