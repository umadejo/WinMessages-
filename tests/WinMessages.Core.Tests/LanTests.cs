using System.Collections.Concurrent;
using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>Con redes y dispositivos inventados: no se envía nada, salvo a este mismo equipo.</summary>
public class LanTests
{
    private const string RouterMac = "00-00-5E-00-53-01";
    private static readonly LanNetwork Home = Network("192.168.1.20", "255.255.255.0");

    [Theory]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.1.1", "192.168.1.254", false)]
    [InlineData("192.168.1.20", "255.255.255.248", "192.168.1.17", "192.168.1.22", false)]
    [InlineData("172.16.5.9", "255.255.252.0", "172.16.4.1", "172.16.7.254", false)]
    [InlineData("10.20.30.40", "255.0.0.0", "10.20.28.0", "10.20.31.255", true)]
    [InlineData("10.0.0.5", "255.255.0.0", "10.0.0.1", "10.0.3.255", true)]
    [InlineData("10.0.255.5", "255.255.0.0", "10.0.252.0", "10.0.255.254", true)]
    public void Range_StaysInTheNetworkAndUnderTheLimit(string address, string mask, string first, string last, bool isPartial)
    {
        var range = LanRange.Create(Network(address, mask));
        Assert.Equal((first, last, isPartial), (LanRange.ToAddress(range.First), LanRange.ToAddress(range.Last), range.IsPartial));
        Assert.InRange(range.Last - range.First + 1, 2u, (uint)LanRange.MaxAddresses);
    }

    [Theory]
    [InlineData("203.0.113.5", "255.255.255.0")]
    [InlineData("172.32.0.5", "255.255.255.0")]
    [InlineData("172.15.0.5", "255.255.255.0")]
    [InlineData("100.64.0.5", "255.255.255.0")]
    [InlineData("169.254.3.5", "255.255.0.0")]
    [InlineData("127.0.0.1", "255.0.0.0")]
    [InlineData("192.168.1.5", "255.255.255.255")]
    [InlineData("192.168.1.5", "255.255.255.254")]
    [InlineData("192.168.1.5", "255.0.255.0")]
    [InlineData("192.168.1", "255.255.255.0")]
    [InlineData("192.168.1.256", "255.255.255.0")]
    [InlineData("fe80::1", "64")]
    [InlineData("", "")]
    public async Task Search_RefusesOtherNetworksWithoutSending(string address, string mask)
    {
        var lan = new FakeLan();
        await Assert.ThrowsAsync<ProbeException>(() => Scan(lan, Network(address, mask)));
        Assert.Empty(lan.Asked);
    }

    [Fact]
    public async Task Search_AsksEachAddressOnceAndNotItself()
    {
        var lan = new FakeLan();
        var progress = new List<(int Asked, int Total)>();
        await new LanScanner(lan, lan, TimeSpan.Zero).ScanAsync(Home, (asked, total, _) => progress.Add((asked, total)), default);
        Assert.Equal(253, lan.Asked.Count);
        Assert.Equal(253, lan.Asked.Distinct().Count());
        Assert.DoesNotContain("192.168.1.20", lan.Asked);
        Assert.DoesNotContain("192.168.1.0", lan.Asked);
        Assert.DoesNotContain("192.168.1.255", lan.Asked);
        Assert.InRange(lan.MostAtOnce, 1, LanScanner.AtOnce);
        Assert.Equal((0, 253), progress[0]);
        Assert.Equal((253, 253), progress[^1]);
    }

    [Fact]
    public async Task Search_FindsDevicesThatDoNotAnswerPings()
    {
        var lan = new FakeLan { Answering = ["192.168.1.1", "192.168.1.100"] };
        lan.Reads.Enqueue([
            new("192.168.1.1", RouterMac, NeighborState.Confirmed),
            new("192.168.1.9", "02-00-00-00-00-09", NeighborState.Confirmed),
            new("192.168.1.30", "00-00-5E-00-53-30", NeighborState.Gone),
            new("192.168.9.9", "00-00-5E-00-53-99", NeighborState.Confirmed),
        ]);

        // Al final, Windows ya da por antiguo al que confirmó al principio.
        lan.Reads.Enqueue([new("192.168.1.9", "02-00-00-00-00-09", NeighborState.Gone), new("192.168.1.100", "00-00-5E-00-53-64", NeighborState.Seen)]);
        var found = await Scan(lan, Home);
        Assert.Equal(["192.168.1.1", "192.168.1.9", "192.168.1.20", "192.168.1.100"], found.Devices.Select(item => item.Address));
        Assert.Equal([LanAnswer.Ping, LanAnswer.Present, LanAnswer.Ping, LanAnswer.Ping], found.Devices.Select(item => item.Answer));
        Assert.Equal("00-00-5E-00-53-64", found.Devices[3].PhysicalAddress);
        Assert.Equal(3, lan.Named.Count);
    }

