using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>Con reglas inventadas: ninguna prueba cambia el cortafuegos.</summary>
public class FirewallTests
{
    private const string Game = @"C:\Programas\juego ñ.exe";
    private static readonly RuleRequest Rule = RuleRequest.Create(false, true, "8080", Game, false);

    [Theory]
    [InlineData("80", "80")]
    [InlineData(" 443, 80 ", "80,443")]
    [InlineData("8000-8005,80,81", "80-81,8000-8005")]
    [InlineData("5,3,4,4", "3-5")]
    public void Request_NormalisesPorts(string text, string expected) => Assert.Equal(expected, RuleRequest.Create(true, true, text, "", true).Ports);

    [Theory]
    [InlineData("", "")]
    [InlineData("0", "")]
    [InlineData("70000", "")]
    [InlineData("*", "")]
    [InlineData("1-65535", "")]
    [InlineData("80", "juego.exe")]
    [InlineData("80", @"\Programas\juego.exe")]
    [InlineData("80", @"\\equipo\carpeta\juego.exe")]
    [InlineData("80", @"C:\%TEMP%\juego.exe")]
    [InlineData("80", "C:\\a\nb.exe")]
    [InlineData("80", "C:\\a\" --otra.exe")]
    [InlineData("80", @"C:\Programas\*.exe")]
    [InlineData("80", @"C:\Programas\nota.txt")]
    [InlineData("80", "System")]
    [InlineData("80", "C:\\a\u202Eexe.b.exe")]
    public void Request_RejectsWhatIsNotARule(string ports, string program) =>
        Assert.Throws<FormatException>(() => RuleRequest.Create(true, true, ports, program, true));

    [Fact]
    public void Command_ArrivesAsItWasSent()
    {
        var name = FirewallCommand.CreateName(Rule);
        Assert.True(FirewallCommand.IsOwn(name, FirewallCommand.Group));
        Assert.NotEqual(name, FirewallCommand.CreateName(Rule));
        FirewallCommand[] commands =
        [
            new(FirewallAction.Add, Rule), new(FirewallAction.Add, RuleRequest.Create(true, false, "53,5000-5010", "", true)),
            new(FirewallAction.Enable, null, name), new(FirewallAction.Disable, null, name), new(FirewallAction.Remove, null, name),
            new(FirewallAction.TurnOn), new(FirewallAction.TurnOff),
        ];
        Assert.All(commands, command => Assert.Equal(command, FirewallCommand.Parse(command.ToArguments())));
        Assert.Equal(Enum.GetValues<FirewallAction>().Length, commands.Select(command => command.Action).Distinct().Count());
    }

    [Theory]
    [InlineData("--firewall")]
    [InlineData("--firewall|Reset")]
    [InlineData("--firewall|TurnOff|x")]
    [InlineData("--firewall|turnoff")]
    [InlineData("--firewall|Remove|Escritorio remoto")]
    [InlineData("--firewall|Remove|")]
    [InlineData("--firewall|Remove|WinMessages")]
    [InlineData("--firewall|Disable|winmessages: x")]
    [InlineData("--firewall|Add|allow|tcp|*|any|")]
    [InlineData("--firewall|Add|allow|icmp|80|any|")]
    [InlineData("--firewall|Add|allow|tcp|80|todos|")]
    [InlineData("--firewall|Add|allow|tcp|80|any")]
    [InlineData("otra|TurnOff")]
    public void Command_RejectsAnythingElse(string arguments) =>
        Assert.Throws<FormatException>(() => FirewallCommand.Parse(arguments.Split('|')));

    [Theory]
    [InlineData("WinMessages: x", "WinMessages", true)]
    [InlineData("WinMessages: x", "Otro", false)]
    [InlineData("WinMessages: x", null, false)]
    [InlineData("Otra", "WinMessages", false)]
    [InlineData(null, "WinMessages", false)]
    public void OwnRules_NeedTheGroupAndTheName(string? name, string? group, bool expected) => Assert.Equal(expected, FirewallCommand.IsOwn(name, group));

    [Fact]
    public void Question_SaysWhatWillHappen()
    {
        var text = FirewallReport.Ask(Rule, Snapshot());
        Assert.Contains("BLOQUEAR", text);
        Assert.Contains("TCP 8080", text);
        Assert.Contains(Game, text);
        Assert.Contains("cualquier equipo", text);
        Assert.Contains("administrador", text);
        Assert.DoesNotContain("BLOQUEAR", FirewallReport.Ask(Rule with { Allows = true }, null));
    }

