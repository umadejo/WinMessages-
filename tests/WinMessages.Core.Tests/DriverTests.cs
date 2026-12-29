using WinMessages.App;

namespace WinMessages.Core.Tests;

public class DriverTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0);

    private static readonly InstalledDriver Card = new("Gráfica de ejemplo", "DISPLAY", "NVIDIA", "32.0.16.2147", new(2026, 11, 3), [@"PCI\VEN_10DE&DEV_0001&SUBSYS_1", @"PCI\VEN_10DE&DEV_0001"]);

    private static readonly InstalledDriver Mouse = new("Ratón de ejemplo", "HIDCLASS", "Logitech", "1.0", new(2022, 1, 1), [@"USB\VID_046D&PID_0001"]);

    [Fact]
    public void Offered_GoesFirstAndIsMatchedByHardware()
    {
        var offer = new OfferedDriver("Logitech - 2.0", new(2026, 5, 1), [@"usb\vid_046d&pid_0001"]);
        var report = DriverReport.Create(Take([Card, Mouse], [offer]));

        Assert.Equal(["Ratón de ejemplo", "Gráfica de ejemplo"], report.Rows.Select(row => row.Device));
        Assert.Equal(["Hay uno más nuevo", "Windows no ofrece otro"], report.Rows.Select(row => row.State));
        Assert.Contains("Logitech - 2.0, con fecha 2026-05-01", report.Rows[0].Detail);
        Assert.Contains("según su búsqueda del 2026-12-27 23:22", report.Rows[1].Detail);
        Assert.Empty(report.Notice);
    }

    [Fact]
    public void Offered_IsNotCalledNewerIfItIsNot() =>
        Assert.Equal("Windows ofrece otro", DriverReport.Create(Take([Mouse], [new("x", new(2020, 1, 1), Mouse.HardwareIds)])).Rows[0].State);

    [Fact]
    public void Offered_WithoutInstalledDriverIsShown()
    {
        var bare = new InstalledDriver("Algo sin controlador", "", "", "", null, [@"USB\VID_9999&PID_1"]);
        Assert.Empty(DriverReport.Create(Take([bare], [])).Rows);
        var row = Assert.Single(DriverReport.Create(Take([bare], [new("x", Now, bare.HardwareIds)])).Rows);
        Assert.Equal(("Windows ofrece uno", "—"), (row.State, row.Version));
    }

    [Fact]
    public void Notice_SaysWhatIsNotConnectedOrOutOfDate()
    {
        var phone = new OfferedDriver("Móvil de ejemplo", new(2022, 7, 22), [@"usb\vid_0e8d&pid_0003"]);
        Assert.Contains("ahora no está conectado: Móvil de ejemplo", DriverReport.Create(Take([Card], [phone])).Notice);
        Assert.Contains("es del 2026-11-01", DriverReport.Create(Take([Card], []) with { LastSearch = new(2026, 11, 1) }).Notice);
        Assert.Contains("No consta", DriverReport.Create(Take([Card], []) with { LastSearch = null }).Notice);

        var unknown = DriverReport.Create(Take([Card], null) with { Problem = "Error: desactivado" });
        Assert.Contains("desactivado", unknown.Notice);
        Assert.Equal("Sin comprobar", unknown.Rows[0].State);
    }

    [Fact]
    public void Rows_JoinDevicesWithTheSameDriver()
    {
        var parts = Enumerable.Range(1, 3).Select(i => new InstalledDriver($"Pieza {i}", "SYSTEM", "INTEL", "10.1", new(1968, 7, 18), [$@"PCI\VEN_8086&DEV_{i}"]));
        var row = Assert.Single(DriverReport.Create(Take([.. parts], [])).Rows);
        Assert.Equal(("Pieza 1 y 2 más", "Intel"), (row.Device, row.Page?.Maker));
        Assert.Contains("no significa que sea viejo", row.Detail);
        Assert.Contains("Pieza 3", row.Detail);
    }

    [Fact]
    public void Nvidia_ShowsTheNumberOfItsPage()
    {
        Assert.Contains("en la página de NVIDIA, 621.47", DriverReport.Create(Take([Card], [])).Rows[0].Detail);
        Assert.DoesNotContain("en la página de NVIDIA", DriverReport.Create(Take([Card with { Version = "1.2" }], [])).Rows[0].Detail);
    }

    [Theory]
    [InlineData("Intel(R) Algo", "", "Intel")]
    [InlineData("INTEL", "", "Intel")]
    [InlineData("Intelbras", "", null)]
    [InlineData("Advanced Micro Devices, Inc", "", "AMD")]
    [InlineData("Microsoft", @"PCI\VEN_10EC&DEV_8125", "Realtek")]
    [InlineData("Otro", @"USB\VID_8086&PID_1", null)]
    [InlineData("Otro", @"PCI\VEN_10DE5&DEV_1", null)]
    [InlineData("Otro", @"XVEN_10DE", null)]
    [InlineData("", "", null)]
    public void Pages_AreChosenByMakerAndThenByHardware(string provider, string id, string? maker) =>
        Assert.Equal(maker, DriverPages.ForComponent(provider, [id])?.Maker);

    [Theory]
    [InlineData("ASUS", "", "ASUS")]
    [InlineData("System manufacturer", "ASUSTeK COMPUTER INC.", "ASUS")]
    [InlineData("Micro-Star International Co., Ltd.", "", "MSI")]
    [InlineData("HP", "", "HP")]
    [InlineData("HPE", "", null)]
    public void Pages_FindTheComputerMaker(string computer, string board, string? maker) =>
        Assert.Equal(maker, DriverPages.ForComputer([computer, board])?.Maker);

    [Fact]
    public void Pages_FallBackToTheComputerMakerOnlyForRealParts()
    {
        DriverPage? Find(string id) => DriverReport.Create(Take([new("x", "NET", "Otro", "1", null, [id])], [])).Rows[0].Page;
        Assert.Equal("ASUS", Find(@"PCI\VEN_14C3&DEV_1")?.Maker);
        Assert.Null(Find("XvddRootDevice"));
    }

    [Fact]
    public void Pages_AreSafe() => Assert.All(DriverPages.All, page =>
    {
        Assert.True(WebSearch.IsSafe(page.Address));
        Assert.Empty(page.Address.Query);
    });

    [Fact]
    public void Report_CleansUntrustedText()
    {
        var report = DriverReport.Create(Take([Mouse with { Device = "a\u001b[31m\nb", Provider = "x\u001bz", Version = "1\n2" }], [new("t\u001bt", null, Mouse.HardwareIds)]));
        Assert.DoesNotContain('\u001b', report.ToText());
        Assert.Equal(("a b", "1 2"), (report.Rows[0].Device, report.Rows[0].Version));
    }

    [Fact]
    public async Task Panel_KeepsSelectionAndOpensOnlyWhenAsked()
    {
        var browser = new FakeBrowser();
        var windows = new InstalledDriver("Teclado", "KEYBOARD", "Microsoft", "10.0", new(2006, 6, 21), [@"HID\X"]);
        var panel = new DriverPanel(new FakeReader(Take([Card, Mouse, windows], [])), browser, isElevated: false);
        await panel.OpenAsync();
        Assert.Equal(2, panel.Rows.Count);
        Assert.False(panel.OpenPageCommand.CanExecute(null));

        panel.SelectedRow = panel.Rows[0];
        panel.ShowsMicrosoft = true;
        await panel.RefreshAsync();
        Assert.Equal(3, panel.Rows.Count);
        Assert.Equal("Gráfica de ejemplo", panel.SelectedRow?.Device);
        Assert.Empty(browser.Opened);

        panel.OpenPageCommand.Execute(null);
        panel.OpenComputerCommand.Execute(null);
        panel.OpenUpdatesCommand.Execute(null);
        Assert.Equal(["www.nvidia.com", "www.asus.com", "updates"], browser.Opened);

        panel.SelectedRow = panel.Rows.Single(row => row.IsMicrosoft);
        Assert.False(panel.OpenPageCommand.CanExecute(null));
        Assert.Contains("se actualiza con Windows", panel.Detail);

        browser.Fails = true;
        panel.OpenUpdatesCommand.Execute(null);
        Assert.Contains("No se puede abrir", panel.Notice);
    }

    [Fact]
    public async Task Panel_OpensNothingAsAdministrator()
    {
        var panel = new DriverPanel(new FakeReader(Take([Card], [])), new FakeBrowser(), isElevated: true);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        Assert.False(panel.OpenPageCommand.CanExecute(null) || panel.OpenComputerCommand.CanExecute(null) || panel.OpenUpdatesCommand.CanExecute(null));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsThisComputer()
    {
        var snapshot = new DriverReader().Read();
        Assert.NotEmpty(snapshot.Drivers);
        Assert.Contains(snapshot.Drivers, driver => driver.HardwareIds.Count > 0 && driver.Date is not null);
        Assert.True(snapshot.Offers is not null || snapshot.Problem.Length > 0);
        Assert.NotEmpty(DriverReport.Create(snapshot).Rows);
    }

    private static DriverSnapshot Take(IReadOnlyList<InstalledDriver> drivers, IReadOnlyList<OfferedDriver>? offers) =>
        new(Now, drivers, offers, new(2026, 12, 27, 23, 22, 0), "", ["System manufacturer", "ASUSTeK COMPUTER INC."]);

    private sealed class FakeReader(DriverSnapshot snapshot) : IDriverReader
    {
        public DriverSnapshot Read() => snapshot;
    }

    private sealed class FakeBrowser : IBrowser
    {
        public void ShowInExplorer(string path) => throw new NotSupportedException();
        

        public void OpenFolder(string path) => throw new NotSupportedException();

        public List<string> Opened { get; } = [];

        public bool Fails { get; set; }

        public void Open(Uri address) => Opened.Add(address.Host);

        public void OpenUpdates()
        {
            if (Fails)
            {
                throw new InvalidOperationException("prueba");
            }

            Opened.Add("updates");
        }
    }
}
