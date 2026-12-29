using WinMessages.Core;

namespace WinMessages.App;

public sealed record FirewallChoice(string Label, bool Value);

/// <summary>Reglas y estado del cortafuegos. La ventana nunca cambia nada: lo pide a una copia elevada, tras confirmarlo.</summary>
public sealed class FirewallPanel : SnapshotPanel<FirewallSnapshot>, IInputWarning
{
    private readonly IAdminTask admin;
    private FirewallChoice action;
    private FirewallChoice protocol;
    private FirewallChoice scope;
    private RuleRow? selectedRow;
    private string portsText = "";
    private string program = "";
    private string message = "";
    private string inputWarning = "";
    private bool isBusy;
    private bool isRebuilding;
    private OpenPort? selectedPort;
    private bool showsOnlyUsed;

    public FirewallPanel(IFirewallReader reader, IConnectionReader connections, IAdminTask admin) : base(() => Read(reader, connections), snapshot => snapshot.Time, Tr("el cortafuegos"))
    {
        this.admin = admin;
        action = Actions[0];
        protocol = Protocols[0];
        scope = Scopes[0];
        CreateCommand = new Command(() => _ = CreateAsync(), () => !isBusy);
        ToggleCommand = new Command(() => _ = ToggleAsync(), () => !isBusy && SelectedRow is not null);
        RemoveCommand = new Command(() => _ = RemoveAsync(), () => !isBusy && SelectedRow is not null);
        SwitchCommand = new Command(() => _ = SwitchAsync(), () => !isBusy && Snapshot is not null);
    }

    /// <summary>Se está haciendo un cambio en Windows.</summary>
    public bool IsBusy => isBusy;

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public IReadOnlyList<FirewallChoice> Actions { get; } = [new(Tr("Bloquear"), false), new(Tr("Permitir"), true)];

    public IReadOnlyList<FirewallChoice> Protocols { get; } = [new("TCP", true), new("UDP", false)];

    public IReadOnlyList<FirewallChoice> Scopes { get; } = [new(Tr("Equipos de tu red local"), true), new(Tr("Cualquier equipo"), false)];

    public Command CreateCommand { get; }

    /// <summary>Activa o desactiva la regla elegida.</summary>
    public Command ToggleCommand { get; }

    public Command RemoveCommand { get; }

    /// <summary>Enciende o apaga el cortafuegos entero.</summary>
    public Command SwitchCommand { get; }

    public FirewallChoice Action
    {
        get => action;
        set => Set(ref action, value);
    }

    public FirewallChoice Protocol
    {
        get => protocol;
        set => Set(ref protocol, value);
    }

    public FirewallChoice Scope
    {
        get => scope;
        set => Set(ref scope, value);
    }

    public string PortsText
    {
        get => portsText;
        set => Set(ref portsText, value);
    }

    public string Program
    {
        get => program;
        set => Set(ref program, value);
    }

    public string InputWarning
    {
        get => inputWarning;
        set => Set(ref inputWarning, value);
    }

    /// <summary>Resultado del último cambio, o por qué no se puede hacer.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    /// <summary>Puertos abiertos. Al elegir uno se rellena la regla, sin crear nada.</summary>
    public RowList<OpenPort> Ports { get; } = new([]);

    public OpenPort? SelectedPort
    {
        get => selectedPort;
        set
        {
            if (!isRebuilding)
            {
                Set(ref selectedPort, value);
                if (value is not null)
                {
                    Fill(value.Port, value.IsTcp, value.Path);
                    Message = value.IsLocal
                        ? Tr("Ese puerto solo admite conexiones de este mismo equipo: no necesita ninguna regla.")
                        : Tr("Elige Bloquear o Permitir y pulsa Crear regla. Todavía no se ha cambiado nada.") + DescribeMissing(value.Path);
                }
            }
        }
    }

    /// <summary>Ver solo los puertos con alguna conexión en curso.</summary>
    public bool ShowsOnlyUsed
    {
        get => showsOnlyUsed;
        set
        {
            Set(ref showsOnlyUsed, value);
            BuildPorts();
        }
    }