    [Theory]
    [InlineData(true, "445", "carpetas")]
    [InlineData(true, "440-450", "carpetas")]
    [InlineData(true, "3389", "Escritorio remoto")]
    [InlineData(false, "68", "ATENCIÓN")]
    [InlineData(false, "5353", "impresoras")]
    [InlineData(true, "68", null)]
    [InlineData(true, "8080", null)]
    public void Blocking_WarnsAboutWhatStopsWorking(bool isTcp, string ports, string? expected)
    {
        var notes = FirewallReport.GetNotes(RuleRequest.Create(false, isTcp, ports, "", false), Snapshot());
        Assert.Equal(expected is null ? 1 : 2, notes.Count);
        Assert.Contains(expected ?? "salen", string.Join(' ', notes));
    }

    [Theory]
    [InlineData(6, "*", Game, true)]
    [InlineData(256, "", "", true)]
    [InlineData(6, "8000-8100,9000", "", true)]
    [InlineData(6, "9000,8080", Game, true)]
    [InlineData(17, "*", Game, false)]
    [InlineData(6, "9000", Game, false)]
    [InlineData(6, "*", @"C:\otro.exe", false)]
    [InlineData(6, "RPC", Game, false)]
    public void Allowing_WarnsAboutRulesThatWin(int protocol, string ports, string program, bool expected)
    {
        var snapshot = Snapshot() with { Blocks = [new("Regla que bloquea", program.ToUpperInvariant(), protocol, ports)] };
        Assert.Equal(expected, FirewallReport.GetNotes(Rule with { Allows = true }, snapshot).Any(note => note.Contains("Regla que bloquea")));
    }

    [Fact]
    public void State_NamesEachNetworkAndTheOneInUse()
    {
        Assert.Contains("Pública: APAGADO (la que usas ahora)", FirewallReport.DescribeState(Snapshot(isOn: false)));
        Assert.True(Snapshot(isOn: false).IsUnprotected);
        Assert.False(Snapshot().IsUnprotected);
        Assert.False(new FirewallSnapshot(DateTime.Now, [new("Privada", false, false), new("Pública", true, true)], [], []).IsUnprotected);
    }

    [Fact]
    public async Task Panel_ChangesNothingWithoutAYes()
    {
        var windows = new FakeWindows();
        var panel = await Open(windows);
        panel.PortsText = "8080";
        await panel.CreateAsync();
        await panel.SwitchAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        await panel.RemoveAsync();
        Assert.Empty(windows.Sent);

        panel.Confirm = (_, _) => true;
        panel.PortsText = "";
        await panel.CreateAsync();
        Assert.Empty(windows.Sent);
        Assert.Contains("Puertos", panel.Message);
    }

    [Fact]
    public async Task Panel_SendsTheRuleTheUserSaw()
    {
        var windows = new FakeWindows();
        var panel = await Open(windows);
        var question = "";
        panel.Confirm = (_, text) => (question = text).Length > 0;
        panel.Action = panel.Actions[1];
        panel.Protocol = panel.Protocols[1];
        panel.PortsText = "9000";
        panel.Program = $"\"{Game}\"";
        await panel.CreateAsync();
        Assert.Equal(new(FirewallAction.Add, new(true, false, "9000", Game, true)), FirewallCommand.Parse(windows.Sent.Single()));
        Assert.Contains("UDP 9000", question);
        Assert.Contains("Regla creada", panel.Message);
        Assert.Equal(2, windows.Reads);

        // La misma otra vez no se crea.
        windows.Next = Snapshot() with { Rules = [new("WinMessages: x", new(true, false, "9000", Game, true), true)] };
        await panel.RefreshAsync();
        await panel.CreateAsync();
        Assert.Single(windows.Sent);
        Assert.Contains("regla igual", panel.Message);
    }

    [Fact]
    public async Task Panel_TogglesAndRemovesOnlyTheChosenRule()
    {
        var windows = new FakeWindows();
        var panel = await Open(windows);
        panel.Confirm = (_, _) => true;
        Assert.False(panel.RemoveCommand.CanExecute(null));
        panel.SelectedRow = panel.Rows[0];
        Assert.Equal("Desactivar regla", panel.ToggleLabel);
        await panel.ToggleAsync();
        Assert.Equal(["--firewall", "Disable", panel.Rows[0].Rule.Name], windows.Sent[0]);
        Assert.NotNull(panel.SelectedRow);
        await panel.RemoveAsync();
        Assert.Equal("Remove", windows.Sent[1][1]);
    }