    [Theory]
    [InlineData(NeighborState.Confirmed, LanAnswer.Present)]
    [InlineData(NeighborState.Seen, LanAnswer.Seen)]
    [InlineData(NeighborState.Gone, null)]
    public async Task Search_ChecksAgainWhatWindowsOnlyRemembered(NeighborState later, LanAnswer? expected)
    {
        var lan = new FakeLan();
        for (var block = 0; block < 4; block++)
        {
            lan.Reads.Enqueue([new("192.168.1.9", "00-00-5E-00-53-09", NeighborState.Seen)]);
        }

        lan.Reads.Enqueue([new("192.168.1.9", "00-00-5E-00-53-09", later)]);
        Assert.Equal(expected, (await Scan(lan, Home)).Devices.FirstOrDefault(item => item.Address == "192.168.1.9")?.Answer);
    }

    [Fact]
    public async Task Search_IgnoresAddressesTheRouterAnswersFor()
    {
        var lan = new FakeLan { Answering = ["192.168.1.1"] };
        lan.Reads.Enqueue([.. Enumerable.Range(1, 10).Select(last => new Neighbor($"192.168.1.{last}", RouterMac, NeighborState.Confirmed))]);
        var found = await Scan(lan, Home);
        Assert.Equal((2, 9), (found.Devices.Count, found.Echoes));
        Assert.Contains("9 direcciones más", LanReport.Create(found).Notice);
    }

    [Fact]
    public void Report_ExplainsEachDevice()
    {
        var report = Report(
            new("192.168.1.1", RouterMac, "router.lan", LanAnswer.Ping),
            new("192.168.1.9", "DA-00-00-00-00-09", "", LanAnswer.Present),
            new("192.168.1.20", "00-00-5E-00-53-20", "EQUIPO", LanAnswer.Ping),
            new("192.168.1.30", "00-00-5E-00-53-30", "", LanAnswer.Seen),
            new("192.168.1.31", "00-00-5E-00-53-30", "", LanAnswer.Ping),
            new("192.168.1.32", "", "", LanAnswer.Ping));
        Assert.Equal(["Router", "MAC privada", "Este equipo", "", "", ""], report.Rows.Select(row => row.Role));
        Assert.Contains("no indica un intruso", report.Rows[1].Detail);
        Assert.Contains("no contesta al ping", report.Rows[1].Detail);
        Assert.Equal("Es este equipo.", report.Rows[2].Detail);
        Assert.Contains("puede haberse ido", report.Rows[3].Detail);
        Assert.Contains("2 direcciones con esta misma MAC", report.Rows[4].Detail);
        Assert.DoesNotContain("misma MAC", report.Rows[5].Detail);
        Assert.Equal("(desconocida)", report.Rows[5].PhysicalAddress);
        Assert.True(report.Rows[1].Order < report.Rows[2].Order);
        Assert.Empty(report.Notice);
        Assert.Contains("wifi", LanReport.Limits);
    }

    [Theory]
    [InlineData("02-00-00-00-00-01", true)]
    [InlineData("DE-00-00-00-00-01", true)]
    [InlineData("00-00-5E-00-53-01", false)]
    [InlineData("AC-00-00-00-00-01", false)]
    [InlineData("", false)]
    [InlineData("x", false)]
    [InlineData("zz-00", false)]
    public void PrivateAddresses_AreRecognised(string address, bool expected) => Assert.Equal(expected, LanReport.IsPrivate(address));

    [Fact]
    public async Task Names_AreCleanedAndCut()
    {
        var lan = new FakeLan { Answering = ["192.168.1.1", "192.168.1.2", "192.168.1.3"] };
        lan.Names["192.168.1.1"] = "malo\u001b[31m\n\u202Eequipo";
        lan.Names["192.168.1.2"] = new string('a', 5000);
        lan.Names["192.168.1.3"] = "192.168.1.3";
        var names = (await Scan(lan, Home)).Devices.Select(item => item.Name).ToList();
        Assert.DoesNotContain(names[0], char.IsControl);
        Assert.InRange(names[1].Length, 1, 101);
        Assert.Empty(names[2]);
    }