    public string PortsEmpty => Snapshot is null || Ports.Count > 0 ? ""
        : Snapshot.Ports is null ? Tr("No se han podido leer los puertos de este equipo.")
        : showsOnlyUsed ? Tr("Ningún puerto abierto tiene conexiones ahora. Las que salen de este equipo están en Conexiones.")
        : Tr("No hay puertos abiertos.");

    /// <remarks>Es siempre la misma lista, para que la ventana conserve el orden por columnas.</remarks>
    public RowList<RuleRow> Rows { get; } = new([]);

    public RuleRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            // Al cambiar las filas, la lista quita la elección, que decide Show.
            if (!isRebuilding)
            {
                Set(ref selectedRow, value);
                Notify(nameof(ToggleLabel));
                RefreshButtons();
            }
        }
    }

    public string ToggleLabel => SelectedRow?.Rule.IsEnabled == false ? Tr("Activar regla") : Tr("Desactivar regla");

    public string SwitchLabel => Snapshot?.IsAllOn == false ? Tr("Encender cortafuegos…") : Tr("Apagar cortafuegos…");

    public string State => Snapshot is null ? "" : FirewallReport.DescribeState(Snapshot);

    /// <summary>El aviso se ve en toda la ventana mientras esté apagado.</summary>
    public bool IsUnprotected => Snapshot?.IsUnprotected == true;

    public string Notice => Snapshot?.IsManaged == true ? Tr("Una directiva de la organización controla el cortafuegos: los cambios de aquí pueden no tener efecto.") : "";

    public string Empty => HasReport && Rows.Count == 0 ? Tr("No hay reglas creadas con WinMessages.") : "";

    public override string Text => string.Join(Environment.NewLine, Rows.Select(row => string.Join('\t', row.Action, row.Protocol, row.Ports, row.Program, row.Scope, row.State)));

    /// <summary>Crea la regla para un puerto de la lista de conexiones, después de preguntar.</summary>
    public async Task CreateAsync(ConnectionRow row, bool allows)
    {
        if (isBusy)
        {
            return;
        }

        // Hace falta para avisar de las reglas que bloquean.
        await OpenAsync();
        Fill(row.LocalPortNumber, row.Connection.IsTcp, row.Path);
        Action = Actions.First(item => item.Value == allows);
        Scope = Scopes.First(item => item.Value == allows);
        await CreateAsync();
    }

    public async Task CreateAsync()
    {
        RuleRequest request;
        try
        {
            request = RuleRequest.Create(Action.Value, Protocol.Value, PortsText, Program, Scope.Value);
        }
        catch (FormatException error)
        {
            Message = error.Message;
            return;
        }

        if (Snapshot?.Rules.Any(rule => rule.IsEnabled && rule.Request == request) == true)
        {
            Message = Tr("Ya tienes una regla igual.");
            return;
        }

        await ApplyAsync(new(FirewallAction.Add, request), () => (Tr("Crear regla"), FirewallReport.Ask(request, Snapshot)), Tr("Regla creada."));
    }

    public async Task ToggleAsync()
    {
        if (SelectedRow is { } row)
        {
            var turnsOn = !row.Rule.IsEnabled;
            await ApplyAsync(
                new(turnsOn ? FirewallAction.Enable : FirewallAction.Disable, Name: row.Rule.Name),
                () => (turnsOn ? Tr("Activar regla") : Tr("Desactivar regla"),
                    $"{Describe(row)}\n\n{(turnsOn ? Tr("La regla vuelve a aplicarse. ¿La activo?") : Tr("La regla deja de aplicarse, pero se conserva. ¿La desactivo?"))}"),
                turnsOn ? Tr("Regla activada.") : Tr("Regla desactivada."));
        }
    }

    public async Task RemoveAsync()
    {
        if (SelectedRow is { } row)
        {
            await ApplyAsync(new(FirewallAction.Remove, Name: row.Rule.Name), () => (Tr("Borrar regla"), Tr($"{Describe(row)}\n\nEsta regla la creó WinMessages. Las demás no se tocan. ¿La borro?")), Tr("Regla borrada."));
        }
    }

    public async Task SwitchAsync()
    {
        if (Snapshot is { } current)
        {
            var turnsOn = !current.IsAllOn;
            await ApplyAsync(
                new(turnsOn ? FirewallAction.TurnOn : FirewallAction.TurnOff),
                () => (turnsOn ? Tr("Encender cortafuegos") : Tr("Apagar cortafuegos"),
                    turnsOn ? FirewallReport.TurnOnQuestion : FirewallReport.TurnOffQuestion),
                turnsOn ? Tr("Cortafuegos encendido.") : Tr("Cortafuegos apagado."),
                next => next.IsAllOn == turnsOn);
        }
    }

    protected override string Show(FirewallSnapshot next, FirewallSnapshot? previous)
    {
        var chosen = selectedRow?.Rule.Name;
        isRebuilding = true;
        Rows.Replace(next.Rules.Select(rule => new RuleRow(rule)));
        isRebuilding = false;
        SelectedRow = chosen is null ? null : Rows.FirstOrDefault(row => row.Rule.Name == chosen);
        BuildPorts(next);
        return Tr($" · {next.Rules.Count switch { 0 => Tr("Ninguna regla"), 1 => Tr("1 regla"), var count => Tr($"{count} reglas") }} de WinMessages");
    }

    private static FirewallSnapshot Read(IFirewallReader reader, IConnectionReader connections)
    {
        var snapshot = reader.Read();
        try
        {
            return snapshot with { Ports = OpenPort.Create(connections.Read(), snapshot.Rules) };
        }
        catch (Exception)
        {
            // Sin la lista de puertos, las reglas se pueden manejar igual.
            return snapshot;
        }
    }

    private static string DescribeMissing(string path) =>
        path.Length == 0 ? Tr(" Windows no da la ruta de ese programa, así que valdrá para cualquiera que use el puerto.") : "";

    private void Fill(int port, bool isTcp, string path)
    {
        Protocol = Protocols.First(item => item.Value == isTcp);
        PortsText = $"{port}";
        Program = path;
        InputWarning = "";
    }

    private void BuildPorts(FirewallSnapshot? next = null)
    {
        var chosen = selectedPort;
        isRebuilding = true;
        Ports.Replace(((next ?? Snapshot)?.Ports ?? []).Where(port => !showsOnlyUsed || port.InUse > 0));
        isRebuilding = false;

        // Se conserva la fila sin volver a rellenar la regla, que el usuario puede haber cambiado.
        Set(ref selectedPort, chosen is null ? null : Ports.FirstOrDefault(port => (port.Port, port.IsTcp, port.Path, port.Program) == (chosen.Port, chosen.IsTcp, chosen.Path, chosen.Program)), nameof(SelectedPort));
        Notify(nameof(PortsEmpty));
    }

    private static string Describe(RuleRow row) =>
        Tr($"{row.Action} {row.Protocol} {row.Ports}\nPrograma: {row.Program}\n{row.Scope}");

    /// <param name="check">Comprueba en la toma nueva que Windows ha aplicado el cambio.</param>
    private async Task ApplyAsync(FirewallCommand command, Func<(string Title, string Text)> question, string done, Func<FirewallSnapshot, bool>? check = null)
    {
        // Si dice que no, que no quede el resultado de un cambio anterior.
        Message = "";
        var (title, text) = Languages.Official(question);
        if (isBusy || !Confirm(title, text))
        {
            return;
        }

        SetBusy(true);
        Message = Tr("Esperando a Windows…");
        try
        {
            var code = await admin.RunAsync(command.ToArguments());
            if (code is not null)
            {
                // Una lectura empezada antes del cambio no lo enseñaría.
                if (IsReading)
                {
                    await RefreshAsync();
                }

                await RefreshAsync();
            }

            Message = code != FirewallResult.Done ? FirewallReport.DescribeResult(code)
                : check is null || (Snapshot is { } next && check(next)) ? done
                : Tr("Windows no ha aplicado el cambio. Puede que lo controle una directiva de la organización o un antivirus.");
        }
        catch (Exception error)
        {
            Message = Tr($"No se puede pedir el cambio ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }

    protected override void RefreshButtons()
    {
        CreateCommand.Refresh();
        ToggleCommand.Refresh();
        RemoveCommand.Refresh();
        SwitchCommand.Refresh();
    }
}
