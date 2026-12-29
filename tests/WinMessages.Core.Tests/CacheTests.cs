using System.Buffers.Binary;
using System.IO.Pipes;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class CacheTests
{
    private const long Megabyte = 1L << 20;
    private const int Standby = 2;
    private const int Active = 6;

    [Fact]
    public void Tally_CountsOnlyTheCacheAndSaysWhoseItIs()
    {
        var tally = new CacheTally();
        tally.Add(Pages(
            (Standby, 0, 812, 0, 256), (Standby, 0, 813, 0, 256), (Active, 0, 812, 0, 999),
            (Standby, 1, 0, 0xFFFFA001, 1024), (Standby, 8, 0, 0xFFFFA002, 256), (Standby, 1, 0, 0xFFFFA003, 512), (Standby, 4, 0, 5, 256)));
        Assert.Equal(10 * Megabyte, tally.Total);
        Assert.True(tally.HasFile(0xFFFFA002));

        var items = tally.ToItems(_ => "juego", new Dictionary<ulong, string> { [0xFFFFA001] = @"C:\Juegos\uno.pak", [0xFFFFA002] = @"C:\Juegos\dos.pak" });
        Assert.Equal(
            [
                new(CacheKind.Files, @"C:\Juegos", 5 * Megabyte, @"C:\Juegos\uno.pak", 4 * Megabyte),
                new(CacheKind.Unnamed, "(archivos cerrados o borrados)", 3 * Megabyte),
                new CacheItem(CacheKind.Program, "juego", 2 * Megabyte),
            ],
            items);
    }

    [Fact]
    public void Tally_IsOnlyPlausibleIfItMatchesTheCounter()
    {
        var tally = new CacheTally();
        tally.Add(Pages((Standby, 1, 0, 7, 256 * 1024), (Standby, 0, 812, 0, 256)));
        Assert.True(tally.IsPlausible(1100 * Megabyte, id => id == 812));
        Assert.False(tally.IsPlausible(5000 * Megabyte, id => id == 812));
        Assert.False(tally.IsPlausible(1100 * Megabyte, _ => false));
        Assert.False(tally.IsPlausible(0, _ => true));
    }

    [Fact]
    public void Tally_JoinsTheProgramsIfWindowsGivesAddressesInsteadOfProcessNumbers()
    {
        // Pasa en Windows 10: no se sabe de qué programa es, pero los archivos valen igual.
        var tally = new CacheTally();
        tally.Add(Pages((Standby, 1, 0, 7, 256 * 1024), (Standby, 0, 0x9A0F_1234_5080, 0, 256), (Standby, 0, 0x9A0F_1234_6080, 0, 256)));
        Assert.True(tally.IsPlausible(1026 * Megabyte, _ => false));

        var items = tally.ToItems(_ => "juego", new Dictionary<ulong, string> { [7] = @"C:\Juegos\uno.pak" });
        Assert.Equal([(CacheKind.Files, 1024 * Megabyte), (CacheKind.Program, 2 * Megabyte)], items.Select(item => (item.Kind, item.Bytes)));
        Assert.Contains("no dice cuáles", items[1].Name);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\ntdll.dll", "Windows")]
    [InlineData(@"C:\Program Files\Editor\bin\a.dll", "Editor")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.dll", "Microsoft Edge")]
    [InlineData(@"C:\Program Files\WindowsApps\Empresa.App_1.2.3_x64__abc\app.dll", "Empresa.App")]
    [InlineData(@"C:\Program Files\suelto.txt", @"C:\Program Files")]
    [InlineData(@"C:\ProgramData\Editor\datos.db", "Editor")]
    [InlineData(@"C:\Users\ana\AppData\Local\Google\Chrome\User Data\x", "Google Chrome")]
    [InlineData(@"C:\Users\ana\AppData\Roaming\Editor\x", "Editor")]
    [InlineData(@"C:\Users\ana\AppData\Local\Packages\Empresa.App_abc\x\y", "Empresa.App")]
    [InlineData(@"C:\Users\ana\Downloads\pelicula.mkv", "Tu carpeta Downloads")]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Mi Juego\datos.pak", "Mi Juego")]
    [InlineData(@"D:\Copias\2026\a.zip", @"D:\Copias")]
    [InlineData(@"C:\pagefile.sys", @"C:\ (sin carpeta)")]
    [InlineData(@"C:\$Mft", "Sistema de archivos")]
    [InlineData("C:", "Sistema de archivos")]
    [InlineData("", "Sistema de archivos")]
    [InlineData(@"C:\Users\ana", @"C:\Users")]
    public void Folder_SaysWhichProgramAFileBelongsTo(string path, string expected) => Assert.Equal(expected, CacheFolder.Of(path));

    [Fact]
    public void Item_RoundTripsAndCleansNames()
    {
        var item = new CacheItem(CacheKind.Files, "Editor", 500, @"C:\Editor\a.dll", 200);
        Assert.Equal(item, CacheItem.Parse(item.ToString()));
        var dirty = CacheItem.Parse(new CacheItem(CacheKind.Files, "a\tb\nc\u001b[31m", 5, "x\ty").ToString())!;
        Assert.DoesNotContain(dirty.Name + dirty.Largest, char.IsControl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hola")]
    [InlineData("9\t1\t0\ta\t")]
    [InlineData("1\t-1\t0\ta\t")]
    [InlineData("1\t5\t6\ta\tb")]
    [InlineData("1\t5\t1\ta")]
    [InlineData("1\t5\t1\ta\tb\tc")]
    [InlineData("1\t99999999999999999999\t0\ta\t")]
    public void Item_RejectsAnythingElse(string line) => Assert.Null(CacheItem.Parse(line));

    [Fact]
    public void Command_OnlyAcceptsTheExactForm()
    {
        var id = new string('a', 32);
        Assert.Equal($"WinMessages-{id}", CacheCommand.Parse(CacheCommand.Create(id)));
        Assert.Null(CacheCommand.Parse([CacheCommand.Switch]));
        Assert.Null(CacheCommand.Parse([CacheCommand.Switch, id, "x"]));
        Assert.Null(CacheCommand.Parse([CacheCommand.Switch, @"..\otro"]));
        Assert.Null(CacheCommand.Parse(["--traffic", id]));
    }

    [Fact]
    public void Trace_DoesNothingWithoutPermission()
    {
        // En un equipo de pruebas que se ejecute como administrador, los argumentos no valen.
        Assert.Equal(Environment.IsPrivilegedProcess ? CacheResult.BadArguments : CacheResult.NotElevated, CacheTrace.Run([]));
    }

    [Fact]
    public async Task Client_ListensToTheHelper()
    {
        var items = new List<CacheItem>();
        if (!Environment.Is64BitProcess)
        {
            // Sin llegar a pedir el permiso.
            Assert.Equal(CacheResult.Not64Bit, await new CacheClient(new FakeHelper { Denies = true }).ReadAsync(items.Add));
            return;
        }

        Assert.Equal(CacheResult.Done, await new CacheClient(new FakeHelper()).ReadAsync(items.Add));
        Assert.Equal("Editor", Assert.Single(items).Name);
        Assert.Null(await new CacheClient(new FakeHelper { Denies = true }).ReadAsync(items.Add));
    }

    [Fact]
    public async Task Panel_ShowsTheListAndGoesBack()
    {
        var reader = new FakeReader { Items = [new(CacheKind.Program, "juego", 100 * Megabyte), new(CacheKind.Files, "Windows", 300 * Megabyte, @"C:\Windows\a.dll", 50 * Megabyte)] };
        var panel = new CachePanel(reader);
        Assert.False(panel.IsShown);
        await panel.ReadAsync();
        Assert.True(panel.IsShown);
        Assert.Equal([("Windows", 0.75, 1d), ("juego", 0.25, 1 / 3d)], panel.Rows.Select(row => (row.Name, row.Share, row.BarShare)));
        Assert.Contains("400 MB: archivos 300 MB, programas 100 MB", panel.Title);
        Assert.Contains(@"C:\Windows\a.dll", panel.Text);

        panel.CloseCommand.Execute(null);
        Assert.False(panel.IsShown);
        Assert.Empty(panel.Rows);
    }

    [Theory]
    [InlineData(null, "Sin el permiso")]
    [InlineData(CacheResult.NotAvailable, "No disponible")]
    [InlineData(CacheResult.Not64Bit, "32 bits")]
    [InlineData(CacheResult.Done, "No disponible")]
    [InlineData(77, "código 77")]
    public async Task Panel_SaysWhyThereIsNoList(int? code, string expected)
    {
        var panel = new CachePanel(new FakeReader { Code = code });
        await panel.ReadAsync();
        Assert.Empty(panel.Rows);
        Assert.Contains(expected, panel.Title);
        Assert.True(panel.ReadCommand.CanExecute(null) && panel.CloseCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(null, "Sin el permiso")]
    [InlineData(CacheResult.NotAvailable, "No disponible")]
    public async Task Panel_KeepsThePreviousListIfTheNextReadingFails(int? code, string expected)
    {
        var reader = new FakeReader { Items = [new(CacheKind.Program, "juego", 100 * Megabyte)] };
        var panel = new CachePanel(reader);
        await panel.ReadAsync();
        var title = panel.Title;

        reader.Code = code;
        await panel.ReadAsync();
        await panel.ReadAsync();
        Assert.Equal("juego", Assert.Single(panel.Rows).Name);
        Assert.StartsWith(expected, panel.Title);
        Assert.EndsWith(title, panel.Title);
        Assert.Equal(2, panel.Title.Split("Caché a las").Length);

        reader.Code = CacheResult.Done;
        await panel.ReadAsync();
        Assert.StartsWith("Caché a las", panel.Title);
    }

    private static byte[] Pages(params (int List, int Use, long Process, ulong File, int Count)[] groups) =>
        [.. groups.SelectMany(group => Enumerable.Range(0, group.Count).SelectMany(_ => Page(group.List, group.Use, group.Process, group.File)))];

    private static byte[] Page(int list, int use, long process, ulong file)
    {
        var data = new byte[CacheTally.EntrySize];
        BinaryPrimitives.WriteUInt64LittleEndian(data, (ulong)(uint)use | ((ulong)(uint)list << 4) | ((ulong)process << 9) | (5UL << 57));
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(16), file);
        return data;
    }

    private sealed class FakeReader : ICacheReader
    {
        public IReadOnlyList<CacheItem> Items { get; init; } = [];

        public int? Code { get; set; } = CacheResult.Done;

        public Task<int?> ReadAsync(Action<CacheItem> add)
        {
            foreach (var item in Items)
            {
                add(item);
            }

            return Task.FromResult(Code);
        }
    }

    private sealed class FakeHelper : IAdminTask
    {
        public bool Denies { get; init; }

        public async Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            await Task.Yield();
            if (Denies)
            {
                return null;
            }

            using var pipe = new NamedPipeClientStream(".", CacheCommand.Parse(arguments)!, PipeDirection.Out);
            await pipe.ConnectAsync(5000);
            using var writer = new StreamWriter(pipe);
            await writer.WriteLineAsync("esto no es una parte de la caché");
            await writer.WriteLineAsync(new CacheItem(CacheKind.Files, "Editor", 5).ToString());
            return CacheResult.Done;
        }
    }
}
