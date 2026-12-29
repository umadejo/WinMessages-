using WinMessages.App;

namespace WinMessages.Core.Tests;

public class NetworkTests
{
    private static readonly AdapterCounters Clean = new(50_000, 40_000, 0, 0, 0, 0);

    // Direcciones reservadas para documentación.
    private static readonly NetworkAdapter Cable = new("{1}", "Ethernet", "Adaptador de ejemplo", "Ethernet")
    {
        Addresses = [new("192.0.2.10", "255.255.255.0", IsV4: true), new("2001:db8::10", "64", IsV4: false)],
        Gateways = ["192.0.2.1"],
        DnsServers = ["192.0.2.1", "192.0.2.2"],
        UsesDhcp = true,
        DhcpServers = ["192.0.2.1"],
        PhysicalAddress = "00-00-5E-00-53-01",
        Speed = 1_000_000_000,
        Mtu = 1500,
        JumboPacket = 1514,
        Counters = Clean,
    };

    [Fact]
    public void Report_ShowsAdapterDataWithoutWarnings()
    {
        var report = NetworkReport.Create(Take(Cable));

        Assert.Empty(report.Warnings);
        Assert.Equal("Ethernet", report.Sections[1].Title);
        Assert.Equal("192.0.2.10", Value(report, "Dirección IPv4"));
        Assert.Equal("255.255.255.0", Value(report, "Máscara"));
        Assert.Equal("192.0.2.1", Value(report, "Puerta de enlace"));
        Assert.Equal("192.0.2.1, 192.0.2.2", Value(report, "Servidores DNS"));
        Assert.Equal("Sí, de 192.0.2.1", Value(report, "DHCP"));
        Assert.Equal("2001:db8::10/64", Value(report, "Direcciones IPv6"));
        Assert.Equal("1 Gbps", Value(report, "Velocidad"));
        Assert.Equal("1500 bytes", Value(report, "Tamaño máximo (MTU)"));
        Assert.Equal("Desactivados", Value(report, "Jumbo frames"));
        Assert.All(report.Sections.SelectMany(section => section.Rows), row => Assert.Equal("", row.Change));
        Assert.Contains("  Máscara: 255.255.255.0", report.ToText());
    }

    [Fact]
    public void Report_ToleratesMissingData()
    {
        var report = NetworkReport.Create(new NetworkSnapshot(
            DateTime.Now, "EQUIPO", [new("{1}", "Otro", "Adaptador", "Ethernet")], null, null, ["ventana TCP: error de prueba"]));

        Assert.Empty(report.Warnings);
        Assert.Equal("No tiene", Value(report, "Dirección IPv4"));
        Assert.Equal("No se conoce", Value(report, "Velocidad"));
        Assert.Equal("No se pueden leer", Value(report, "Paquetes"));
        Assert.Equal("ventana TCP: error de prueba", Value(report, "Sin leer"));
    }

    [Fact]
    public void Report_WarnsWithoutAdapters() =>
        Assert.Contains("ningún adaptador", Assert.Single(NetworkReport.Create(Take()).Warnings));

    [Fact]
    public void Report_PutsAdaptersWithGatewayFirst()
    {
        var report = NetworkReport.Create(Take(Cable with { Id = "{2}", Name = "Virtual", Gateways = [] }, Cable));
        Assert.Equal(["Este equipo", "Ethernet", "Virtual"], report.Sections.Select(section => section.Title));
    }

    [Theory]
    [InlineData(TcpWindow.Normal, 0)]
    [InlineData(TcpWindow.Disabled, 1)]
    [InlineData(TcpWindow.HighlyRestricted, 1)]
    [InlineData(TcpWindow.Restricted, 1)]
    [InlineData(TcpWindow.Experimental, 1)]
    public void Report_ChecksTcpWindow(TcpWindow window, int warnings) =>
        Assert.Equal(warnings, NetworkReport.Create(Take(Cable) with { Window = window }).Warnings.Count);

    [Theory]
    [InlineData(1500, 1514, 0)]
    [InlineData(1492, 1500, 0)]
    [InlineData(9000, 9014, 0)]
    [InlineData(1500, 9014, 1)]
    [InlineData(9000, 1514, 1)]
    [InlineData(1200, 1514, 1)]
    [InlineData(1500, null, 0)]
    public void Report_ChecksSizes(int mtu, int? jumbo, int warnings) =>
        Assert.Equal(warnings, NetworkReport.Create(Take(Cable with { Mtu = mtu, JumboPacket = jumbo })).Warnings.Count);

    [Fact]
    public void Report_WarnsAboutAutomaticAddress()
    {
        var unassigned = Cable with { Gateways = [], Addresses = [new("169.254.1.2", "255.255.0.0", IsV4: true)] };
        var report = NetworkReport.Create(Take(unassigned));
        Assert.Contains("169.254", Assert.Single(report.Warnings));
        Assert.True(Row(report, "Dirección IPv4").IsWarning);

        // Con otra conexión en marcha solo se explica.
        report = NetworkReport.Create(Take(Cable, unassigned with { Id = "{2}" }));
        Assert.Empty(report.Warnings);
        Assert.Contains("169.254", Value(report, "Nota"));
    }