    [Fact]
    public async Task Panel_SendsNothingUntilAskedAndKeepsTheListWhenCancelled()
    {
        var lan = new FakeLan { Answering = ["192.168.1.1"] };
        var panel = new LanPanel(lan, lan, isAllowed: true, TimeSpan.Zero);
        Assert.False(panel.SearchCommand.CanExecute(null));
        await panel.OpenAsync();
        Assert.Empty(lan.Asked);
        Assert.NotEmpty(panel.Empty);
        Assert.True(panel.SearchCommand.CanExecute(null));

        await panel.SearchAsync();
        Assert.Contains("2 dispositivos", panel.Status);
        Assert.Empty(panel.Empty);
        Assert.Contains("192.168.1.1\t", panel.Text);
        panel.SelectedRow = panel.Rows[0];
        var list = panel.Rows;

        lan.OnAsk = token => Task.Delay(Timeout.Infinite, token);
        var search = panel.SearchAsync();
        Assert.True(panel.IsRunning);
        Assert.False(panel.CanChoose);
        panel.CancelCommand.Execute(null);
        await search;
        Assert.Contains("cancelada", panel.Status);
        Assert.Equal(2, panel.Rows.Count);

        lan.OnAsk = _ => Task.CompletedTask;
        await panel.SearchAsync();
        Assert.Same(list, panel.Rows);
        Assert.Equal("192.168.1.1", panel.SelectedRow?.Address);
    }

    [Fact]
    public async Task Panel_NeverSearchesAsAdministrator()
    {
        var lan = new FakeLan();
        var panel = new LanPanel(lan, lan, isAllowed: false, TimeSpan.Zero);
        await panel.OpenAsync();
        await panel.SearchAsync();
        Assert.Empty(lan.Asked);
        Assert.False(panel.SearchCommand.CanExecute(null));
        Assert.Contains("administrador", panel.Status);
    }

    [Fact]
    public async Task Panel_ExplainsWhenThereIsNoNetwork()
    {
        var lan = new FakeLan { Networks = [] };
        var panel = new LanPanel(lan, lan, isAllowed: true, TimeSpan.Zero);
        await panel.OpenAsync();
        Assert.Contains("no está conectado", panel.Status);
        Assert.False(panel.SearchCommand.CanExecute(null));

        lan.Networks = [Network("203.0.113.5", "255.255.255.0")];
        await panel.OpenAsync();
        await panel.SearchAsync();
        Assert.Contains("redes privadas", panel.Status);
        Assert.Empty(lan.Asked);
    }

    // Solo pregunta a Windows y a este mismo equipo.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task RealReader_GivesUsableNetworks()
    {
        var reader = new NetworkReader();
        foreach (var network in reader.ReadNetworks())
        {
            Assert.NotNull(LanRange.ToNumber(network.Address));
            Assert.NotNull(LanRange.ToNumber(network.Gateway));
            Assert.All(reader.ReadNeighbors(network.Index).Where(item => item.State != NeighborState.Gone), item => Assert.Matches("^([0-9A-F]{2}-)+[0-9A-F]{2}$", item.PhysicalAddress));
        }

        if (!Environment.IsPrivilegedProcess)
        {
            Assert.True(await new NetworkProbe().AskAsync("127.0.0.1", default));
        }
    }

    private static LanNetwork Network(string address, string mask) =>
        new("Red de prueba", "wifi", 7, address, mask, "192.168.1.1") { Computer = "EQUIPO", PhysicalAddress = "00-00-5E-00-53-20" };

    private static LanReport Report(params LanDevice[] devices) => LanReport.Create(new(DateTime.Now, Home, LanRange.Create(Home), devices));

    private static Task<LanSnapshot> Scan(FakeLan lan, LanNetwork network) =>
        new LanScanner(lan, lan, TimeSpan.Zero).ScanAsync(network, (_, _, _) => { }, default);

    private sealed class FakeLan : ILanReader, ILanProbe
    {
        private int atOnce;

        public IReadOnlyList<LanNetwork> Networks { get; set; } = [Home];

        public HashSet<string> Answering { get; init; } = [];

        public Dictionary<string, string> Names { get; } = [];

        public Queue<IReadOnlyList<Neighbor>> Reads { get; } = [];

        public Func<CancellationToken, Task> OnAsk { get; set; } = _ => Task.CompletedTask;

        public ConcurrentQueue<string> Asked { get; } = [];

        public ConcurrentQueue<string> Named { get; } = [];

        public int MostAtOnce { get; private set; }

        public IReadOnlyList<LanNetwork> ReadNetworks() => Networks;

        public IReadOnlyList<Neighbor> ReadNeighbors(int index) => Reads.TryDequeue(out var next) ? next : [];

        public async Task<bool> AskAsync(string address, CancellationToken cancellation)
        {
            Asked.Enqueue(address);
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref atOnce));
            await Task.Yield();
            await OnAsk(cancellation);
            Interlocked.Decrement(ref atOnce);
            return Answering.Contains(address);
        }

        public Task<string> FindNameAsync(string address, CancellationToken cancellation)
        {
            Named.Enqueue(address);
            return Task.FromResult(Names.GetValueOrDefault(address, ""));
        }
    }
}
