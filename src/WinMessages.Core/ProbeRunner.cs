using System.Globalization;
using System.Text;

namespace WinMessages.Core;

public enum ProbeKind
{
    Ping,
    Route,
    MaxSize,
    Tcp,
    Udp,
    Detail,
}

public enum PingOutcome
{
    Reply,
    NoAnswer,
    TooBig,
    Unreachable,
}

public enum PortOutcome
{
    Open,
    Closed,
    NoAnswer,
    Unreachable,
}

public enum HopOutcome
{
    /// <summary>Un equipo intermedio ha recibido el paquete y avisa de que se ha agotado su límite de saltos.</summary>
    Passed,
    Arrived,
    NoAnswer,

    /// <summary>Un equipo intermedio dice que no puede llevarlo hasta el destino.</summary>
    Refused,

    /// <summary>El paquete no ha llegado a salir de este equipo.</summary>
    NotSent,
}

/// <param name="Address">Quién ha contestado. Vacío si no se sabe.</param>
public sealed record HopResult(HopOutcome Outcome, string Address = "", long Milliseconds = 0)
{
    /// <summary>En qué tipo de red está quien contesta.</summary>
    public string Network { get; init; } = Tr("Red desconocida");
}

public sealed record PingResult(PingOutcome Outcome, long Milliseconds = 0);

public sealed record PortResult(PortOutcome Outcome, long Milliseconds = 0);

/// <param name="IsV4">El tamaño máximo solo se puede probar en IPv4.</param>
public sealed record ProbeTarget(string Name, string Address, bool IsV4)
{
    /// <summary>Todas las direcciones del nombre, incluida la que se usa.</summary>
    public IReadOnlyList<string> All { get; init; } = [Address];
}

public enum GreetingOutcome
{
    Received,
    Silent,

    /// <summary>El otro lado cierra sin enviar nada: el EOF de netcat.</summary>
    Closed,
    Broken,
}

/// <param name="Code">Error de Windows, al conectar o al esperar el saludo. <c>null</c> si no lo hubo o se agotó la espera del programa.</param>
/// <param name="Local">Dirección y puerto de este equipo, si llegó a conectar.</param>
public sealed record ConnectionDetail(PortOutcome Outcome, long Milliseconds, int? Code = null)
{
    public string Local { get; init; } = "";

    public GreetingOutcome Greeting { get; init; } = GreetingOutcome.Silent;

    /// <summary>Lo primero que ha dicho el servicio, sin tratar.</summary>
    public byte[] Data { get; init; } = [];
}

/// <summary>Línea de resultado: un paquete o un puerto.</summary>
public sealed record ProbeLine(string Name, string Value, bool IsWarning = false);

/// <summary>Envía los paquetes de las pruebas. La única conexión de esta función está en quien lo implementa.</summary>
public interface INetworkProbe
{
    /// <summary>Lanza <see cref="ProbeException"/> si el nombre no existe o no es un solo equipo.</summary>
    Task<ProbeTarget> FindAsync(string host, CancellationToken cancellation);

    /// <param name="size">Bytes de datos, sin cabeceras.</param>
    Task<PingResult> PingAsync(ProbeTarget target, int size, bool allowsFragments, CancellationToken cancellation);

    /// <param name="hops">Cuántos equipos puede atravesar el paquete antes de que lo devuelvan.</param>
    Task<HopResult> SendHopAsync(ProbeTarget target, int hops, CancellationToken cancellation);

    /// <summary>Nombre que el DNS da a esa dirección, o vacío si no tiene o tarda demasiado. Es texto no fiable.</summary>
    Task<string> FindNameAsync(string address, CancellationToken cancellation);

    Task<PortResult> ConnectAsync(ProbeTarget target, int port, CancellationToken cancellation);

    Task<PortResult> SendUdpAsync(ProbeTarget target, int port, CancellationToken cancellation);

    /// <summary>Conecta y espera el saludo del servicio, sin enviar datos.</summary>
    Task<ConnectionDetail> InspectAsync(ProbeTarget target, int port, CancellationToken cancellation);
}

/// <summary>Fallo de una prueba, con el texto para el usuario.</summary>
public sealed class ProbeException(string message) : Exception(message);

/// <summary>Pruebas de red contra un solo equipo, con límites para que no sirvan para saturar ni rastrear redes.</summary>
public sealed class ProbeRunner(INetworkProbe probe, TimeSpan? pause = null)
{
    public const int MaxPackets = 20;
    public const int MaxPorts = 20;

