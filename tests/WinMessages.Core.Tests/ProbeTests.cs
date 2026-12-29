using System.Net;
using System.Net.Sockets;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ProbeTests
{
    // Dirección reservada para documentación.
    private static readonly ProbeTarget Target = new("ejemplo", "192.0.2.10", IsV4: true);

    private readonly FakeProbe probe = new();
    private readonly List<ProbeLine> lines = [];

    private ProbeRunner Runner => new(probe, TimeSpan.Zero);

    [Theory]
    [InlineData("443", new[] { 443 })]
    [InlineData(" 443, 80,80 ", new[] { 80, 443 })]
    [InlineData("8000-8002,1", new[] { 1, 8000, 8001, 8002 })]
    public void ParsePorts_AcceptsListsAndRanges(string text, int[] expected) => Assert.Equal(expected, ProbeRunner.ParsePorts(text));

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("http")]
    [InlineData("-5")]
    [InlineData("5-1")]
    [InlineData("1-2-3")]
    [InlineData("1-65535")]
    [InlineData("1-20,30")]
    public void ParsePorts_RejectsInvalidOrTooMany(string text) => Assert.Throws<FormatException>(() => ProbeRunner.ParsePorts(text));

    [Fact]
    public void ParsePorts_AcceptsTheMaximum() => Assert.Equal(20, ProbeRunner.ParsePorts("1-20").Count);

    [Theory]
    [InlineData("0")]
    [InlineData("21")]
    [InlineData("-1")]
    [InlineData("x")]
    [InlineData("")]
    public void ParseCount_RejectsOutOfRange(string text) => Assert.Throws<FormatException>(() => ProbeRunner.ParseCount(text));

    [Theory]
    [InlineData(" example.com ", "example.com")]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public void ParseHost_AcceptsNamesAndAddresses(string text, string expected) => Assert.Equal(expected, ProbeRunner.ParseHost(text));

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com")]
    [InlineData("example.com:443")]
    [InlineData("192.0.2.0/24")]
    [InlineData("a b")]
    public void ParseHost_RejectsAnythingElse(string text) => Assert.Throws<FormatException>(() => ProbeRunner.ParseHost(text));

    [Theory]
    [InlineData("192.0.2.1", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::ffff:255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("ff02::1", false)]
    public void Probe_OnlyAcceptsOneComputer(string address, bool expected) => Assert.Equal(expected, NetworkProbe.IsSingle(IPAddress.Parse(address)));

    [Theory]
    [InlineData("a\u202Eb.com")]
    [InlineData("a\u200Bb.com")]
    [InlineData("\u0430pple.com")]
    [InlineData("\uD83D\uDE00.com")]
    [InlineData("１.１.１.１")]
    [InlineData("a。com")]
    [InlineData("a.com\0")]
    [InlineData("a\nb.com")]
    [InlineData("a&calc")]
    [InlineData("$(x)")]
    [InlineData("[::1]")]
    [InlineData("a-.com")]
    [InlineData("a%20b")]
    [InlineData("fe80::1%abc")]
    [InlineData("1")]
    [InlineData("127.1")]
    [InlineData("0x7f.1")]
    [InlineData("0x7f000001")]
    [InlineData("010.0.0.1")]
    [InlineData("4294967295")]
    [InlineData("256.1.1.1")]
    [InlineData("1.1.1.1.")]
    [InlineData("1.1.1.1.1")]
    public void ParseHost_RejectsStrangeLettersAndMisleadingAddresses(string text) => Assert.Throws<FormatException>(() => ProbeRunner.ParseHost(text));

    [Theory]
    [InlineData("españa.es")]
    [InlineData("20minutos.es")]
    [InlineData("equipo_1")]
    [InlineData("fe80::1%12")]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("xn--espaa-rta.es")]
    [InlineData("example.com.")]
    public void ParseHost_KeepsValidNames(string text) => Assert.Equal(text, ProbeRunner.ParseHost(text));

    [Theory]
    [InlineData(ProbeField.Count, "21")]
    [InlineData(ProbeField.Count, "0")]
    [InlineData(ProbeField.Count, "05")]
    [InlineData(ProbeField.Count, "5\0")]
    [InlineData(ProbeField.Count, "٥")]
    [InlineData(ProbeField.Count, "+5")]
    [InlineData(ProbeField.OnePort, "65536")]
    [InlineData(ProbeField.OnePort, "80,")]
    [InlineData(ProbeField.OnePort, "80 ")]
    [InlineData(ProbeField.Ports, "80,65536")]
    [InlineData(ProbeField.Ports, "80;443")]
    [InlineData(ProbeField.Ports, "80–90")]
    [InlineData(ProbeField.Ports, "80\0,443")]
    [InlineData(ProbeField.Ports, "1-21")]
    [InlineData(ProbeField.Ports, "1-20,21")]
    [InlineData(ProbeField.Ports, "99999999999999999999")]
    [InlineData(ProbeField.Speed, "0100")]
    [InlineData(ProbeField.Speed, "60,5")]
    [InlineData(ProbeField.Speed, "999999")]
    [InlineData(ProbeField.Host, "a b")]
    [InlineData(ProbeField.Host, "https:/")]
    public void Input_BlocksWhatCannotBeFixed(ProbeField field, string text)
    {
        var problem = ProbeInput.Reject(field, text);
        Assert.NotNull(problem);
        Assert.InRange(problem.Length, 1, 200);
    }

    [Theory]
    [InlineData(ProbeField.Count, "20")]
    [InlineData(ProbeField.OnePort, "65535")]
    [InlineData(ProbeField.Ports, "80, 443,8000-8017")]
    [InlineData(ProbeField.Ports, "65530-65535")]
    [InlineData(ProbeField.Speed, "600")]
    [InlineData(ProbeField.Host, "192.168.1.1")]
    [InlineData(ProbeField.Host, "20minutos.es")]
    [InlineData(ProbeField.Host, "2001:db8::1")]
    public void Input_AllowsTypingValidValuesLetterByLetter(ProbeField field, string text) =>
        Assert.All(Enumerable.Range(0, text.Length + 1), length => Assert.Null(ProbeInput.Reject(field, text[..length])));

    [Fact]
    public async Task Input_NothingRandomGetsPastTheLimits()
    {
        const string Letters = "0123456789,,--  .:%_abcZñ\0\n\t\u202E\u200B\u0660\uFF11\uD83D/\\;&|$'\"<>";
        var random = new Random(7);
        for (var round = 0; round < 50_000; round++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(14)).Select(_ => Letters[random.Next(Letters.Length)]));
            Try(() => Assert.DoesNotContain(ProbeRunner.ParseHost(text), letter => !char.IsAsciiLetterOrDigit(letter) && !".-_:%ñ".Contains(letter)));
            Try(() => Assert.InRange(ProbeRunner.ParseCount(text), 1, ProbeRunner.MaxPackets));
            Try(() => Assert.InRange(ProbeRunner.ParseSinglePort(text), 1, 65535));
            Try(() =>
            {
                var ports = ProbeRunner.ParsePorts(text);
                Assert.InRange(ports.Count, 1, ProbeRunner.MaxPorts);
                Assert.All(ports, port => Assert.InRange(port, 1, 65535));
            });
        }

        // Un pegado enorme no debe acabar entero en el aviso.
        var panel = Panel();
        panel.Host = "192.0.2.1";
        panel.CountText = new string('9', 1_000_000);
        await panel.RunAsync();
        Assert.InRange(panel.Status.Length, 1, 200);
        Assert.Equal(0, probe.Searches);

        static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (FormatException)
            {
            }
        }
    }

    [Fact]
    public async Task Route_DoesNotWaitForSilentHopsOneByOne()
    {
        var (now, most) = (0, 0);
        probe.OnWait = async cancellation =>
        {
            most = Math.Max(most, Interlocked.Increment(ref now));
            await Task.Delay(20, cancellation);
            Interlocked.Decrement(ref now);
        };
        probe.OnHop = hops => hops == 128 ? new(HopOutcome.Arrived, Target.Address, 90) : new(HopOutcome.NoAnswer);

        await Runner.TraceAsync(Target, lines.Add, default);

        // Cinco saltos y el paquete directo.
        Assert.InRange(most, 2, 6);
        Assert.Equal(Enumerable.Range(1, ProbeRunner.MaxHops).Select(number => $"Salto {number}"), lines.Skip(1).Select(line => line.Name));
    }

    [Fact]
    public async Task Ping_CountsLossesAndTimes()
    {
        probe.OnPing = (_, number) => number == 2 ? new(PingOutcome.NoAnswer) : new(PingOutcome.Reply, number * 10);

        var summary = await Runner.PingAsync(Target, 4, lines.Add, default);

        Assert.Equal(4, probe.Pings);
        Assert.Equal(["10 ms", "Sin respuesta", "30 ms", "40 ms"], lines.Select(line => line.Value));
        Assert.True(summary.IsWarning);
        Assert.Contains("1 de 4 paquetes (25 %)", summary.Value);
        Assert.Contains("entre 10 y 40", summary.Value);
    }

    [Fact]
    public async Task Ping_ExplainsSilence()
    {
        probe.OnPing = (_, _) => new(PingOutcome.NoAnswer);
        Assert.Contains("no contestan al ping", (await Runner.PingAsync(Target, 2, lines.Add, default)).Value);
    }

    [Theory]
    [InlineData(9000, PingOutcome.TooBig, "jumbo frames funcionan", false)]
    [InlineData(1500, PingOutcome.TooBig, "1500 bytes, el normal", false)]
    [InlineData(1500, PingOutcome.NoAnswer, "1500 bytes, el normal", false)]
    [InlineData(1492, PingOutcome.TooBig, "es de 1492 bytes", true)]
    [InlineData(1420, PingOutcome.NoAnswer, "1420", true)]
    [InlineData(4000, PingOutcome.TooBig, "es de 4000 bytes", false)]
    public async Task MaxSize_FindsLimitWithinBudget(int limit, PingOutcome failure, string expected, bool warns)
    {
        // El tamaño que se envía no cuenta los 28 bytes de cabeceras.
        probe.OnPing = (size, _) => size + 28 <= limit ? new(PingOutcome.Reply, 1) : new(failure);

        var summary = await Runner.FindMaxSizeAsync(Target, lines.Add, default);

        Assert.Contains(expected, summary.Value);
        Assert.Equal(warns, summary.IsWarning);
        Assert.InRange(probe.Pings, 1, ProbeRunner.MaxPackets);
        Assert.False(probe.AllowedFragments);
    }

    [Fact]
    public async Task MaxSize_NeverFillsGapsWithGuesses()
    {
        // Con silencios hacen falta dos paquetes por paso y puede no dar tiempo a afinar: el intervalo debe contener el valor.
        foreach (var limit in Enumerable.Range(576, 8424).Where(limit => limit % 37 == 0))
        {
            probe.Pings = 0;
            probe.OnPing = (size, _) => size + 28 <= limit ? new(PingOutcome.Reply, 1) : new(PingOutcome.NoAnswer);
            var text = (await Runner.FindMaxSizeAsync(Target, _ => { }, default)).Value;
            var numbers = System.Text.RegularExpressions.Regex.Match(text, @"es de (?:entre (\d+) y )?(\d+) bytes");
            var high = int.Parse(numbers.Groups[2].Value);
            var low = numbers.Groups[1].Success ? int.Parse(numbers.Groups[1].Value) : high;
            Assert.InRange(limit, low, high);
            Assert.InRange(probe.Pings, 1, ProbeRunner.MaxPackets);
        }
    }

    [Fact]
    public async Task MaxSize_StopsIfNobodyAnswersOrIsV6()
    {
        probe.OnPing = (_, _) => new(PingOutcome.NoAnswer);
        Assert.Contains("No responde al ping", (await Runner.FindMaxSizeAsync(Target, lines.Add, default)).Value);
        Assert.Equal(2, probe.Pings);
        await Assert.ThrowsAsync<ProbeException>(() => Runner.FindMaxSizeAsync(Target with { IsV4 = false }, lines.Add, default));
    }

    [Fact]
    public async Task Tcp_KeepsPortOrderAndLimitsSimultaneous()
    {
        probe.OnPort = async port =>
        {
            await Task.Delay(port == 1 ? 60 : 5);
            return new(port % 2 == 1 ? PortOutcome.Open : PortOutcome.Closed, 3);
        };

        var summary = await Runner.CheckTcpAsync(Target, [.. Enumerable.Range(1, 20)], lines.Add, default);

        Assert.Equal(Enumerable.Range(1, 20).Select(port => $"Puerto {port}"), lines.Select(line => line.Name));
        Assert.StartsWith("Abierto", lines[0].Value);
        Assert.StartsWith("Cerrado", lines[1].Value);
        Assert.Contains("10 de 20 abiertos", summary.Value);
        Assert.InRange(probe.MostAtOnce, 1, 10);
    }

    [Fact]
    public async Task Udp_DoesNotCallSilenceClosed()
    {
        probe.OnPort = _ => Task.FromResult(new PortResult(PortOutcome.NoAnswer));
        var summary = await Runner.CheckUdpAsync(Target, [500], lines.Add, default);
        Assert.Contains("no se puede saber", lines[0].Value);
        Assert.Contains("silencio es normal", summary.Value);
        Assert.False(summary.IsWarning);
    }

    [Fact]
    public async Task Panel_SendsNothingUntilAskedAndValidatesFirst()
    {
        var panel = Panel();
        panel.Suggest("192.0.2.1");
        panel.Suggest("192.0.2.99");
        Assert.Equal("192.0.2.1", panel.Host);

        panel.Option = panel.Options.Single(item => item.Kind == ProbeKind.Tcp);
        panel.PortsText = "1-1000";
        await panel.RunAsync();
        Assert.Contains("como máximo 20", panel.Status);
        Assert.Equal(0, probe.Searches);

        panel.PortsText = "80";
        await panel.RunAsync();
        Assert.Equal((1, ""), (probe.Searches, panel.Status));
        Assert.True(panel.HasSummary);
        Assert.Contains("Puerto 80: Abierto", panel.Text);
    }

    [Fact]
    public async Task Panel_NeverSendsAsAdministrator()
    {
        var panel = new ProbePanel(probe, isAllowed: false) { Host = "192.0.2.1" };
        await panel.RunAsync();
        Assert.False(panel.RunCommand.CanExecute(null));
        Assert.Equal(0, probe.Searches);
        Assert.Contains("administrador", panel.Status);
    }

    [Theory]
    [InlineData(ProbeKind.Ping)]
    [InlineData(ProbeKind.Route)]
    [InlineData(ProbeKind.Tcp)]
    public async Task Panel_CanBeCancelled(ProbeKind kind)
    {
        var started = new TaskCompletionSource();
        probe.OnWait = async cancellation =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellation);
        };
        var panel = Panel();
        panel.Host = "192.0.2.1";
        panel.PortsText = "1-20";
        panel.Option = panel.Options.Single(item => item.Kind == kind);

        var running = panel.RunAsync();
        await started.Task;
        Assert.True(panel.IsRunning);
        panel.CancelCommand.Execute(null);
        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Prueba cancelada.", panel.Status);
        Assert.False(panel.IsRunning || panel.HasSummary);
    }

    // Solo contra este mismo equipo: no sale nada a la red.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Probe_ChecksPortsOfThisComputer()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        using var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var echo = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var received = echo.ReceiveAsync();
        var sender = new NetworkProbe();
        var target = await sender.FindAsync("127.0.0.1", default);

        Assert.Equal(PortOutcome.Open, (await sender.ConnectAsync(target, Port(tcp.LocalEndpoint), default)).Outcome);
        var udp = sender.SendUdpAsync(target, Port(echo.Client.LocalEndPoint), default);
        var packet = await received;
        Assert.Equal("prueba de red", System.Text.Encoding.ASCII.GetString(packet.Buffer));
        await echo.SendAsync(packet.Buffer, packet.RemoteEndPoint);
        Assert.Equal(PortOutcome.Open, (await udp).Outcome);
        var noAnswer = sender.SendUdpAsync(target, Port(silent.Client.LocalEndPoint), default);

        var port = Port(tcp.LocalEndpoint);
        tcp.Stop();
        Assert.Equal(PortOutcome.Closed, (await sender.ConnectAsync(target, port, default)).Outcome);
        Assert.Equal(PortOutcome.NoAnswer, (await noAnswer).Outcome);
        Assert.Equal(PingOutcome.Reply, (await sender.PingAsync(target, 32, allowsFragments: true, default)).Outcome);
        Assert.Equal(HopOutcome.Arrived, (await sender.SendHopAsync(target, 1, default)).Outcome);

        // Según la configuración de Windows, el rechazo UDP de un puerto cerrado llega o se queda en silencio.
        Assert.Contains((await sender.SendUdpAsync(target, port, default)).Outcome, new[] { PortOutcome.Closed, PortOutcome.NoAnswer });

        static int Port(EndPoint? end) => ((IPEndPoint)end!).Port;
    }

    [Fact]
    public async Task Detail_ExplainsRefusal()
    {
        probe.OnInspect = new(PortOutcome.Closed, 2000, 10061);
        var summary = await Runner.InspectAsync(Target with { All = ["192.0.2.10", "192.0.2.11"] }, 22, lines.Add, default);

        Assert.True(summary.IsWarning);
        Assert.Contains("nada escucha", summary.Value);
        Assert.Contains("192.0.2.11", Line("Direcciones"));
        Assert.Contains("10061 (WSAECONNREFUSED)", Line("Código"));
        Assert.Contains("Connection refused", Line("En netcat"));
        Assert.NotEmpty(Line("Qué mirar"));
    }

    [Fact]
    public async Task Detail_ExplainsTimeoutAndUnknownCodes()
    {
        probe.OnInspect = new(PortOutcome.NoAnswer, 4000);
        await Runner.InspectAsync(Target, 22, lines.Add, default);
        Assert.StartsWith("Ninguno", Line("Código"));
        Assert.Contains("timed out", Line("En netcat"));

        lines.RemoveAll(_ => true);
        probe.OnInspect = new(PortOutcome.Unreachable, 1, 12345);
        Assert.Contains("No se ha podido", (await Runner.InspectAsync(Target, 22, lines.Add, default)).Value);
        Assert.Contains("12345", Line("Código"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Probe_StopsWaitingWhenCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sending = new NetworkProbe().SendHopAsync(new ProbeTarget("este equipo", "127.0.0.1", IsV4: true), 1, cancellation.Token);
        cancellation.Cancel();
        try
        {
            await sending;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.InRange(watch.ElapsedMilliseconds, 0, 1500);
    }

    [Theory]
    [InlineData(GreetingOutcome.Silent, null, false, "acepta conexiones")]
    [InlineData(GreetingOutcome.Closed, null, true, "cierra la conexión")]
    [InlineData(GreetingOutcome.Broken, 10054, true, "se corta")]
    public async Task Detail_ExplainsWhatHappensAfterConnecting(GreetingOutcome greeting, int? code, bool warns, string expected)
    {
        probe.OnInspect = new(PortOutcome.Open, 5, code) { Local = "192.0.2.1:50000", Greeting = greeting };
        var summary = await Runner.InspectAsync(Target, 22, lines.Add, default);
        Assert.Equal(warns, summary.IsWarning);
        Assert.Contains(expected, summary.Value);
        Assert.NotEmpty(Line("Significa"));
    }

    [Fact]
    public async Task Detail_CleansGreeting()
    {
        async Task<string> Greet(byte[] data)
        {
            lines.RemoveAll(_ => true);
            probe.OnInspect = new(PortOutcome.Open, 5) { Greeting = GreetingOutcome.Received, Data = data };
            await Runner.InspectAsync(Target, 22, lines.Add, default);
            return Line("El servicio dice");
        }

        Assert.Equal("SSH-2.0-Ejemplo", await Greet("SSH-2.0-Ejemplo\r\n"u8.ToArray()));
        Assert.Equal("220 correo de ejemplo listo", await Greet("220 correo de ejemplo listo \u001b[31m\r\n"u8.ToArray()));
        Assert.Contains("6 bytes que no son texto", await Greet([0xFF, 0xFB, 1, 0xFF, 0xFB, 3]));
        Assert.Equal(201, (await Greet([.. Enumerable.Repeat((byte)65, 500)])).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("80,443")]
    [InlineData("80-81")]
    public void ParseSinglePort_RejectsOthers(string text) => Assert.Throws<FormatException>(() => ProbeRunner.ParseSinglePort(text));

    [Fact]
    public void Codes_MatchWindows() => Assert.All(ConnectionCodes.All, code =>
    {
        Assert.True(Enum.IsDefined((SocketError)code), $"{code}");
        Assert.NotNull(ConnectionCodes.Find(code));
    });

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Detail_ChecksThisComputer()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        var sender = new NetworkProbe();
        var target = await sender.FindAsync("127.0.0.1", default);

        var greeted = sender.InspectAsync(target, port, default);
        using (var client = await tcp.AcceptTcpClientAsync())
        {
            await client.GetStream().WriteAsync("hola\r\n"u8.ToArray());
            var detail = await greeted;
            Assert.Equal((GreetingOutcome.Received, "hola\r\n"), (detail.Greeting, System.Text.Encoding.ASCII.GetString(detail.Data)));
            Assert.StartsWith("127.0.0.1:", detail.Local);

            // No se ha enviado nada: solo llega el cierre.
            Assert.Equal(0, await client.GetStream().ReadAsync(new byte[10]));
        }

        var closed = sender.InspectAsync(target, port, default);
        (await tcp.AcceptTcpClientAsync()).Dispose();
        Assert.Equal(GreetingOutcome.Closed, (await closed).Greeting);
        Assert.Equal(GreetingOutcome.Silent, (await sender.InspectAsync(target, port, default)).Greeting);
        tcp.Stop();
        Assert.Equal((PortOutcome.Closed, 10061), await Refused());

        async Task<(PortOutcome, int?)> Refused() => await sender.InspectAsync(target, port, default) is var last ? (last.Outcome, last.Code) : default;
    }

    [Fact]
    public async Task Route_ExplainsEachHopUntilTheTarget()
    {
        probe.OnHop = hops => hops switch
        {
            1 => new(HopOutcome.Passed, "192.168.1.1", 1),
            2 => new(HopOutcome.NoAnswer),
            3 => new(HopOutcome.Passed, "203.0.113.5", 9) { Network = "Internet" },
            _ => new(HopOutcome.Arrived, Target.Address, 12),
        };

        var summary = await Runner.TraceAsync(Target, lines.Add, default);

        Assert.Equal(["Destino", "Salto 1", "Salto 2", "Salto 3", "Salto 4"], lines.Select(line => line.Name));
        Assert.Contains("tu router", Line("Salto 1"));
        Assert.Contains("solo calla", Line("Salto 2"));
        Assert.Contains("203.0.113.5 · 9 ms · Internet", Line("Salto 3"));
        Assert.Contains("Es el destino", Line("Salto 4"));
        Assert.False(summary.IsWarning);
        Assert.Contains("en 4 saltos. Un salto no contesta", summary.Value);
        Assert.InRange(probe.Hops, 5, ProbeRunner.MaxPackets);
    }

    [Fact]
    public async Task Route_ShowsCleanRouterNames()
    {
        probe.Names["10.0.0.1"] = "uno.example.net\u001b[31m\n";
        probe.Names["10.0.0.2"] = new string('a', 300);
        probe.Names["10.0.0.3"] = "10.0.0.3";
        probe.Names[Target.Address] = "destino.example.net";
        probe.OnHop = hops => hops is >= 1 and <= 4 ? new(HopOutcome.Passed, $"10.0.0.{hops}", 1) : new(HopOutcome.Arrived, Target.Address, 2);

        await Runner.TraceAsync(Target, lines.Add, default);

        Assert.StartsWith("10.0.0.1 (uno.example.net) · 1 ms", Line("Salto 1"));
        Assert.StartsWith($"10.0.0.2 ({new string('a', 100)}…) · ", Line("Salto 2"));
        Assert.StartsWith("10.0.0.3 · ", Line("Salto 3"));
        Assert.StartsWith("10.0.0.4 · ", Line("Salto 4"));
        Assert.StartsWith("192.0.2.10 (destino.example.net) · ", Line("Salto 5"));
    }

    [Fact]
    public async Task Route_SaysHowFarItGotWithoutClaimingACut()
    {
        probe.OnHop = hops => hops is 1 or 2 ? new(HopOutcome.Passed, $"10.0.0.{hops}", 1) : new(HopOutcome.NoAnswer);

        var summary = await Runner.TraceAsync(Target, lines.Add, default);

        Assert.True(summary.IsWarning);
        Assert.Contains("hasta el salto 2 (10.0.0.2)", summary.Value);
        Assert.Contains("que es habitual", summary.Value);

        // El directo, dos que contestan, cinco callados y los que ya habían salido a la vez.
        Assert.InRange(probe.Hops, 8, 12);
    }

    [Fact]
    public async Task Route_KeepsToTheLimitWhenTheTargetIsFar()
    {
        probe.OnHop = hops => hops == 128 ? new(HopOutcome.Arrived, Target.Address, 90) : new(HopOutcome.NoAnswer);
        var summary = await Runner.TraceAsync(Target, lines.Add, default);
        Assert.Equal(ProbeRunner.MaxPackets, probe.Hops);
        Assert.False(summary.IsWarning);
        Assert.Contains("El destino contesta, pero", summary.Value);
    }

    [Fact]
    public async Task Route_ExplainsRefusalLoopsAndNoConnection()
    {
        probe.OnHop = hops => hops switch
        {
            1 or 3 => new(HopOutcome.Passed, "10.0.0.1", 1),
            2 => new(HopOutcome.Passed, "10.0.0.2", 1),
            _ => new(HopOutcome.Refused, "10.0.0.3", 1),
        };
        var summary = await Runner.TraceAsync(Target, lines.Add, default);
        Assert.Contains("dando vueltas", Line("Salto 3"));
        Assert.DoesNotContain("dando vueltas", Line("Salto 2"));
        Assert.Contains("Se queda en el salto 4 (10.0.0.3)", summary.Value);
        Assert.True(summary.IsWarning);

        probe.OnHop = _ => new(HopOutcome.NoAnswer);
        Assert.Contains("ni siquiera el primer salto", (await Runner.TraceAsync(Target, _ => { }, default)).Value);

        probe.OnHop = _ => new(HopOutcome.NotSent);
        Assert.Contains("no ha podido salir", (await Runner.TraceAsync(Target, _ => { }, default)).Value);
    }

    [Theory]
    [InlineData("192.168.1.1", "Red privada")]
    [InlineData("172.16.0.1", "Red privada")]
    [InlineData("172.32.0.1", "Internet")]
    [InlineData("100.64.0.1", "Red interna del proveedor")]
    [InlineData("100.128.0.1", "Internet")]
    [InlineData("fd00::1", "Red privada")]
    [InlineData("fe80::1", "Red privada")]
    [InlineData("2001:db8::1", "Internet")]
    [InlineData("", "Red desconocida")]
    public void Route_ClassifiesNetworks(string address, string expected) => Assert.StartsWith(expected, NetworkProbe.DescribeNetwork(address));

    private string Line(string name) => lines.First(line => line.Name == name).Value;

    private ProbePanel Panel() => new(probe, isAllowed: true, TimeSpan.Zero);

    private sealed class FakeProbe : INetworkProbe
    {
        private int atOnce;

        public Func<int, int, PingResult> OnPing { get; set; } = (_, _) => new(PingOutcome.Reply, 1);

        public Func<int, Task<PortResult>> OnPort { get; set; } = _ => Task.FromResult(new PortResult(PortOutcome.Open, 1));

        public Func<CancellationToken, Task> OnWait { get; set; } = _ => Task.CompletedTask;

        public int Pings { get; set; }

        public int Searches { get; private set; }

        public int MostAtOnce { get; private set; }

        public bool AllowedFragments { get; private set; }

        public Task<ProbeTarget> FindAsync(string host, CancellationToken cancellation)
        {
            Searches++;
            return Task.FromResult(Target);
        }

        public async Task<PingResult> PingAsync(ProbeTarget target, int size, bool allowsFragments, CancellationToken cancellation)
        {
            await OnWait(cancellation);
            AllowedFragments |= allowsFragments;
            return OnPing(size, ++Pings);
        }

        public Func<int, HopResult> OnHop { get; set; } = _ => new(HopOutcome.NoAnswer);

        public int Hops { get; private set; }

        public Dictionary<string, string> Names { get; } = [];

        public Task<string> FindNameAsync(string address, CancellationToken cancellation) => Task.FromResult(Names.GetValueOrDefault(address, ""));

        public async Task<HopResult> SendHopAsync(ProbeTarget target, int hops, CancellationToken cancellation)
        {
            await OnWait(cancellation);
            Hops++;
            return OnHop(hops);
        }

        public async Task<PortResult> ConnectAsync(ProbeTarget target, int port, CancellationToken cancellation)
        {
            lock (this)
            {
                MostAtOnce = Math.Max(MostAtOnce, ++atOnce);
            }

            try
            {
                await OnWait(cancellation);
                return await OnPort(port);
            }
            finally
            {
                lock (this)
                {
                    atOnce--;
                }
            }
        }

        public ConnectionDetail OnInspect { get; set; } = new(PortOutcome.Open, 1);

        public Task<ConnectionDetail> InspectAsync(ProbeTarget target, int port, CancellationToken cancellation) => Task.FromResult(OnInspect);

        public Task<PortResult> SendUdpAsync(ProbeTarget target, int port, CancellationToken cancellation) => OnPort(port);
    }
}
