using System.Diagnostics;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class DiskTests
{
    private const long Mega = 1 << 20;

    [Fact]
    public void Folder_SumsEverythingInside()
    {
        var root = Tree();
        Assert.Equal((110 * Mega, 14), (root.Size, root.FileCount));
        Assert.Equal(@"C:\datos\juegos", root.Folders[0].Folders[0].Path);
    }

    [Fact]
    public void Folder_CorrectsTheSumsAfterRemovingOrReplacing()
    {
        var root = Tree();
        var data = root.Folders[0];
        var games = data.Folders[0];
        var next = new DiskFolder(@"C:\datos\juegos", null) { OtherSize = 5 * Mega, OtherCount = 1 };
        next.Add("resto").OtherCount = 2;
        next.Sum();
        data.Replace(games, next);
        Assert.Equal((35 * Mega, 14), (root.Size, root.FileCount));
        Assert.Equal(@"C:\datos\juegos\resto", data.Folders[0].Folders[0].Path);

        data.Replace(data.Folders[0], null);
        Assert.Equal((30 * Mega, 11), (root.Size, root.FileCount));
        data.Replace(games, null);
        Assert.Equal(30 * Mega, root.Size);
    }

    [Fact]
    public void Folder_SumsVeryDeepTrees()
    {
        var root = new DiskFolder(@"C:\", null);
        var folder = root;
        for (var level = 0; level < 20_000; level++)
        {
            folder = folder.Add("a");
        }

        folder.OtherSize = 7;
        root.Sum();
        Assert.Equal(7, root.Size);
        Assert.Equal(3 + (20_000 * 2) - 1, folder.Path.Length);
    }

    [Fact]
    public void Report_ListsContentsFromBiggestToSmallest()
    {
        var rows = DiskReport.GetContents(Tree());
        Assert.Equal(["datos", "pagefile.sys", "(archivos de menos de 1 MB)"], rows.Select(row => row.Name));
        Assert.Equal(["Carpeta", "Archivo", "Archivos"], rows.Select(row => row.Kind));
        Assert.Equal(1, rows.Sum(row => row.Share), 6);
        Assert.Equal((@"C:\pagefile.sys", ""), (rows[1].Path, rows[2].Path));
    }

    [Fact]
    public void Report_SkipsFoldersThatOnlyHoldAnotherOne()
    {
        // «datos» es casi todo «juegos», y «juegos», casi todo un archivo suyo.
        Assert.Equal([@"datos\juegos"], DiskReport.GetBiggestFolders(Tree()).Select(row => row.Name));
        Assert.Equal([@"datos\juegos\mundo.pak", "pagefile.sys"], DiskReport.GetBiggestFiles(Tree()).Select(row => row.Name));
        Assert.Empty(DiskReport.GetBiggestFolders(new DiskFolder(@"C:\", null)));
    }

    [Theory]
    [InlineData(800, 200)]
    [InlineData(200, 800)]
    [InlineData(500, 500)]
    public void Treemap_FillsTheAreaWithoutOverlaps(double width, double height)
    {
        long[] sizes = [600, 500, 300, 300, 200, 90, 40, 10, 1, 0, 0];
        var cells = Treemap.Create(sizes, width, height);
        var scale = width * height / sizes.Sum();
        for (var index = 0; index < sizes.Length; index++)
        {
            var cell = cells[index];
            Assert.Equal(sizes[index] * scale, cell.Width * cell.Height, 3);
            Assert.True(cell.X >= -0.001 && cell.Y >= -0.001 && cell.X + cell.Width <= width + 0.001 && cell.Y + cell.Height <= height + 0.001);
            Assert.DoesNotContain(cells.Take(index), other =>
                Math.Min(cell.X + cell.Width, other.X + other.Width) - Math.Max(cell.X, other.X) > 0.001 && Math.Min(cell.Y + cell.Height, other.Y + other.Height) - Math.Max(cell.Y, other.Y) > 0.001);
        }

        // Nada de tiras: la mayor se tiene que poder leer.
        Assert.InRange(cells[0].Width / cells[0].Height, 0.25, 4);
    }

    [Fact]
    public void Treemap_AcceptsNothing()
    {
        Assert.Empty(Treemap.Create([], 10, 10));
        Assert.Equal([default], Treemap.Create([5], 0, 10));
        Assert.Equal([default, default], Treemap.Create([0, 0], 10, 10));
    }

    [Theory]
    // Rutas que no son una carpeta normal de este equipo.
    [InlineData("")]
    [InlineData("datos")]
    [InlineData(@"C:datos")]
    [InlineData(@"\\servidor\cosas\x")]
    [InlineData(@"\\?\C:\datos")]
    [InlineData(@"C:\datos\..\Windows")]
    [InlineData(@"C:\datos.")]
    [InlineData("C:/datos")]
    // Unidades enteras y carpetas de Windows, también en otras unidades y con otras mayúsculas.
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\WINDOWS\Temp\x")]
    [InlineData(@"C:\Program Files\Juego")]
    [InlineData(@"C:\ProgramData\x")]
    [InlineData(@"D:\System Volume Information")]
    [InlineData(@"D:\$RECYCLE.BIN\x")]
    [InlineData(@"C:\Windows.old")]
    [InlineData(@"C:\inetpub")]
    // Usuarios.
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\Ana")]
    [InlineData(@"C:\Users\Luis")]
    [InlineData(@"C:\Users\Luis\cosas")]
    [InlineData(@"C:\Users\Public\cosas")]
    [InlineData(@"C:\Users\Ana\Documents")]
    [InlineData(@"C:\Users\Ana\AppData")]
    [InlineData(@"C:\Users\Ana\AppData\Local")]
    // La que contiene los Documentos, si se han cambiado de sitio.
    [InlineData(@"D:\Mis cosas")]
    [InlineData(@"D:\Mis cosas\Documentos")]
    public void Guard_Refuses(string path) => Assert.NotNull(Guard().Check(path));

    [Theory]
    [InlineData(@"C:\Users\Ana\Documents\viejo")]
    [InlineData(@"C:\Users\Ana\AppData\Local\Juego")]
    [InlineData(@"C:\Users\Ana\cosas\")]
    [InlineData(@"C:\juegos")]
    [InlineData(@"C:\WindowsViejo")]
    [InlineData(@"D:\copias\Windows")]
    [InlineData(@"D:\Mis cosas\Documentos\a")]
    public void Guard_Allows(string path) => Assert.Null(Guard().Check(path));

    [Fact]
    public void Guard_RefusesLinksAndWhatItCannotCheck()
    {
        Assert.Contains("enlace", Guard(_ => @"C:\Users\Ana\Documents").Check(@"C:\juegos"));
        Assert.Contains("no se sabe", Guard(_ => throw new IOException("no se sabe")).Check(@"C:\juegos"));
    }

    [Fact]
    public void Guard_ProtectsThisComputer()
    {
        var guard = FolderGuard.ForThisComputer();
        Environment.SpecialFolder[] folders =
        [
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
        ];
        Assert.All(folders, folder => Assert.NotNull(guard.Check(Environment.GetFolderPath(folder))));
        Assert.NotNull(guard.Check(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)));
        Assert.NotNull(guard.Check(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!));
    }

    [Fact]
    public async Task Panel_DoesNothingUntilAsked()
    {
        var fake = new FakeDisk();
        var panel = Panel(fake);
        await panel.OpenAsync();
        Assert.Equal((0, @"C:\"), (fake.Scans, panel.Drive!.Path));
        Assert.Contains("Analizar", panel.Empty);

        await panel.ScanAsync();
        Assert.Equal(["datos", "pagefile.sys", "(archivos de menos de 1 MB)"], panel.Rows.Select(row => row.Name));
        Assert.StartsWith(@"C:\ · 110 MB · 14 archivos", panel.Title);
    }

    [Fact]
    public async Task Panel_EntersAndGoesBack()
    {
        var panel = await Scanned(new FakeDisk());
        Assert.False(panel.UpCommand.CanExecute(null) || panel.EnterCommand.CanExecute(null));
        panel.SelectedRow = panel.Rows[0];
        panel.EnterCommand.Execute(null);
        Assert.StartsWith(@"C:\datos", panel.Title);
        panel.List = panel.Lists[2];
        Assert.Equal(@"juegos\mundo.pak", Assert.Single(panel.Rows).Name);

        // Al actualizar se sigue en la misma carpeta.
        await panel.RefreshAsync();
        Assert.StartsWith(@"C:\datos", panel.Title);
        panel.UpCommand.Execute(null);
        Assert.Equal("datos", panel.SelectedRow?.Name);
        Assert.Same(panel.Contents[0], panel.MapRow);
    }

    [Fact]
    public async Task Panel_NeverRemovesWithoutConfirming()
    {
        var fake = new FakeDisk();
        var panel = await Scanned(fake);
        panel.SelectedRow = panel.Rows[0];
        await panel.RemoveAsync(toRecycleBin: true);
        await panel.RemoveAsync(toRecycleBin: false);
        Assert.Empty(fake.Removed);
        Assert.Equal(3, panel.Rows.Count);
    }

    [Theory]
    [InlineData(true, "Papelera")]
    [InlineData(false, "NO SE PUEDE RECUPERAR")]
    public async Task Panel_RemovesOnlyTheConfirmedFolder(bool toRecycleBin, string expected)
    {
        var fake = new FakeDisk();
        var panel = await Scanned(fake);
        var question = "";
        panel.Confirm = (_, text) =>
        {
            question = text;
            return true;
        };
        panel.SelectedRow = panel.Rows[0];
        await panel.RemoveAsync(toRecycleBin);
        Assert.Equal([(@"C:\datos", toRecycleBin)], fake.Removed);
        Assert.Contains(expected, question);
        Assert.Contains(@"C:\datos", question);

        // Se pregunta con lo que hay ahora, no con lo que había al analizar.
        Assert.Contains("90 MB · 3 archivos", question);
        Assert.Equal(["pagefile.sys", "(archivos de menos de 1 MB)"], panel.Rows.Select(row => row.Name));
        Assert.StartsWith(@"C:\ · 20 MB", panel.Title);
        Assert.Null(panel.SelectedRow);
    }

    [Theory]
    [InlineData(@"C:\Users\Ana\AppData\Local\Juego", "AppData")]
    [InlineData(@"C:\Users\Ana\OneDrive - Empresa\viejo", "nube")]
    public async Task Panel_WarnsAboutDelicateFolders(string path, string expected)
    {
        var fake = new FakeDisk();
        var panel = await Scanned(fake);
        var question = "";
        panel.Confirm = (_, text) =>
        {
            question = text;
            return false;
        };
        panel.SelectedRow = panel.Rows[0] with { Path = path };
        await panel.RemoveAsync(toRecycleBin: true);
        Assert.Contains("CUIDADO", question);
        Assert.Contains(expected, question);
        Assert.Empty(fake.Removed);
    }

    [Theory]
    [InlineData(RemovalResult.DoesNotFit, "No se ha borrado nada")]
    [InlineData(RemovalResult.Incomplete, "No se ha podido borrar todo")]
    public async Task Panel_KeepsWhatIsStillThere(RemovalResult result, string expected)
    {
        var fake = new FakeDisk { Result = result };
        var panel = await Scanned(fake);
        panel.Confirm = (_, _) => true;
        panel.SelectedRow = panel.Rows[0];
        await panel.RemoveAsync(toRecycleBin: true);
        Assert.Contains(expected, panel.Message);
        Assert.Contains(panel.Rows, row => row.Name == "datos");
    }

    [Fact]
    public async Task Panel_CannotRemoveFilesProtectedFoldersNorElevated()
    {
        var fake = new FakeDisk { Reason = "protegida" };
        var panel = await Scanned(fake);
        panel.Confirm = (_, _) => true;
        panel.SelectedRow = panel.Rows[0];
        Assert.False(panel.RecycleCommand.CanExecute(null) || panel.DeleteCommand.CanExecute(null));
        Assert.Contains("protegida", panel.Detail);
        await panel.RemoveAsync(toRecycleBin: false);

        fake.Reason = null;
        panel.SelectedRow = panel.Rows[1];

        // Intro sobre un archivo: no hay dónde entrar.
        panel.EnterCommand.Execute(null);
        Assert.StartsWith(@"C:\ ·", panel.Title);
        Assert.False(panel.DeleteCommand.CanExecute(null));
        Assert.True(panel.ExploreCommand.CanExecute(null));
        await panel.RemoveAsync(toRecycleBin: false);

        var elevated = Panel(fake, isAllowed: false);
        elevated.Confirm = (_, _) => true;
        await elevated.ScanAsync(@"C:\");
        elevated.SelectedRow = elevated.Rows[0];
        Assert.False(elevated.DeleteCommand.CanExecute(null) || elevated.ExploreCommand.CanExecute(null));
        await elevated.RemoveAsync(toRecycleBin: false);
        Assert.Empty(fake.Removed);
    }

    [Fact]
    public async Task Panel_KeepsThePreviousScanIfTheNextOneFails()
    {
        var fake = new FakeDisk();
        var panel = await Scanned(fake);
        fake.Fails = true;
        await panel.RefreshAsync();
        Assert.Contains("roto", panel.Status);
        Assert.Equal(3, panel.Rows.Count);
        Assert.False(panel.IsBusy);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ScannerAndRemover_DoNotFollowLinks()
    {
        var root = Directory.CreateTempSubdirectory("WinMessages-test-").FullName;
        try
        {
            var outside = Directory.CreateDirectory(Path.Combine(root, "fuera")).FullName;
            File.WriteAllBytes(Path.Combine(outside, "valioso.bin"), new byte[2 * Mega]);
            var folder = Directory.CreateDirectory(Path.Combine(root, "borrar", "dentro")).Parent!.FullName;
            File.WriteAllBytes(Path.Combine(folder, "dentro", "grande.bin"), new byte[3 * Mega]);
            var small = Path.Combine(folder, "pequeño.txt");
            File.WriteAllText(small, "12345");
            File.SetAttributes(small, FileAttributes.ReadOnly | FileAttributes.Hidden);
            using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(folder, "enlace")}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            {
                await link.WaitForExitAsync();
            }

            Assert.True(File.Exists(Path.Combine(folder, "enlace", "valioso.bin")));
            var scan = DiskScanner.Scan(folder);
            Assert.Equal(((3 * Mega) + 5, 2, 0), (scan.Size, scan.FileCount, scan.DeniedCount));
            Assert.Equal(["dentro"], scan.Folders.Select(item => item.Name));

            var remover = new FolderRemover();
            Assert.NotNull(remover.Check(Path.Combine(folder, "enlace")));
            Assert.Null(remover.Check(folder));
            Assert.Equal(RemovalResult.Done, await remover.RemoveAsync(folder, toRecycleBin: false));
            Assert.False(Directory.Exists(folder));
            Assert.True(File.Exists(Path.Combine(outside, "valioso.bin")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Scanner_StopsAndReportsErrors()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DiskScanner.Scan(Path.GetTempPath(), null, cancelled.Token));
        Assert.Throws<DirectoryNotFoundException>(() => DiskScanner.Scan(Path.Combine(Path.GetTempPath(), "WinMessages-no-existe")));
        Assert.NotEmpty(new DiskReader().ReadDrives());
    }

    private static DiskFolder Tree()
    {
        var root = new DiskFolder(@"C:\", null) { Files = [new("pagefile.sys", 19 * Mega)], OtherSize = Mega, OtherCount = 10 };
        var data = root.Add("datos");
        data.OtherSize = 10 * Mega;
        var games = data.Add("juegos");
        games.Files = [new("mundo.pak", 75 * Mega)];
        games.OtherSize = 5 * Mega;
        games.OtherCount = 2;
        root.Sum();
        return root;
    }

    private static FolderGuard Guard(Func<string, string>? resolve = null) => new(
        [@"C:\Windows", @"C:\Program Files", @"C:\ProgramData"],
        [@"C:\Users\Ana\Documents", @"D:\Mis cosas\Documentos", @"C:\Users\Ana\AppData\Local", ""],
        @"C:\Users", @"C:\Users\Ana", resolve ?? (path => path));

    private static DiskPanel Panel(FakeDisk fake, bool isAllowed = true) => new(fake, fake, fake, isAllowed);

    private static async Task<DiskPanel> Scanned(FakeDisk fake)
    {
        var panel = Panel(fake);
        await panel.ScanAsync(@"C:\");
        return panel;
    }

    internal static async Task AskEverythingAsync(Func<string, string, bool> confirm)
    {
        var panel = await Scanned(new FakeDisk());
        panel.Confirm = confirm;
        panel.SelectedRow = panel.Rows[0];
        await panel.RemoveAsync(toRecycleBin: true);
        panel.SelectedRow = panel.Rows[0] with { Path = @"C:\Users\Ana\AppData\Local\Juego" };
        await panel.RemoveAsync(toRecycleBin: false);
    }

    private sealed class FakeDisk : IDiskReader, IFolderRemover, IBrowser
    {
        public int Scans { get; private set; }

        public bool Fails { get; set; }

        public string? Reason { get; set; }

        public RemovalResult Result { get; set; }

        public List<(string Path, bool ToRecycleBin)> Removed { get; } = [];

        public IReadOnlyList<DiskDrive> ReadDrives() => [new(@"C:\", "Sistema", 100, 50)];

        public DiskFolder Scan(string path, Action<ScanProgress>? report, CancellationToken cancellation)
        {
            Scans++;
            if (Fails)
            {
                throw new IOException("roto");
            }

            return path == @"C:\" ? Tree() : Tree().Folders[0];
        }

        public string? Check(string path) => Reason;

        public Task<RemovalResult> RemoveAsync(string path, bool toRecycleBin)
        {
            Removed.Add((path, toRecycleBin));
            return Task.FromResult(Result);
        }

        public void Open(Uri address) => throw new NotSupportedException();

        public void OpenUpdates() => throw new NotSupportedException();

        public void ShowInExplorer(string path)
        {
        }
        

        public void OpenFolder(string path) => throw new NotSupportedException();
    }
}