    /// <summary>Uno de los paquetes se usa para saber si el destino contesta.</summary>
    public const int MaxHops = MaxPackets - 1;

    private const int SilentHops = 5;
    private const int MaxName = 100;
    private const int PingSize = 32;

    // Cabeceras IPv4 e ICMP.
    private const int Headers = 28;
    private const int SmallSize = 576;
    private const int NormalSize = 1500;
    private const int JumboSize = 9000;
    private const int PortsAtOnce = 10;
    private const int HopsAtOnce = 5;
    private const int MaxGreeting = 200;

    private readonly TimeSpan pause = pause ?? TimeSpan.FromMilliseconds(500);

    public static string ParseHost(string text)
    {
        var host = text.Trim();
        if (host.Length == 0)
        {
            throw new FormatException(Tr("Escribe el nombre o la IP del equipo."));
        }

        Check(ProbeField.Host, host);

        // Si termina en número es una IP. Windows admite formas raras: 010.0.0.1 sería 8.0.0.1, y 1 sería 0.0.0.1.
        var parts = host.TrimEnd('.').Split('.');
        if (!host.Contains(':') && (parts[^1].All(char.IsAsciiDigit) || parts[^1].StartsWith("0x", StringComparison.OrdinalIgnoreCase)) && parts[^1].Length > 0
            && (parts.Length != 4 || host.EndsWith('.') || !parts.All(IsByte)))
        {
            throw new FormatException(Tr("Esa IP no es válida: son cuatro números del 0 al 255 separados por puntos, sin ceros delante, por ejemplo 192.168.1.1."));
        }

        var zone = host.IndexOf('%');
        return Uri.CheckHostName(host) == UriHostNameType.Unknown || host.Contains("-.") || host.EndsWith('-')
            || (zone >= 0 && !(zone < host.Length - 1 && host[(zone + 1)..].All(char.IsAsciiDigit)))
            ? throw new FormatException(Tr("Escribe solo un nombre o una IP, por ejemplo example.com o 192.168.1.1, sin https:// ni puerto."))
            : host;

        static bool IsByte(string part) =>
            part.Length is >= 1 and <= 3 && part.All(char.IsAsciiDigit) && int.Parse(part, CultureInfo.InvariantCulture) <= 255 && (part.Length == 1 || part[0] != '0');
    }

    // Las mismas reglas que al escribir: hay formas de rellenar un campo sin teclear ni pegar.
    private static void Check(ProbeField field, string text)
    {
        if (ProbeInput.Reject(field, text) is { } problem)
        {
            throw new FormatException(problem);
        }
    }

    public static int ParseCount(string text)
    {
        Check(ProbeField.Count, text.Trim());
        return int.TryParse(text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var count)
            ? count
            : throw new FormatException(Tr($"Paquetes: escribe un número del 1 al {MaxPackets}."));
    }

    /// <summary>Puertos sueltos o rangos, como <c>80,443,8000-8005</c>.</summary>
    public static IReadOnlyList<int> ParsePorts(string text)
    {
        text = text.Trim();
        Check(ProbeField.Ports, text);
        var ports = new SortedSet<int>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || ends.Any(end => end.Length == 0) || ParsePort(ends[^1]) < ParsePort(ends[0]))
            {
                throw new FormatException(Tr($"Puertos: \"{part}\" no es un rango válido."));
            }