    [Theory]
    [InlineData(null, "No se ha dado el permiso")]
    [InlineData(FirewallResult.NotFound, "ya no existe")]
    [InlineData(FirewallResult.NoProgram, "No se encuentra")]
    [InlineData(unchecked((int)0x80070005), "0x80070005")]
    public async Task Panel_SaysWhenItWasNotDone(int? code, string expected)
    {
        var windows = new FakeWindows { Code = code };
        var panel = await Open(windows);
        panel.Confirm = (_, _) => true;
        panel.PortsText = "8080";
        await panel.CreateAsync();
        Assert.Contains(expected, panel.Message);
        Assert.True(panel.CreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task Panel_SwitchesTheFirewallAndChecksIt()
    {
        var windows = new FakeWindows();
        var panel = await Open(windows);
        panel.Confirm = (_, _) => true;
        Assert.StartsWith("Apagar", panel.SwitchLabel);

        // Windows dice que sí, pero sigue encendido.
        await panel.SwitchAsync();
        Assert.Equal("TurnOff", windows.Sent[0][1]);
        Assert.Contains("no ha aplicado", panel.Message);
        Assert.False(panel.IsUnprotected);

        windows.Next = Snapshot(isOn: false);
        await panel.SwitchAsync();
        Assert.Contains("apagado", panel.Message);
        Assert.True(panel.IsUnprotected);
        Assert.StartsWith("Encender", panel.SwitchLabel);
        windows.Next = Snapshot();
        await panel.SwitchAsync();
        Assert.Equal("TurnOn", windows.Sent[2][1]);
        Assert.False(panel.IsUnprotected);
    }

    [Fact]
    public async Task Connections_CreateTheRuleOfTheChosenPort()
    {
        var windows = new FakeWindows();
        var firewall = new FirewallPanel(windows, windows, windows);
        var connections = new ConnectionPanel(windows);
        connections.RuleRequested += (row, allows) => _ = firewall.CreateAsync(row, allows);
        await connections.OpenAsync();
        Assert.False(connections.BlockCommand.CanExecute(null));

        // Ni uno que solo escucha a este equipo ni una conexión en curso.
        foreach (var row in connections.Rows.Where(row => row.LocalPortNumber is 1000 or 2000 || row.RemotePortNumber > 0))
        {
            connections.SelectedRow = row;
            Assert.False(connections.BlockCommand.CanExecute(null));
        }

        // Sin un sí no se crea nada, aunque la pestaña del cortafuegos no se haya abierto.
        var chosen = connections.SelectedRow = connections.Rows.Single(row => row.LocalPortNumber == 3000);
        Assert.True(connections.AllowCommand.CanExecute(null));
        await firewall.CreateAsync(chosen, true);
        Assert.Empty(windows.Sent);

        firewall.Confirm = (_, _) => true;
        await firewall.CreateAsync(chosen, true);
        await firewall.CreateAsync(chosen, false);
        Assert.Equal(
            [new(FirewallAction.Add, new(true, false, "3000", Game, true)), new(FirewallAction.Add, new(false, false, "3000", Game, false))],
            windows.Sent.Select(FirewallCommand.Parse));
    }

    [Fact]
    public void OpenPorts_JoinEntriesAndCountConnections()
    {
        var rules = new OwnRule[]
        {
            new("WinMessages: a", new(true, true, "4000-4001", "", true), true),
            new("WinMessages: b", new(false, true, "4000", Game.ToUpperInvariant(), false), true),
            new("WinMessages: c", new(false, false, "3000", "", false), false),
        };
        var ports = OpenPort.Create(((IConnectionReader)new FakeWindows()).Read(), rules);
        Assert.Equal([(1000, true), (3000, false), (4000, true), (4001, true)], ports.Select(port => (port.Port, port.IsTcp)));
        Assert.Equal([0, null, 2, 0], ports.Select(port => port.InUse));
        Assert.Equal([true, false, false, false], ports.Select(port => port.IsLocal));

        // Gana la que bloquea, y una desactivada no cuenta.
        Assert.Equal(["", "", "Bloqueado a todos", "Permitido a tu red"], ports.Select(port => port.Rule));
        Assert.Contains("en uso: 2 conexiones", ports[2].State);
        Assert.Contains("Solo para este equipo", ports[0].State);
        Assert.Equal("Abierto", ports[1].State);
    }

    [Fact]
    public async Task Panel_ChoosingAPortOnlyFillsTheRule()
    {
        var windows = new FakeWindows();
        var panel = await Open(windows);
        panel.Confirm = (_, _) => true;
        panel.SelectedPort = panel.Ports.Single(port => port.Port == 4000);
        Assert.Equal((true, "4000", Game), (panel.Protocol.Value, panel.PortsText, panel.Program));
        Assert.Empty(windows.Sent);

        // Actualizar conserva la fila y lo que el usuario ha escrito.
        panel.PortsText = "4000,4001";
        await panel.RefreshAsync();
        Assert.Equal((4000, "4000,4001"), (panel.SelectedPort?.Port, panel.PortsText));

        panel.ShowsOnlyUsed = true;
        Assert.Equal([4000], panel.Ports.Select(port => port.Port));
        panel.ShowsOnlyUsed = false;
        Assert.Equal(4, panel.Ports.Count);
        panel.SelectedPort = panel.Ports.Single(port => port.Port == 1000);
        Assert.Contains("no necesita", panel.Message);
    }

    [Fact]
    public async Task Panel_WorksWithoutTheListOfPorts()
    {
        var windows = new FakeWindows { PortsFail = true };
        var panel = await Open(windows);
        Assert.Single(panel.Rows);
        Assert.Contains("No se han podido leer", panel.PortsEmpty);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void RealReader_ReadsWithoutPermissions()
    {
        var snapshot = new FirewallStore().Read();
        Assert.Equal(3, snapshot.Profiles.Count);
        Assert.All(snapshot.Rules, rule => Assert.True(FirewallCommand.IsOwn(rule.Name, FirewallCommand.Group)));

        // Sin permisos no se intenta nada, ni con una orden que no existe.
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.Equal(FirewallResult.NotElevated, FirewallStore.Apply([FirewallCommand.Switch, "Nada"]));
        }
    }

    private static async Task<FirewallPanel> Open(FakeWindows windows)
    {
        var panel = new FirewallPanel(windows, windows, windows);
        await panel.OpenAsync();
        return panel;
    }

    private static FirewallSnapshot Snapshot(bool isOn = true) =>
        new(DateTime.Now, [new("Privada", false, isOn), new("Pública", true, isOn), new("Empresa", false, isOn)], [new("WinMessages: bloquear (1)", Rule with { Ports = "7000" }, true)], []);

    internal static async Task AskEverythingAsync(Func<string, string, bool> confirm)
    {
        var panel = await Open(new FakeWindows());
        panel.Confirm = confirm;
        panel.PortsText = "9000";
        await panel.CreateAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        await panel.RemoveAsync();
        await panel.SwitchAsync();
    }

    private sealed class FakeWindows : IFirewallReader, IAdminTask, IConnectionReader
    {
        public FirewallSnapshot Next { get; set; } = Snapshot();

        public int? Code { get; init; } = FirewallResult.Done;

        public int Reads { get; private set; }

        public List<IReadOnlyList<string>> Sent { get; } = [];

        public FirewallSnapshot Read()
        {
            Reads++;
            return Next;
        }

        public Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            Sent.Add(arguments);
            return Task.FromResult(Code);
        }

        public bool PortsFail { get; init; }

        ConnectionSnapshot IConnectionReader.Read() => PortsFail ? throw new InvalidOperationException("prueba") : new(
            DateTime.Now,
            [
                new(true, "127.0.0.1", 1000, "", 0, TcpState.Listening, 7),
                new(true, "192.0.2.1", 2000, "203.0.113.80", 443, TcpState.Established, 7),
                new(false, "0.0.0.0", 3000, "", 0, TcpState.None, 7),
                new(true, "0.0.0.0", 4000, "", 0, TcpState.Listening, 7),
                new(true, "::", 4000, "", 0, TcpState.Listening, 7),
                new(true, "192.0.2.1", 4000, "192.0.2.8", 50000, TcpState.Established, 7),
                new(true, "192.0.2.1", 4000, "192.0.2.9", 50000, TcpState.Established, 7),
                new(true, "::", 4001, "", 0, TcpState.Listening, 7),
            ],
            new Dictionary<int, ProcessDetail> { [7] = new("juego.exe", Game, []) });
    }
}
