using System.IO.Pipes;
using System.Text;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class FileWriteTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    // La versión 0 lleva el hilo entre las direcciones y la 1, detrás. Un Windows de 32 bits usa direcciones de 4 bytes.
    [Theory]
    [InlineData(0, 8)]
    [InlineData(1, 8)]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    public void Tally_CountsWhatIsAsked(int version, int pointerSize)
    {
        var tally = new FileWriteTally();
        tally.AddOpenFiles(new Dictionary<ulong, string> { [77] = @"C:\a.txt" });
        void Add(int id, int process, byte[] data) => tally.Add(id, version, process, data, pointerSize);
        Add(16, 5, Write(version, pointerSize, 77, 100));
        Add(16, 5, Write(version, pointerSize, 77, 20));
        Add(16, 6, Write(version, pointerSize, 77, 7));
        Add(16, 6, Write(version, pointerSize, 88, 3));

        // Ni lecturas, ni lo que Windows pasa después de la memoria al disco, ni avisos cortados o de una forma desconocida.
        Add(15, 5, Write(version, pointerSize, 77, 1000));
        Add(16, 4, Write(version, pointerSize, 77, 1000, flags: 0x02));
        Add(16, 4, Write(version, pointerSize, 77, 1000, flags: 0x43));
        Add(16, 5, Write(version, pointerSize, 77, 1000)[..^8]);
        tally.Add(16, 9, 5, Write(version, pointerSize, 77, 1000), pointerSize);
        Assert.Equal([new(5, @"C:\a.txt", 120), new(6, @"C:\a.txt", 7), new(6, "", 3)], tally.Take());
        Assert.Empty(tally.Take());
    }

    [Fact]
    public void Tally_WaitsForTheNames()
    {
        var tally = new FileWriteTally();
        tally.Add(16, 1, 5, Write(1, 8, 1, 10), 8);
        tally.Add(16, 1, 5, Write(1, 8, 2, 20), 8);
        Assert.Empty(tally.Take());

        // El 2 se cierra y su identificador pasa a otro archivo. El 1 ya estaba abierto.
        tally.Add(11, 0, 5, Name(8, 2, @"C:\viejo"), 8);
        tally.Add(10, 0, 5, Name(8, 2, @"C:\nuevo"), 8);
        tally.Add(16, 1, 5, Write(1, 8, 2, 5), 8);
        tally.AddOpenFiles(new Dictionary<ulong, string> { [1] = @"C:\abierto", [2] = @"C:\viejo" });
        Assert.Equal([new(5, @"C:\viejo", 20), new(5, @"C:\abierto", 10), new(5, @"C:\nuevo", 5)], tally.Take());
    }

    [Fact]
    public void Tally_SurvivesDamagedEvents()
    {
        var tally = new FileWriteTally();
        var random = new Random(3);
        for (var attempt = 0; attempt < 5000; attempt++)
        {
            var data = new byte[random.Next(60)];
            random.NextBytes(data);
            tally.Add(random.Next(9, 18), random.Next(3), random.Next(-1, 5), data, random.Next(2) == 0 ? 4 : 8);
        }

        tally.AddOpenFiles(new Dictionary<ulong, string>());
        Assert.All(tally.Take(), item => Assert.True(item.Written > 0));
    }

    [Fact]
    public void Tally_JoinsTheSmallestIfThereAreTooMany()
    {
        var tally = new FileWriteTally();
        tally.AddOpenFiles(Enumerable.Range(1, 3000).ToDictionary(file => (ulong)file, file => $"f{file}"));
        for (var file = 1; file <= 3000; file++)
        {
            tally.Add(16, 1, 5, Write(1, 8, (ulong)file, (uint)file), 8);
        }

        var files = tally.Take();
        Assert.Equal(FileWriteTally.MaxFiles + 1, files.Count);
        Assert.Equal(("f3000", ""), (files[0].Path, files[^1].Path));
        Assert.Equal(3000L * 3001 / 2, files.Sum(item => item.Written));
    }

    [Fact]
    public void Frame_TravelsAsText()
    {
        var frame = new FileWriteFrame(1003, [new(5, @"C:\Mis cosas\a b.txt", 120), new(6, "raro\t\n1\u001b[31m", 7), new(7, "", 1)]);
        List<FileBytes> files = [];
        var lines = frame.ToLines().ToList();
        Assert.All(lines.SkipLast(1), line => Assert.Null(FileWriteFrame.Add(line, files)));
        var read = FileWriteFrame.Add(lines[^1], files)!;
        Assert.Equal((1003, 3), (read.Milliseconds, read.Files.Count));
        Assert.Equal(frame.Files[0], read.Files[0]);
        Assert.DoesNotContain(read.Files, file => file.Path.Any(char.IsControl));
        Assert.Empty(files);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("60001")]
    [InlineData("5\t10")]
    [InlineData("-5\t10\ta")]
    [InlineData("5\t-10\ta")]
    [InlineData("5\t999999999999999999\ta")]
    [InlineData("5\t10\ta\tb")]
    public void Frame_IgnoresAnythingElse(string line)
    {
        List<FileBytes> files = [];
        Assert.Null(FileWriteFrame.Add(line, files));
        Assert.Empty(files);
    }

    [Fact]
    public void Log_JoinsByProgramAndFile()
    {
        var log = new FileWriteLog();
        string Name(int id) => id < 10 ? "copia" : "editor";
        log.Add(new(1000, [new(1, @"C:\d\a", 3000), new(2, @"C:\D\A", 3000), new(11, @"C:\d\a", 500)]), Name);
        for (var second = 0; second < 5; second++)
        {
            log.Add(new(1000, [new(11, @"C:\d\b", 3 << 20)]), Name);
        }

        var rows = log.GetRows(null, 10);
        Assert.Equal([("b", "editor", 15d * (1 << 20)), ("a", "copia", 6000), ("a", "editor", 500)], rows.Select(row => (row.Name, row.Program, row.Total)));
        Assert.Equal(("3 MB/s", @"C:\d", "0"), (rows[0].WrittenText, rows[0].Folder, rows[1].WrittenText));
        Assert.Equal("copia", Assert.Single(log.GetRows("COPIA", 10)).Program);
        Assert.Single(log.GetRows(null, 1));
    }

    [Fact]
    public void Log_DoesNotGrowForever()
    {
        var log = new FileWriteLog();
        for (var frame = 0; frame < 15; frame++)
        {
            log.Add(new(1000, [.. Enumerable.Range(0, 2000).Select(file => new FileBytes(1, $"{frame}-{file}", 1 + file))]), _ => "instalador");
        }

        Assert.InRange(log.Count, 1, FileWriteLog.MaxFiles);
        Assert.Equal(15 * 2000L * 2001 / 2, log.GetRows(null, int.MaxValue).Sum(row => row.Total));
        Assert.Contains(log.GetRows(null, int.MaxValue), row => row.Name == "(sin nombre)");
    }

    [Fact]
    public void Command_AcceptsOnlyItsExactForm()
    {
        Assert.Equal($"WinMessages-{Id}", FileWriteCommand.Parse(FileWriteCommand.Create(Id)));
        foreach (var arguments in (string[][])[[], ["--files"], ["--files", @"..\otro"], ["--files", Id, "x"], ["--traffic", Id]])
        {
            Assert.Null(FileWriteCommand.Parse(arguments));
        }
    }

    [Fact]
    public void Helper_DoesNothingWithoutPermission()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.Equal(TrafficResult.NotElevated, FileTrace.Run(FileWriteCommand.Create(Id)));
        }
    }

    [Fact]
    public async Task Client_ListensToTheHelper()
    {
        var frames = new List<FileWriteFrame>();
        Assert.Equal(TrafficResult.Done, await new FileWriteClient(new FakeHelper()).RunAsync(frames.Add, CancellationToken.None));
        Assert.Equal([1000, 1001], frames.Select(frame => frame.Milliseconds));
        Assert.Equal(new FileBytes(5, @"C:\a", 9), Assert.Single(frames[0].Files));
        Assert.Empty(frames[1].Files);
        Assert.Contains(Environment.ProcessId, new FileWriteClient(new FakeHelper()).ReadNames().Keys);
    }

    [Fact]
    public Task Panel_ShowsTheFilesOfTheChosenProgram() => OneThread.RunAsync(async () =>
    {
        var source = new FakeFiles { Frames = [new(1000, [new(1, @"C:\v.mkv", 5 << 20), new(2, @"C:\n.txt", 10)])] };
        var files = new FileWritePanel(source);
        var panel = new DiskActivityPanel(new OneProgram(), files, TimeSpan.FromHours(1));
        panel.Watch(true);
        Assert.True(panel.ShowsPrograms);
        Assert.Contains("Pulsa Ver en qué archivos", files.Empty);

        await files.RunAsync();
        Assert.True(panel.ShowsFiles);
        Assert.Equal([("v.mkv", "copia"), ("n.txt", "(sin identificar)")], files.Items.Select(item => (item.Row.Name, item.Row.Program)));
        Assert.Contains("todos los programas · Ya no se está mirando", files.Title);
        Assert.Contains("C:\\v.mkv\tcopia\t5 MB/s\t5 MB", panel.Text);

        // La primera medida solo sirve para comparar, y puede haber otra en marcha.
        while (panel.Items.Count == 0)
        {
            await panel.SampleAsync();
            await Task.Delay(1);
        }

        panel.SelectedItem = panel.Items.Single();
        Assert.Equal("v.mkv", Assert.Single(files.Items).Row.Name);
        panel.ShowAllCommand.Execute(null);
        Assert.Equal(2, files.Items.Count);
        panel.ForgetCommand.Execute(null);
        Assert.Empty(files.Items);
        Assert.Contains("Pulsa Ver en qué archivos", files.Empty);
        panel.Watch(false);
    });

    [Fact]
    public Task Panel_KeepsWhatItHadWithoutPermission() => OneThread.RunAsync(async () =>
    {
        var source = new FakeFiles { Frames = [new(1000, [new(1, @"C:\v.mkv", 100)])] };
        var files = new FileWritePanel(source) { IsVisible = true };
        await files.RunAsync();
        (source.Frames, source.Result) = ([], null);
        await files.RunAsync();
        Assert.Contains("Sin el permiso", files.Message);
        Assert.Single(files.Items);
        Assert.True(files.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task Panel_Stops() => OneThread.RunAsync(async () =>
    {
        var files = new FileWritePanel(new FakeFiles { Waits = true });
        var running = files.RunAsync();
        Assert.True(files.IsRunning);
        files.StopCommand.Execute(null);
        await running;
        Assert.Equal((false, ""), (files.IsRunning, files.Message));
    });

    private static byte[] Write(int version, int pointerSize, ulong file, uint size, uint flags = 0)
    {
        List<byte> data = [.. new byte[8]];
        void Pointer(ulong value) => data.AddRange(BitConverter.GetBytes(value)[..pointerSize]);
        void Number(uint value) => data.AddRange(BitConverter.GetBytes(value));
        Pointer(1);
        if (version == 0)
        {
            Pointer(2);
        }

        Pointer(3);
        Pointer(file);
        if (version == 1)
        {
            Number(2);
        }

        Number(size);
        Number(flags);
        if (version == 1)
        {
            Number(0);
        }

        return [.. data];
    }

    private static byte[] Name(int pointerSize, ulong file, string name) => [.. BitConverter.GetBytes(file)[..pointerSize], .. Encoding.Unicode.GetBytes(name + "\0")];

    private sealed class OneProgram : IDiskActivityReader
    {
        private int count;

        public DiskReading Read() => new(DateTime.UtcNow.AddSeconds(++count), (0, count), [new(1, 0, "copia", 0, 0, Written: count * 100)]);
    }

    private sealed class FakeHelper : IAdminTask
    {
        public async Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            using var pipe = new NamedPipeClientStream(".", FileWriteCommand.Parse(arguments)!, PipeDirection.Out);
            await pipe.ConnectAsync();
            await using var writer = new StreamWriter(pipe);
            foreach (var line in (string[])["5\t9\tC:\\a", "basura\t\t", "1000", "1001"])
            {
                await writer.WriteLineAsync(line);
            }

            return TrafficResult.Done;
        }
    }
}

internal sealed class FakeFiles : IFileWrites
{
    public IReadOnlyList<FileWriteFrame> Frames { get; set; } = [];

    public int? Result { get; set; } = TrafficResult.Done;

    public bool Waits { get; init; }

    public async Task<int?> RunAsync(Action<FileWriteFrame> add, CancellationToken cancellation)
    {
        foreach (var frame in Frames)
        {
            add(frame);
        }

        await Task.Delay(Waits ? Timeout.Infinite : 1, cancellation);
        return Result;
    }

    public IReadOnlyDictionary<int, string> ReadNames() => new Dictionary<int, string> { [1] = "copia" };
}
