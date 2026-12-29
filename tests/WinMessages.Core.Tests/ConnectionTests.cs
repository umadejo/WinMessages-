using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ConnectionTests
{
    private static readonly Dictionary<int, ProcessDetail> Programs = new()
    {
        [4] = new("System", "", []),
        [100] = new("navegador.exe", @"C:\Programas\navegador.exe", []),
        [200] = new("svchost.exe", "", ["Cliente DNS", "Otro servicio"]),
    };

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("192.0.2.10")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1:0:0:1")]
    [InlineData("2001:db8::1")]
    [InlineData("2001:db8:0:1:1:1:1:1")]
    [InlineData("2001:0:0:1:0:0:0:1")]
    [InlineData("2001:db8::")]
    [InlineData("::ffff:192.0.2.1")]
    public void Addresses_AreWrittenLikeWindowsDoes(string text)
    {
        var address = IPAddress.Parse(text);
        Assert.Equal(address.ToString(), ConnectionTable.FormatAddress(address.GetAddressBytes()));
    }

    [Fact]
    public void Addresses_MatchWindowsForAnyValue()
    {
        var random = new Random(3);
        for (var round = 0; round < 5000; round++)
        {
            var bytes = new byte[16];
            for (var group = 0; group < 8; group++)
            {
                if (random.Next(2) == 0)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(group * 2), (ushort)random.Next(1, 65536));
                }
            }

            // .NET escribe como IPv4 algunas direcciones antiguas que empiezan por ceros.
            bytes[0] = 0x20;
            Assert.Equal(new IPAddress(bytes).ToString(), ConnectionTable.FormatAddress(bytes));
        }
    }

    [Fact]
    public void Table_ReadsTcpAndUdpRows()
    {
        byte[] tcp = [.. Int(2), .. Int(5), 192, 0, 2, 1, 0xC8, 0x01, 0, 0, 203, 0, 113, 80, 0x01, 0xBB, 0, 0, .. Int(100),
            .. Int(2), 0, 0, 0, 0, 0x01, 0xBD, 9, 9, 0, 0, 0, 0, 7, 7, 0, 0, .. Int(4)];
        Assert.Equal(
            [new(true, "192.0.2.1", 51201, "203.0.113.80", 443, TcpState.Established, 100), new(true, "0.0.0.0", 445, "", 0, TcpState.Listening, 4)],
            ConnectionTable.Parse(tcp, isTcp: true, isV6: false));

        byte[] udp = [.. Int(1), .. IPAddress.Parse("fe80::1").GetAddressBytes(), .. Int(12), 0x14, 0xE9, 0, 0, .. Int(200)];
        Assert.Equal([new(false, "fe80::1%12", 5353, "", 0, TcpState.None, 200)], ConnectionTable.Parse(udp, isTcp: false, isV6: true));

        byte[] tcp6 = [.. Int(1), .. IPAddress.IPv6Loopback.GetAddressBytes(), .. Int(0), 0, 80, 0, 0, .. IPAddress.IPv6Loopback.GetAddressBytes(), .. Int(0), 0, 81, 0, 0, .. Int(8), .. Int(9)];
        Assert.Equal([new(true, "::1", 80, "::1", 81, TcpState.CloseWait, 9)], ConnectionTable.Parse(tcp6, isTcp: true, isV6: true));

        // Una tabla cortada no se lee más allá del final.
        Assert.Single(ConnectionTable.Parse(tcp.AsSpan(0, 40), isTcp: true, isV6: false));
        Assert.Empty(ConnectionTable.Parse([], isTcp: true, isV6: false));

        static byte[] Int(int value) => BitConverter.GetBytes(value);
    }

    [Fact]
    public void Report_ShowsEveryProgramThatSharesAPort()
    {
        var rows = Rows(Udp("0.0.0.0", 5353, 100), Udp("0.0.0.0", 5353, 200));
        Assert.Equal(["navegador.exe", "svchost.exe · Cliente DNS, Otro servicio"], rows.Select(row => row.Program));
        Assert.All(rows, row => Assert.Equal("5353 (mDNS)", row.LocalPort));
        Assert.Contains("Cliente DNS, Otro servicio", rows[1].Explanation);
    }

    [Theory]
    [InlineData("0.0.0.0", "de otros equipos por cualquier red")]
    [InlineData("::", "de otros equipos por cualquier red")]
    [InlineData("127.0.0.1", "solo de este equipo")]
    [InlineData("::1", "solo de este equipo")]
    [InlineData("192.0.2.1", "lleguen a la dirección 192.0.2.1")]
    public void Report_SaysWhoCanReachAnOpenPort(string address, string expected) =>
        Assert.Contains(expected, Assert.Single(Rows(Tcp(address, 445, TcpState.Listening, 4))).Explanation);

    [Fact]
    public void Report_ExplainsMissingProgramsAndEveryState()
    {
        Assert.Equal("(ninguno)", Rows(Tcp("192.0.2.1", 5000, TcpState.TimeWait, 0))[0].Program);
        Assert.Equal([100, 0], Rows(Tcp("192.0.2.1", 1, TcpState.TimeWait, 0), Udp("0.0.0.0", 2, 100)).Select(row => row.ProcessId));
        Assert.Equal("(programa ya cerrado)", Rows(Tcp("192.0.2.1", 5000, TcpState.Established, 999))[0].Program);
        Assert.Equal("(no se ha podido leer)", ConnectionReport.Create(new(DateTime.Now, [Udp("0.0.0.0", 5000, 100)], null))[0].Program);
        foreach (var state in Enum.GetValues<TcpState>().Where(state => state != TcpState.None))
        {
            var row = Rows(Tcp("192.0.2.1", 5000, state, 100))[0];
            Assert.DoesNotContain("Desconocido", row.State);
            Assert.EndsWith(".", row.Explanation);
        }

        Assert.Contains("Desconocido (99)", Rows(Tcp("192.0.2.1", 5000, (TcpState)99, 100))[0].State);
    }

    [Fact]
    public void Report_CleansNamesFromOtherPrograms()
    {
        var row = ConnectionReport.Create(new(DateTime.Now, [Udp("0.0.0.0", 5000, 7)], new Dictionary<int, ProcessDetail> { [7] = new("malo\u001b[31m\n.exe", "C:\\a\tb", []) }))[0];
        Assert.DoesNotContain(row.Program + row.Path + row.Explanation, char.IsControl);
    }

    [Theory]
    [InlineData("443", 1)]
    [InlineData("44", 0)]
    [InlineData("100", 1)]
    [InlineData("NAVEGADOR", 1)]
    [InlineData(" cliente dns ", 1)]
    [InlineData("203.0", 1)]
    [InlineData("listening", 1)]
    [InlineData("99999999999999999999", 0)]
    [InlineData("0", 0)]
    [InlineData("", 3)]
    [InlineData("(*[\u202E", 0)]
    public void Rows_CanBeSearched(string search, int expected) => Assert.Equal(expected, Sample().Count(row => row.Matches(ConnectionFilter.All, search)));

    [Fact]
    public void Rows_CanBeFilteredByKind()
    {
        Assert.Equal(2, Sample().Count(row => row.Matches(ConnectionFilter.Open, "")));
        Assert.Equal(["navegador.exe"], Sample().Where(row => row.Matches(ConnectionFilter.Active, "")).Select(row => row.Program));
    }

    [Fact]
    public async Task Panel_KeepsTheChosenRowAndTheListWhenRefreshing()
    {
        var reader = new FakeReader();
        var panel = new ConnectionPanel(reader);
        await panel.OpenAsync();
        await panel.OpenAsync();
        Assert.Equal(1, reader.Reads);
        Assert.Contains("2 TCP y 1 UDP", panel.Status);

        var list = panel.Rows;
        panel.SelectedRow = panel.Rows.Single(row => row.ProcessId == 100);
        await panel.RefreshAsync();
        Assert.Same(list, panel.Rows);
        Assert.Equal(100, panel.SelectedRow?.ProcessId);
        Assert.Contains(@"C:\Programas\navegador.exe", panel.Explanation);

        panel.Search = "svchost";
        Assert.Null(panel.SelectedRow);
        Assert.Equal("Se muestran 1 de 3", panel.Count);
        Assert.Contains("svchost.exe", panel.Text);
        Assert.DoesNotContain("navegador", panel.Text);
        Assert.Equal(2, reader.Reads);

        panel.Search = "nada de esto";
        Assert.NotEmpty(panel.Empty);
    }

    // Sockets de este mismo equipo: no sale nada a la red.
    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_FindsThePortsOfThisProgram()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        using var udp = new UdpClient(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        var udpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;

        var snapshot = new ConnectionReader().Read();

        var mine = snapshot.Connections.Where(connection => connection.ProcessId == Environment.ProcessId).ToList();
        Assert.Contains(new Connection(true, "127.0.0.1", port, "", 0, TcpState.Listening, Environment.ProcessId), mine);
        Assert.Contains(mine, connection => connection.State == TcpState.Established && connection.RemotePort == port);
        Assert.Contains(new Connection(false, "::1", udpPort, "", 0, TcpState.None, Environment.ProcessId), mine);
        Assert.NotEmpty(snapshot.Processes![Environment.ProcessId].Path);
        Assert.Contains(snapshot.Processes.Values, process => process.Services.Count > 0);
    }

    private static Connection Tcp(string address, int port, TcpState state, int process) =>
        state == TcpState.Listening ? new(true, address, port, "", 0, state, process) : new(true, address, port, "203.0.113.80", 443, state, process);

    private static Connection Udp(string address, int port, int process) => new(false, address, port, "", 0, TcpState.None, process);

    private static IReadOnlyList<ConnectionRow> Rows(params Connection[] connections) => ConnectionReport.Create(new(DateTime.Now, connections, Programs));

    private static IReadOnlyList<ConnectionRow> Sample() =>
        Rows(Tcp("192.0.2.1", 51201, TcpState.Established, 100), Tcp("0.0.0.0", 445, TcpState.Listening, 4), Udp("0.0.0.0", 5353, 200));

    private sealed class FakeReader : IConnectionReader
    {
        public int Reads { get; private set; }

        public ConnectionSnapshot Read()
        {
            Reads++;
            return new(DateTime.Now, [.. Sample().Select(row => row.Connection)], Programs);
        }
    }
}
