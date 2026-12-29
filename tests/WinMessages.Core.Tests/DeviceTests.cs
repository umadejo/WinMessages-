using WinMessages.App;

namespace WinMessages.Core.Tests;

public class DeviceTests
{
    [Fact]
    public void Codes_AreCompleteAndOnlySuggestLooking() => Assert.All(DeviceCodes.All, item =>
    {
        Assert.InRange(item.Key, 1, 57);
        Assert.StartsWith("CM_PROB_", item.Value.Name);
        Assert.EndsWith(".", item.Value.Meaning);
        Assert.EndsWith(".", item.Value.Check);
        Assert.DoesNotMatch("(?i)regedit|HKLM|desinstala|borra|chkdsk|pnputil", item.Value.Meaning + item.Value.Check);
    });

    [Fact]
    public void Report_PutsFaultsFirstAndExplainsThem()
    {
        var report = DeviceReport.Create(Take(
            new("Wifi de ejemplo", "Net", "Fabricante", 22), new("Otro", "", "", 14), new("Gráfica de ejemplo", "Display", "Fabricante", 43)));

        Assert.Equal(["Gráfica de ejemplo", "Otro", "Wifi de ejemplo"], report.Rows.Select(row => row.Title));
        Assert.Equal("Tarjeta gráfica · Fabricante", report.Rows[0].Kind);
        Assert.Equal("Código 43 (CM_PROB_FAILED_POST_START)", report.Rows[0].Code);
        Assert.Equal([true, true, false], report.Rows.Select(row => row.IsWarning));
        Assert.Equal("No es una avería.", report.Rows[2].Attention);
        Assert.Contains("Código 22", report.ToText());
    }

    [Fact]
    public void Report_ShowsUnknownCodesAndCleansText()
    {
        var row = Assert.Single(DeviceReport.Create(Take(new DeviceProblem("Raro\u001b[31m\nnombre", "Propia", "", 99))).Rows);
        Assert.DoesNotContain('\u001b', row.Title);
        Assert.DoesNotContain('\n', row.Title);
        Assert.Equal(("Código 99", "Propia", true), (row.Code, row.Kind, row.IsWarning));
        Assert.Equal("Dispositivo sin nombre", DeviceReport.Create(Take(new DeviceProblem("", "", "", 10))).Rows[0].Title);
    }

    [Fact]
    public async Task Panel_ReadsOnOpeningAndSaysWhenEverythingIsFine()
    {
        var reader = new FakeReader(Take());
        var model = Model(reader);
        Assert.Equal(0, reader.Reads);

        model.View = 2;
        await model.Devices.OpenAsync();
        for (var attempt = 0; model.Devices.IsReading && attempt < 200; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(1, reader.Reads);
        Assert.Contains("ningún problema", model.Devices.Empty);
        Assert.Contains("120 dispositivos revisados, 0 con aviso", model.Devices.Status);
    }

    [Fact]
    public void Channels_CanBeAddedWithTheirBoxes()
    {
        var model = Model(new FakeReader(Take()));
        model.IncludesDevices = true;
        model.IncludesWifi = true;
        Assert.Equal("System, Application, Microsoft-Windows-Kernel-PnP/Configuration, Microsoft-Windows-WLAN-AutoConfig/Operational", model.ChannelText);
        model.IncludesDevices = false;
        Assert.True(model.IncludesWifi);
        Assert.DoesNotContain("Kernel-PnP", model.ChannelText);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsThisComputer()
    {
        var snapshot = new DeviceReader().Read();
        Assert.True(snapshot.Total > 0);
        Assert.All(snapshot.Problems, problem => Assert.NotEqual(0, problem.Code));
    }

    private static DeviceSnapshot Take(params DeviceProblem[] problems) => new(new DateTime(2026, 12, 27, 12, 0, 0), 120, problems);

    private static MainViewModel Model(IDeviceReader reader) =>
        new(new NoSource(), new NoSource(), new NoElevation(), new NoBrowser(), devices: reader);

    private sealed class FakeReader(DeviceSnapshot snapshot) : IDeviceReader
    {
        public int Reads { get; private set; }

        public DeviceSnapshot Read()
        {
            Reads++;
            return snapshot;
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