            var first = ParsePort(ends[0]);
            ports.UnionWith(Enumerable.Range(first, ParsePort(ends[^1]) - first + 1));
        }

        return ports.Count > 0 ? [.. ports] : throw new FormatException(Tr("Puertos: escribe al menos uno, por ejemplo 80,443."));

        // Ya se ha comprobado que son números del 1 al 65535.
        static int ParsePort(string text) => int.Parse(text, CultureInfo.InvariantCulture);
    }

    public static int ParseSinglePort(string text) => ParsePorts(text) is [var port]
        ? port
        : throw new FormatException(Tr("Puerto: esta prueba es para uno solo."));

    /// <summary>Mide respuestas y pérdidas. Devuelve el resumen.</summary>
    public async Task<ProbeLine> PingAsync(ProbeTarget target, int count, Action<ProbeLine> add, CancellationToken cancellation)
    {
        if (count is < 1 or > MaxPackets)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var times = new List<long>();
        for (var number = 1; number <= count; number++)
        {
            if (number > 1)
            {
                await Task.Delay(pause, cancellation);
            }

            var result = await probe.PingAsync(target, PingSize, allowsFragments: true, cancellation);
            if (result.Outcome == PingOutcome.Reply)
            {
                times.Add(result.Milliseconds);
            }

            add(new(Tr($"Paquete {number}"), Describe(result), result.Outcome != PingOutcome.Reply));
        }

        if (times.Count == 0)
        {
            return new(Tr("Resultado"), Tr("No ha respondido a ningún paquete. Puede estar apagado o no ser accesible, pero muchos equipos funcionan y no contestan al ping."), true);
        }

        var lost = count - times.Count;
        var time = Tr($"Respuesta media de {times.Average():0} ms (entre {times.Min()} y {times.Max()}).");
        return lost == 0
            ? new(Tr("Resultado"), Tr($"Han llegado los {count} paquetes. {time}"))
            : new(Tr("Resultado"), Tr($"Se han perdido {lost} de {count} paquetes ({100.0 * lost / count:0} %). {time}"), true);
    }

    /// <summary>Descubre por dónde pasan los paquetes, como <c>tracert</c>, y explica cada salto. Devuelve el resumen.</summary>
    public async Task<ProbeLine> TraceAsync(ProbeTarget target, Action<ProbeLine> add, CancellationToken cancellation)
    {
        // Varios saltos a la vez, para que los callados no se esperen uno tras otro. Se muestran en orden.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var sent = new List<Task<(HopResult Hop, string Router)>>();
        try
        {
            Send(HopsAtOnce);

            // Si el destino contesta, un tramo callado no significa que la ruta se corte y vale la pena seguir.
            var direct = await probe.SendHopAsync(target, 128, cancellation);
            if (direct.Outcome == HopOutcome.NotSent)
            {
                return NotSent();
            }

            var answers = direct.Outcome == HopOutcome.Arrived;
            add(new(Tr("Destino"), answers
                ? Tr($"{target.Address} contesta en {direct.Milliseconds} ms. Ahora se busca el camino")
                : Tr($"{target.Address} no contesta al ping. Se busca hasta dónde llega el camino")));
            return await FollowAsync(answers);
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(sent).ContinueWith(_ => { }, TaskScheduler.Default);
        }

        void Send(int until)
        {
            while (sent.Count < Math.Min(until, MaxHops))
            {
                sent.Add(SendAsync(sent.Count + 1));
            }
        }

        async Task<(HopResult, string)> SendAsync(int number)
        {
            var hop = await probe.SendHopAsync(target, number, stop.Token);
            return (hop, await DescribeAsync(hop));
        }

        async Task<ProbeLine> FollowAsync(bool answers)
        {
            var seen = new List<string>();
            var (last, lastNumber, silent, inARow) = (new HopResult(HopOutcome.NoAnswer), 0, 0, 0);
            for (var number = 1; number <= MaxHops && (answers || inARow < SilentHops); number++)
            {
                Send(number + HopsAtOnce - 1);
                var (hop, router) = await sent[number - 1];
                var name = Tr($"Salto {number}");
                var who = $"{router} · {hop.Milliseconds} ms · {hop.Network}";
                switch (hop.Outcome)
                {
                    case HopOutcome.Arrived:
                        add(new(name, Tr($"{router} · {hop.Milliseconds} ms · Es el destino: recibe el paquete y contesta")));
                        return new(Tr("Resultado"), Tr($"Ha llegado al destino ({hop.Address}) en {number} {(number == 1 ? Tr("salto") : Tr("saltos"))}.")
                            + silent switch
                            {
                                0 => "",
                                1 => Tr(" Un salto no contesta, pero deja pasar los paquetes: es normal."),
                                _ => Tr($" {silent} saltos no contestan, pero dejan pasar los paquetes: es normal."),
                            });
                    case HopOutcome.Refused:
                        add(new(name, Tr($"{who}. Devuelve el paquete: no puede o no quiere llevarlo hasta el destino"), true));
                        return new(Tr("Resultado"), Tr($"No ha llegado al destino. Se queda en el salto {number}{In(hop)}, que devuelve el paquete. "
                            + $"Puede que el destino esté apagado, que no haya camino hasta él o que un cortafuegos lo impida."), true);
                    case HopOutcome.NotSent:
                        return NotSent();
                    case HopOutcome.NoAnswer:
                        silent++;
                        inARow++;
                        add(new(name, Tr("No contesta. Si después aparece otro salto, este deja pasar los paquetes y solo calla")));
                        break;
                    default:
                        var repeated = hop.Address.Length > 0 && hop.Address != last.Address && seen.Contains(hop.Address);
                        add(new(name, Tr($"{who}. Recibe el paquete y lo pasa al siguiente")
                            + (number == 1 ? Tr(". Es el primero: normalmente, tu router") : "")
                            + (repeated ? Tr(". Ya había salido antes: puede que el paquete esté dando vueltas") : ""), repeated));
                        seen.Add(hop.Address);
                        (last, lastNumber, inARow) = (hop, number, 0);
                        break;
                }
            }

            if (answers)
            {
                return new(Tr("Resultado"), Tr($"El destino contesta, pero no se ha encontrado en los primeros {MaxHops} saltos, el máximo de esta prueba. ")
                    + (lastNumber == 0 ? Tr("Ningún salto intermedio se identifica.") : Tr($"El último que se identifica es el salto {lastNumber}{In(last)}.")));
            }

            return lastNumber == 0
                ? new(Tr("Resultado"), Tr("No contesta nadie, ni siquiera el primer salto. Comprueba el cable o el wifi. Una VPN o un cortafuegos también pueden ocultar el camino."), true)
                : new(Tr("Resultado"), Tr($"No se ha podido confirmar que llegue al destino. Se sabe que llega hasta el salto {lastNumber}{In(last)}; después no contesta nadie. "
                    + $"Puede haber un corte, o que el destino funcione y no conteste al ping, que es habitual. Para salir de dudas, prueba con Puertos TCP."), true);
        }

        // El nombre lo escribe el dueño del router: en una línea, sin caracteres de control y recortado.
        async Task<string> DescribeAsync(HopResult hop)
        {
            if (hop.Address.Length == 0)
            {
                return Tr("Alguien sin identificar");
            }

            var found = LineFormatter.ToSingleLine(await probe.FindNameAsync(hop.Address, stop.Token));
            return found.Length == 0 || found == hop.Address ? hop.Address
                : $"{hop.Address} ({(found.Length <= MaxName ? found : found[..MaxName] + "…")})";
        }

        static string In(HopResult hop) => hop.Address.Length == 0 ? "" : $" ({hop.Address})";

        static ProbeLine NotSent() => new(Tr("Resultado"), Tr("El paquete no ha podido salir de tu equipo. Comprueba que tienes conexión."), true);
    }

    /// <summary>Busca el paquete más grande que llega sin partirse. Devuelve el resumen.</summary>
    public async Task<ProbeLine> FindMaxSizeAsync(ProbeTarget target, Action<ProbeLine> add, CancellationToken cancellation)
    {
        if (!target.IsV4)
        {
            throw new ProbeException(Tr("El tamaño máximo solo se puede probar con equipos que tengan dirección IPv4."));
        }

        var sent = 0;
        if (!await Fits(SmallSize))
        {
            return new(Tr("Resultado"), Tr("No responde al ping, así que no se puede medir. Muchos equipos no contestan aunque funcionen: prueba con otro."), true);
        }

        var (fits, fails) = (SmallSize, JumboSize + 1);
        if (await Fits(NormalSize))
        {
            fits = NormalSize;
            if (await Fits(JumboSize))
            {
                return new(Tr("Resultado"), Tr($"Llegan paquetes de {JumboSize} bytes sin partirse: los jumbo frames funcionan hasta ese equipo."));
            }

            // Lo habitual: 1500 y ni uno más. Ahorra la búsqueda.
            fails = await Fits(NormalSize + 1) ? JumboSize : NormalSize + 1;
        }
        else
        {
            fails = NormalSize;
        }

        // Con margen para repetir: un silencio sin confirmar daría un tamaño falso.
        while (fails - fits > 1 && sent <= MaxPackets - 2)
        {
            var middle = (fits + fails) / 2;
            if (await Fits(middle))
            {
                fits = middle;
            }
            else
            {
                fails = middle;
            }
        }

        var size = fails - fits > 1 ? Tr($"entre {fits} y {fails - 1}") : $"{fits}";
        return fits switch
        {
            NormalSize when fails == NormalSize + 1 => new(Tr("Resultado"),
                Tr("El tamaño máximo es de 1500 bytes, el normal. Los jumbo frames no llegan hasta ese equipo, o no están activados en el tuyo.")),
            > NormalSize => new(Tr("Resultado"), Tr($"El tamaño máximo es de {size} bytes, mayor que el normal (1500) y menor que un jumbo frame de {JumboSize}.")),
            _ => new(Tr("Resultado"),
                Tr($"El tamaño máximo es de {size} bytes, menor que el normal (1500). Es habitual con una VPN o con algunas conexiones de fibra; si no, conviene revisarlo."), true),
        };

        async Task<bool> Fits(int size)
        {
            // Un silencio puede ser un paquete perdido: se repite una vez. Si es demasiado grande, no hay duda.
            var result = new PingResult(PingOutcome.NoAnswer);
            for (var attempt = 0; attempt < 2 && result.Outcome is PingOutcome.NoAnswer && sent < MaxPackets; attempt++)
            {
                sent++;
                result = await probe.PingAsync(target, size - Headers, allowsFragments: false, cancellation);
            }

            add(new($"{size} bytes", result.Outcome == PingOutcome.Reply ? Tr("Llega") : Describe(result)));
            return result.Outcome == PingOutcome.Reply;
        }
    }

    /// <summary>Intenta conectar con cada puerto, sin enviar datos. Devuelve el resumen.</summary>
    public async Task<ProbeLine> CheckTcpAsync(ProbeTarget target, IReadOnlyList<int> ports, Action<ProbeLine> add, CancellationToken cancellation)
    {
        var results = await CheckPortsAsync(ports, port => probe.ConnectAsync(target, port, cancellation), result => result.Outcome switch
        {
            PortOutcome.Open => Tr($"Abierto ({result.Milliseconds} ms)"),
            PortOutcome.Closed => Tr("Cerrado: el equipo responde, pero nada escucha en ese puerto"),
            PortOutcome.NoAnswer => Tr("No responde: puede bloquearlo un cortafuegos o estar apagado el equipo"),
            _ => Tr("No se puede llegar al equipo"),
        }, add, cancellation);
        return new(Tr("Resultado"), Tr($"{Count(results, PortOutcome.Open)} de {ports.Count} abiertos."), Count(results, PortOutcome.Open) == 0);
    }

    /// <summary>Envía un paquete a cada puerto. Devuelve el resumen.</summary>
    public async Task<ProbeLine> CheckUdpAsync(ProbeTarget target, IReadOnlyList<int> ports, Action<ProbeLine> add, CancellationToken cancellation)
    {
        var results = await CheckPortsAsync(ports, port => probe.SendUdpAsync(target, port, cancellation), result => result.Outcome switch
        {
            PortOutcome.Open => Tr($"Responde ({result.Milliseconds} ms)"),
            PortOutcome.Closed => Tr("Cerrado: el equipo lo ha rechazado"),
            PortOutcome.NoAnswer => Tr("Sin respuesta: puede estar abierto o bloqueado, no se puede saber"),
            _ => Tr("No se puede llegar al equipo"),
        }, add, cancellation);
        var silent = Count(results, PortOutcome.NoAnswer);
        return new(Tr("Resultado"), Tr($"{Count(results, PortOutcome.Open)} de {ports.Count} responden.")
            + (silent > 0 ? Tr(" En UDP el silencio es normal: muchos servicios solo contestan a su propio tipo de mensaje.") : ""));
    }

    /// <summary>Conecta con un puerto y explica cada paso, como <c>nc -vvv</c>. Devuelve el resumen.</summary>
    public async Task<ProbeLine> InspectAsync(ProbeTarget target, int port, Action<ProbeLine> add, CancellationToken cancellation)
    {
        add(new(Tr("Destino"), Tr($"{target.Address}, puerto {port}")));
        if (target.All.Count > 1)
        {
            add(new(Tr("Direcciones"), Tr($"{string.Join(", ", target.All)}. Se usa la primera.")));
        }

        var detail = await probe.InspectAsync(target, port, cancellation);
        var code = detail.Code ?? (detail.Outcome == PortOutcome.NoAnswer ? ConnectionCodes.TimedOut : null);
        var known = code is { } number ? ConnectionCodes.Find(number) : null;
        if (detail.Outcome != PortOutcome.Open)
        {
            add(new(Tr("Conexión"), Tr($"No se ha abierto ({detail.Milliseconds} ms)"), true));
            AddCode();
            return new(Tr("Resultado"), known?.Meaning ?? Tr("No se ha podido conectar."), true);
        }

        add(new(Tr("Conexión"), Tr($"Abierta en {detail.Milliseconds} ms. En netcat: open o succeeded")));
        add(new(Tr("Desde"), Tr($"{detail.Local} (Windows elige un puerto libre para cada conexión)")));
        switch (detail.Greeting)
        {
            case GreetingOutcome.Received:
                add(new(Tr("El servicio dice"), DescribeGreeting(detail.Data)));
                add(new(Tr("Significa"), Tr("Es el saludo del servicio y suele decir qué programa es. Lo escribe el otro equipo: puede no ser cierto.")));
                return new(Tr("Resultado"), Tr("El puerto está abierto y el servicio responde."));
            case GreetingOutcome.Closed:
                add(new(Tr("Después"), Tr("El otro lado ha cerrado la conexión sin enviar nada. En netcat: termina solo (EOF)"), true));
                add(new(Tr("Significa"), Tr("Algo escucha en ese puerto, pero no ha querido seguir. Puede admitir solo ciertos equipos, o ser un intermediario sin el servicio detrás.")));
                return new(Tr("Resultado"), Tr("El puerto está abierto, pero el servicio cierra la conexión enseguida."), true);
            case GreetingOutcome.Broken:
                add(new(Tr("Después"), Tr("La conexión se ha cortado con un error"), true));
                AddCode();
                return new(Tr("Resultado"), Tr("El puerto está abierto, pero la conexión se corta."), true);
            default:
                add(new(Tr("Después"), Tr("El servicio no ha dicho nada en 2 segundos. En netcat: se queda esperando")));
                add(new(Tr("Significa"), Tr("Es normal: las páginas web y muchos otros servicios esperan a que hable primero quien se conecta.")));
                return new(Tr("Resultado"), Tr("El puerto está abierto y acepta conexiones."));
        }

        void AddCode()
        {
            if (code is null)
            {
                return;
            }

            add(new(Tr("Código"), (detail.Code, known) switch
            {
                (null, _) => Tr($"Ninguno: el programa ha dejado de esperar. Equivale al {code} de Windows ({known!.Name})"),
                (_, null) => Tr($"{code}, sin explicación en el programa"),
                _ => $"{code} ({known.Name})",
            }));
            if (known is not null)
            {
                add(new(Tr("En netcat"), known.Netcat));
                add(new(Tr("Significa"), known.Meaning));
                add(new(Tr("Qué mirar"), known.Check));
            }
        }
    }

    // Texto de otro equipo: en una línea, sin caracteres de control y recortado.
    private static string DescribeGreeting(byte[] data)
    {
        var text = Encoding.UTF8.GetString(data);
        var strange = text.Count(letter => letter == '\uFFFD' || (char.IsControl(letter) && !char.IsWhiteSpace(letter)));
        var clean = LineFormatter.ToSingleLine(text);
        return clean.Length == 0 || strange * 5 > text.Length
            ? Tr($"{data.Length} bytes que no son texto. Es normal en bases de datos y otros servicios")
            : clean.Length <= MaxGreeting ? clean : clean[..MaxGreeting] + "…";
    }

    private static async Task<List<PortResult>> CheckPortsAsync(
        IReadOnlyList<int> ports, Func<int, Task<PortResult>> check, Func<PortResult, string> describe, Action<ProbeLine> add, CancellationToken cancellation)
    {
        if (ports.Count > MaxPorts)
        {
            throw new ArgumentOutOfRangeException(nameof(ports));
        }

        using var turns = new SemaphoreSlim(PortsAtOnce);
        var checks = ports.Select(async port =>
        {
            await turns.WaitAsync(cancellation);
            try
            {
                return await check(port);
            }
            finally
            {
                turns.Release();
            }
        }).ToList();
        try
        {
            var results = new List<PortResult>();
            for (var index = 0; index < checks.Count; index++)
            {
                var result = await checks[index];
                results.Add(result);
                add(new(Tr($"Puerto {ports[index]}"), describe(result), result.Outcome != PortOutcome.Open));
            }

            return results;
        }
        finally
        {
            // Si uno falla o se cancela, los demás aún usan el turno.
            await Task.WhenAll(checks).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private static int Count(List<PortResult> results, PortOutcome outcome) => results.Count(result => result.Outcome == outcome);

    private static string Describe(PingResult result) => result.Outcome switch
    {
        PingOutcome.Reply => $"{result.Milliseconds} ms",
        PingOutcome.NoAnswer => Tr("Sin respuesta"),
        PingOutcome.TooBig => Tr("Demasiado grande: no pasa sin partirse"),
        _ => Tr("No se puede llegar al equipo"),
    };
}