    [Fact]
    public void Report_ComparesWithPrevious()
    {
        var before = Take(Cable);
        var now = Take(Cable with { Gateways = ["192.0.2.254"], Counters = Clean with { PacketsReceived = 50_010, PacketsSent = 5 } });

        var report = NetworkReport.Create(now, before);

        Assert.Equal("antes: 192.0.2.1", Row(report, "Puerta de enlace").Change);
        Assert.Equal("", Row(report, "Máscara").Change);
        Assert.Equal("+10", Row(report, "Paquetes recibidos").Change);
        Assert.Equal("ha vuelto a empezar", Row(report, "Paquetes enviados").Change);
        Assert.Equal("sin cambios", Row(report, "Recibidos con error").Change);
    }

    [Fact]
    public void Report_JudgesRecentTrafficIfThereIsEnough()
    {
        // Muchos errores antiguos, ninguno nuevo.
        var old = Take(Cable with { Counters = Clean with { ReceivedErrors = 5_000 } });
        Assert.Contains("desde que arrancó", Assert.Single(NetworkReport.Create(old).Warnings));
        var healthy = Take(Cable with { Counters = Clean with { ReceivedErrors = 5_000, PacketsReceived = 60_000 } });
        Assert.Empty(NetworkReport.Create(healthy, old).Warnings);

        // Pocos en total, pero todos de ahora.
        var start = Take(Cable) with { Tcp = new TcpCounters(10_000_000, 0) };
        var losing = start with { Tcp = new TcpCounters(10_002_000, 200) };
        Assert.Contains("desde la toma anterior", Assert.Single(NetworkReport.Create(losing, start).Warnings));
    }

    [Fact]
    public void Report_IgnoresSharesOfFewPackets() =>
        Assert.Empty(NetworkReport.Create(Take(Cable with { Counters = new(20, 20, 5, 5, 5, 5) })).Warnings);

    [Fact]
    public async Task Panel_ReadsOnceOnOpeningAndThenOnlyOnRequest()
    {
        var reader = new FakeReader(() => Take(Cable));
        var model = new MainViewModel(new NoSource(), new NoSource(), new NoElevation(), new NoBrowser(), network: reader);
        Assert.Equal(0, reader.Reads);

        model.View = 1;
        await Finish(model.Network);
        model.View = 0;
        model.View = 1;
        await Finish(model.Network);
        Assert.Equal(1, reader.Reads);
        Assert.True(model.Network.HasReport);

        model.RefreshViewCommand.Execute(null);
        await Finish(model.Network);
        Assert.Equal(2, reader.Reads);
        Assert.Contains("Cambios desde", model.Network.Status);
        Assert.Equal("", model.Status);
    }

    [Fact]
    public async Task Panel_KeepsLastReportOnFailureAndCancel()
    {
        var reader = new FakeReader(() => Take(Cable));
        var panel = new NetworkPanel(reader);
        await panel.RefreshAsync();
        var text = panel.Text;

        reader.OnRead = () => throw new InvalidOperationException("prueba");
        await panel.RefreshAsync();
        Assert.Contains("No se puede leer la red", panel.Status);
        Assert.Equal(text, panel.Text);

        using var gate = new ManualResetEventSlim();
        reader.OnRead = () =>
        {
            gate.Wait();
            return Take();
        };
        var reading = panel.RefreshAsync();
        Assert.False(panel.RefreshCommand.CanExecute(null));
        panel.CancelCommand.Execute(null);
        await reading;
        gate.Set();
        Assert.Contains("cancelada", panel.Status);
        Assert.Equal(text, panel.Text);
        Assert.True(panel.RefreshCommand.CanExecute(null));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsThisComputer()
    {
        var snapshot = new NetworkReader().Read();

        Assert.Empty(snapshot.Problems);
        Assert.NotNull(snapshot.Tcp);
        Assert.NotNull(snapshot.Window);
        Assert.All(snapshot.Adapters, adapter => Assert.NotNull(adapter.Counters));
        Assert.NotEmpty(NetworkReport.Create(snapshot, snapshot).ToText());
    }

    private static async Task Finish(NetworkPanel panel)
    {
        for (var attempt = 0; panel.IsReading && attempt < 200; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(panel.IsReading);
    }

    private static NetworkSnapshot Take(params NetworkAdapter[] adapters) =>
        new(new DateTime(2026, 12, 27, 12, 0, 0), "EQUIPO", adapters, new TcpCounters(100_000, 100), TcpWindow.Normal, []);

    private static NetworkRow Row(NetworkReport report, string name) => report.Sections.SelectMany(section => section.Rows).First(row => row.Name == name);

    private static string Value(NetworkReport report, string name) => Row(report, name).Value;

    private sealed class FakeReader(Func<NetworkSnapshot> read) : INetworkReader
    {
        public Func<NetworkSnapshot> OnRead { get; set; } = read;

        public int Reads { get; private set; }

        public NetworkSnapshot Read()
        {
            Reads++;
            return OnRead();
        }
    }

    private sealed class NoSource : IEventSource, IEventXmlSource
    {
        public IEnumerable<EventEntry> Read(string channel, EventFilter filter) => [];

        public string? ReadXml(EventEntry entry) => null;
    }

    private sealed class NoElevation : IElevation
    {
        public bool IsElevated => false;

        public bool Restart(IEnumerable<string> arguments) => false;
    }

    private sealed class NoBrowser : IBrowser
    {
        public void ShowInExplorer(string path) => throw new NotSupportedException();
        

        public void OpenFolder(string path) => throw new NotSupportedException();

        public void OpenUpdates()
        {
        }

        public void Open(Uri address) => throw new InvalidOperationException();
    }
}
