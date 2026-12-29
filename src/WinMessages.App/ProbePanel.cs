using System.Collections.ObjectModel;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

public sealed record ProbeOption(string Label, ProbeKind Kind, string Hint);

/// <summary>Estado de las pruebas de red. Nada se envía hasta que el usuario pulsa Probar.</summary>
public sealed class ProbePanel : Observable, IInputWarning
{
    private readonly INetworkProbe probe;
    private readonly ProbeRunner runner;
    private CancellationTokenSource? running;
    private ProbeOption option;
    private ObservableCollection<ProbeLine> lines = [];
    private string host = "";
    private string title = "";
    private string status = "";
    private string inputWarning = "";
    private ProbeLine? summary;

    public ProbePanel(INetworkProbe probe, bool isAllowed, TimeSpan? pause = null)
    {
        this.probe = probe;
        IsAllowed = isAllowed;
        runner = new ProbeRunner(probe, pause);
        option = Options[0];
        RunCommand = new Command(() => _ = RunAsync(), () => IsAllowed && !IsRunning);
        CancelCommand = new Command(() => running?.Cancel(), () => IsRunning);
        if (!isAllowed)
        {
            status = Tr("Como administrador el programa no envía nada a la red. Para hacer pruebas, abre WinMessages de la forma normal.");
        }
    }

    /// <summary>Falso en la ventana de administrador.</summary>
    public bool IsAllowed { get; }

    public IReadOnlyList<ProbeOption> Options { get; } =
    [
        new("Ping", ProbeKind.Ping, Tr("Mide cuántos paquetes se pierden y cuánto tarda la respuesta.")),
        new(Tr("Ruta (traceroute)"), ProbeKind.Route, Tr("Descubre por qué equipos pasan los paquetes hasta el destino, qué hace cada uno y hasta dónde llegan. Pregunta a tu DNS el nombre de cada uno. Puede tardar unos 15 segundos si hay tramos que no contestan.")),
        new(Tr("Tamaño máximo"), ProbeKind.MaxSize, Tr("Busca el paquete más grande que llega sin partirse. Sirve para comprobar los jumbo frames, que antes deben estar activados en tu adaptador.")),
        new(Tr("Puertos TCP"), ProbeKind.Tcp, Tr("Comprueba si se puede conectar con esos puertos del otro equipo, sin enviar datos.")),
        new(Tr("Puertos UDP"), ProbeKind.Udp, Tr("Envía un paquete a cada puerto y espera respuesta. Si no la hay, no se puede saber si está abierto.")),
        new(Tr("Conexión detallada (TCP)"), ProbeKind.Detail, Tr("Conecta con un puerto y explica cada paso y cada código, como nc -vvv. Escucha el saludo del servicio, sin enviarle datos.")),
    ];

    public ProbeOption Option
    {
        get => option;
        set
        {
            Set(ref option, value);
            Notify(nameof(UsesPorts));
            Notify(nameof(UsesCount));
            Notify(nameof(UsesOnePort));
        }
    }

    public bool UsesPorts => Option.Kind is ProbeKind.Tcp or ProbeKind.Udp;

    public bool UsesOnePort => Option.Kind is ProbeKind.Detail;

    public bool UsesCount => Option.Kind is ProbeKind.Ping;

    public string Host
    {
        get => host;
        set => Set(ref host, value);
    }

    public string PortsText { get; set; } = "80,443";

    public string OnePortText { get; set; } = "443";

    public string CountText { get; set; } = "10";

    /// <summary>Por qué no se ha admitido lo último que se ha intentado escribir.</summary>
    public string InputWarning
    {
        get => inputWarning;
        set => Set(ref inputWarning, value);
    }

    public Command RunCommand { get; }

    public Command CancelCommand { get; }

    public bool IsRunning => running is not null;

    public ObservableCollection<ProbeLine> Lines
    {
        get => lines;
        private set => Set(ref lines, value);
    }

    /// <summary>Qué se ha probado y contra quién.</summary>
    public string Title
    {
        get => title;
        private set => Set(ref title, value);
    }

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    public ProbeLine? Summary
    {
        get => summary;
        private set
        {
            Set(ref summary, value);
            Notify(nameof(HasSummary));
        }
    }

    public bool HasSummary => Summary is not null;

    public string Text
    {
        get
        {
            var text = new StringBuilder().AppendLine(Title);
            foreach (var line in Lines)
            {
                text.AppendLine($"  {line.Name}: {line.Value}");
            }

            return text.AppendLine(Summary?.Value ?? Status).ToString();
        }
    }

    /// <summary>Propone un equipo si el usuario no ha escrito otro.</summary>
    public void Suggest(string address)
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            Host = address;
        }
    }

    public async Task RunAsync()
    {
        if (IsRunning || !IsAllowed)
        {
            return;
        }

        InputWarning = "";
        string name;
        IReadOnlyList<int> ports;
        int count;
        var chosen = Option;
        try
        {
            name = ProbeRunner.ParseHost(Host);
            ports = UsesPorts ? ProbeRunner.ParsePorts(PortsText) : UsesOnePort ? [ProbeRunner.ParseSinglePort(OnePortText)] : [];
            count = UsesCount ? ProbeRunner.ParseCount(CountText) : 0;
        }
        catch (FormatException error)
        {
            Status = error.Message;
            return;
        }

        using var cancellation = new CancellationTokenSource();
        SetRunning(cancellation);
        var results = new ObservableCollection<ProbeLine>();
        Lines = results;
        Summary = null;
        Title = $"{chosen.Label}: {name}";
        Status = Tr("Probando…");
        try
        {
            var token = cancellation.Token;
            var target = await probe.FindAsync(name, token);
            if (target.Address != name)
            {
                Title = $"{chosen.Label}: {name} ({target.Address})";
            }

            Summary = chosen.Kind switch
            {
                ProbeKind.Ping => await runner.PingAsync(target, count, results.Add, token),
                ProbeKind.Route => await runner.TraceAsync(target, results.Add, token),
                ProbeKind.MaxSize => await runner.FindMaxSizeAsync(target, results.Add, token),
                ProbeKind.Detail => await runner.InspectAsync(target, ports[0], results.Add, token),
                ProbeKind.Tcp => await runner.CheckTcpAsync(target, ports, results.Add, token),
                _ => await runner.CheckUdpAsync(target, ports, results.Add, token),
            };
            Status = "";
        }
        catch (OperationCanceledException)
        {
            Status = Tr("Prueba cancelada.");
        }
        catch (ProbeException error)
        {
            Status = error.Message;
        }
        catch (Exception error)
        {
            Status = Tr($"No se puede hacer la prueba ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            SetRunning(null);
        }
    }

    private void SetRunning(CancellationTokenSource? value)
    {
        running = value;
        Notify(nameof(IsRunning));
        RunCommand.Refresh();
        CancelCommand.Refresh();
    }
}
