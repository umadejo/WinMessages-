using WinMessages.App;

namespace WinMessages.Core.Tests;

public sealed class JournalStoreTests : IDisposable
{
    private const long Gigabyte = 1L << 30;
    private static readonly DateTime Now = new(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);

    private readonly string root = Directory.CreateTempSubdirectory("WinMessages-registros-").FullName;
    private readonly string target;
    private readonly JournalStore store;

    public JournalStoreTests()
    {
        target = Directory.CreateDirectory(Path.Combine(root, "nas")).FullName;
        store = new(Path.Combine(root, "local"), "EQUIPO");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void Recorder_WritesChunksThatCanBeReadWhileItRuns()
    {
        var recorder = new JournalRecorder(new FakeReader(), store, action => action());
        for (var second = 0; second <= 1300; second++)
        {
            FakeReader.Now = Now.AddSeconds(second);
            recorder.Step(Now.AddSeconds(second));
        }

        // Dos trozos comprimidos y otro abierto. Lo de los últimos 10 segundos todavía no se ha escrito.
        var file = Assert.Single(store.FindLocal());
        Assert.EndsWith(".tsv.gz", file.Path);
        Assert.True(File.Exists(file.Path[..^3]));
        var day = store.Load(file.Path, default);
        Assert.InRange(day.Times.Count, 1285, 1300);
        Assert.Equal("EQUIPO", day.Header.Computer);
        Assert.Contains("programa", day.Programs);
        Assert.Equal(["Disco"], day.Sensors);

        // Se ha cerrado de golpe: la vez siguiente comprime lo que quedaba. Solo falta lo que no se había escrito.
        using var stop = new ManualResetEvent(initialState: true);
        new JournalRecorder(new FakeReader(), store, action => action()).Run(stop);
        Assert.False(File.Exists(file.Path[..^3]));
        day = store.Load(file.Path, default);
        Assert.Equal(1299, day.Times.Count);
        Assert.Equal(day.Times.Distinct().Count(), day.Times.Count);
    }

    [Fact]
    public void Recorder_ChangesTheIntervalAndKeepsGoingWithoutTheOtherFolder()
    {
        store.SaveSettings(new(TimeSpan.FromSeconds(5), Path.Combine(root, "no-existe")));
        var recorder = new JournalRecorder(new FakeReader(), store, action => action());
        for (var second = 0; second <= 100; second += 5)
        {
            FakeReader.Now = Now.AddSeconds(second);
            recorder.Step(Now.AddSeconds(second));
        }

        var day = store.Load(store.FindLocal()[0].Path, default);
        Assert.Equal(TimeSpan.FromSeconds(5), day.Header.Interval);
        Assert.InRange(day.Times.Count, 17, 20);
        Assert.Contains("no existe", store.LoadCopyState()!.Error);
        Assert.Null(store.LoadCopyState()!.Copied);
    }

    [Fact]
    public void Copy_KeepsTodayHereAndMovesFinishedDays()
    {
        var today = Now.ToLocalTime().Date;
        Write(today.AddDays(-1), 1);
        Write(today, 1);
        store.Copy(target, today);
        Assert.Equal([today], store.FindLocal().Select(file => file.Day));
        Assert.Equal([today, today.AddDays(-1)], store.FindCopies(target).Select(file => file.Day));
        Assert.Empty(Directory.GetFiles(Path.Combine(target, "EQUIPO"), "*.tmp"));

        // Con más trozos, la copia crece.
        Write(today, 2);
        store.Copy(target, today);
        Assert.Equal(store.FindLocal()[0].Size, store.FindCopies(target)[0].Size);
        Assert.Equal(20, store.Load(store.FindCopies(target)[0].Path, default).Times.Count);
    }

    [Fact]
    public void Copy_NeverReplacesAnotherRecording()
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 1);
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(target, "EQUIPO")).FullName, JournalFormat.FileName(today));
        File.WriteAllText(path, "de otro");
        Assert.Throws<IOException>(() => store.Copy(target, today));
        Assert.Equal("de otro", File.ReadAllText(path));
        Assert.Single(store.FindLocal());

        // Un día que choca no impide copiar los siguientes.
        Write(today.AddDays(1), 1);
        Assert.Throws<IOException>(() => store.Copy(target, today.AddDays(2)));
        Assert.Equal([today], store.FindLocal().Select(file => file.Day));
        Assert.Equal(2, store.FindCopies(target).Count);
    }

    [Fact]
    public void Load_ReadsTwoStretchesThatWereNotCompressed()
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 2, close: false);
        Assert.Equal(20, store.Load(store.FindLocal()[0].Path, default).Times.Count);
        store.Close();
        Assert.Equal(20, store.Load(store.FindLocal()[0].Path, default).Times.Count);
    }

    [Fact]
    public void Recorder_LosesNothingWhileItCannotWrite()
    {
        var recorder = new JournalRecorder(new FakeReader(), store, action => action());
        void Record(int from, int to)
        {
            for (var second = from; second < to; second++)
            {
                FakeReader.Now = Now.AddSeconds(second);
                recorder.Step(Now.AddSeconds(second));
            }
        }

        Record(0, 595);
        using (new FileStream(store.FindLocal()[0].Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // Aquí toca cerrar el trozo de los 10 minutos.
            Record(595, 700);
        }

        Record(700, 1311);
        var day = store.Load(store.FindLocal()[0].Path, default);
        Assert.InRange(day.Times.Count, 1300, 1310);
        Assert.All(day.Times.Zip(day.Times.Skip(1)), pair => Assert.Equal(TimeSpan.FromSeconds(1), pair.Second - pair.First));
    }

    [Fact]
    public void Append_IsWholeOrNothing()
    {
        using var stream = new FullDisk();
        stream.Write([1, 2, 3]);
        Assert.Throws<IOException>(() => JournalStore.AppendWhole(stream, [4, 5, 6, 7]));
        Assert.Equal([1, 2, 3], stream.ToArray());
        stream.HasSpace = true;
        JournalStore.AppendWhole(stream, [4, 5]);
        Assert.Equal([1, 2, 3, 4, 5], stream.ToArray());

        // Windows deja quitar lo que se acaba de añadir a un fichero, y solo eso.
        var path = Path.Combine(root, "prueba.txt");
        File.WriteAllText(path, "antes");
        using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 0))
        {
            file.Write([1, 2]);
            file.SetLength(5);
        }

        Assert.Equal("antes", File.ReadAllText(path));
    }

    [Fact]
    public void Load_FindsADayThatHasJustBeenCompressed()
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 1, close: false);
        var path = store.FindLocal()[0].Path;
        store.Close();
        Assert.Equal(10, store.Load(path, default).Times.Count);
        Write(today, 2, close: false);
        Assert.Equal(20, store.Load(path, default).Times.Count);
    }

    [Fact]
    public Task Panel_OpensTheLastFileWhenSeveralAreAskedAtOnce() => OneThread.RunAsync(async () =>
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 1);
        Write(today.AddDays(-1), 1);
        var panel = CreatePanel(out _);
        await panel.OpenAsync();
        var files = store.FindLocal();
        await Task.WhenAll(panel.OpenFileAsync(files[1].Path), panel.OpenFileAsync(files[0].Path), panel.OpenFileAsync(files[1].Path));
        Assert.Equal(files[1].Path, panel.SelectedDay!.Path);
        Assert.Equal(files[1].Day, panel.Day!.Times[0].ToLocalTime().Date);
        Assert.False(panel.IsReading);
    });

    [Fact]
    public void Old_OnlyOwnFilesAreRemoved()
    {
        var today = Now.ToLocalTime().Date;
        Write(today.AddDays(-JournalFormat.Days - 1), 1);
        Write(today.AddDays(-JournalFormat.Days), 1);
        string[] others = ["registro-2020-01-01.tsv.gz", "registro-2020-01-01 copia.tsv.gz", "foto.jpg"];
        foreach (var name in others)
        {
            File.WriteAllText(Path.Combine(store.Folder, name), "no es un registro");
        }

        store.RemoveOld(today);
        Assert.All(others, name => Assert.True(File.Exists(Path.Combine(store.Folder, name))));
        Assert.Equal([today.AddDays(-JournalFormat.Days), new(2020, 1, 1)], store.FindLocal().Select(file => file.Day));
    }

    [Fact]
    public void TryFolder_LeavesNothingBehind()
    {
        var (write, read) = store.TryFolder(target);
        Assert.True(write > 0 && read > 0);
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    [Theory]
    [InlineData(@"registros")]
    [InlineData(@"\registros")]
    [InlineData(@"C:registros")]
    [InlineData(@"\\NAS")]
    [InlineData(@"\\?\C:\registros")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"//NAS/registros")]
    [InlineData(@"C:\registros:otro")]
    [InlineData("")]
    public void Folder_RejectsWhatIsNotAFullPath(string text) => Assert.Throws<IOException>(() => JournalFolder.Normalize(text));

    [Fact]
    public void Folder_IsCheckedWithItsRealPath()
    {
        Assert.Equal(@"\\NAS\registros", JournalFolder.Normalize(@" ""\\NAS\registros\"" "));
        Assert.Equal("NAS", JournalFolder.GetComputer(@"\\NAS\registros"));
        Assert.Equal("", JournalFolder.GetComputer(@"D:\registros"));
        Assert.Throws<IOException>(() => JournalFolder.Resolve(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.Throws<DirectoryNotFoundException>(() => JournalFolder.Resolve(Path.Combine(root, "no-existe")));
        Assert.EndsWith("nas", JournalFolder.Resolve(target));
        Assert.Contains("no contesta", JournalFolder.DescribeError(new IOException("x", unchecked((int)0x80070035))));
        Assert.Contains("contraseña", JournalFolder.DescribeError(new IOException("x", unchecked((int)0x8007052E))));
    }

    [Fact]
    public async Task Settings_IgnoreWhatIsNotUnderstood()
    {
        var settings = new JournalSettings(TimeSpan.FromSeconds(10), @"\\NAS\registros");
        store.SaveSettings(settings);
        Assert.Equal(settings, store.LoadSettings());
        Assert.Equal(JournalSettings.Default, JournalSettings.Parse(["intervalo=0", "intervalo=7", "otra cosa"]));

        // La ventana los cambia mientras el registro los lee.
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Assert.Equal(settings, store.LoadSettings());
            }
        });
        for (var time = 0; time < 50; time++)
        {
            store.SaveSettings(settings);
        }

        stop.Cancel();
        await reading;
        store.SaveCopyState(new(Now, "roto\nen dos"));
        Assert.Equal(new(Now, "roto en dos"), store.LoadCopyState());
    }

    [Fact]
    public Task Panel_ShowsADayAndZooms() => OneThread.RunAsync(async () =>
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 3);
        Write(today.AddDays(-1), 1);
        var panel = CreatePanel(out _);
        await panel.OpenAsync();
        Assert.Equal([today, today.AddDays(-1)], panel.Days.Select(option => option.File!.Day));
        Assert.Equal(30, panel.Day!.Times.Count);
        Assert.False(panel.IsZoomed);
        await WaitAsync(() => panel.Rows.Count > 0);

        var (start, end) = (panel.Start, panel.End);
        panel.Show(start.AddSeconds(5), start.AddSeconds(16));
        Assert.True(panel.IsZoomed);
        Assert.True(panel.BackCommand.CanExecute(null) && panel.ForwardCommand.CanExecute(null));
        panel.ZoomOutCommand.Execute(null);
        panel.ZoomOutCommand.Execute(null);
        Assert.Equal((start, end), (panel.Start, panel.End));

        // Ni más cerca del mínimo ni fuera del día.
        panel.Show(end.AddSeconds(-1), end.AddSeconds(50));
        Assert.Equal(end, panel.End);
        panel.Show(start.AddHours(-1), start.AddSeconds(1));
        Assert.Equal((start, true), (panel.Start, panel.End - panel.Start >= TimeSpan.FromSeconds(10)));

        panel.Moment = panel.Day.Times[3];
        await WaitAsync(() => panel.Rows.Count > 0 && panel.Columns.Time.Length == 0);
        panel.SelectedRow = panel.Rows[0];
        Assert.Equal("programa", panel.Program);
        panel.ForgetCommand.Execute(null);
        Assert.Equal((null, null), (panel.Program, panel.Moment));
        Assert.Contains("programa", panel.Text);

        panel.SelectedDay = panel.Days[1];
        await WaitAsync(() => panel.Day!.Times.Count == 10);
    });

    [Fact]
    public Task Panel_HasATabForEachElement() => OneThread.RunAsync(async () =>
    {
        var today = Now.ToLocalTime().Date;
        Write(today, 30);
        Write(today.AddDays(-1), 1);
        var panel = CreatePanel(out _);
        panel.Core = 1;
        Assert.Equal(JournalPanel.AllCores, panel.Core);
        await panel.OpenAsync();
        Assert.True(panel.IsSummary && panel.Kinds.Count > 1 && !panel.ShowsCores);
        Assert.Equal(1, panel.Core);

        // El tramo no cambia al pasar de una a otra.
        var (first, last) = (panel.Day!.Times[0], panel.Day.Times[^1]);
        panel.Show(first.AddSeconds(100), first.AddSeconds(160));
        var range = (panel.Start, panel.End);
        foreach (var kind in Enum.GetValues<JournalChartKind>())
        {
            panel.Tab = (int)kind + 1;
            Assert.Equal([kind], panel.Kinds);
            Assert.Equal((true, kind == JournalChartKind.Cores, range), (panel.IsDetailed, panel.ShowsCores, (panel.Start, panel.End)));
            Assert.Contains(JournalReport.NameOf(kind), panel.ChartSummary);
        }

        panel.Tab = JournalPanel.SetupTab;
        Assert.False(panel.IsDetailed || panel.IsSummary);
        panel.Tab = -1;
        Assert.Equal(JournalPanel.SetupTab, panel.Tab);

        // Núcleos: los del día, y todos.
        Assert.Equal(["Todos los núcleos", "Núcleo 1", "Núcleo 2"], panel.CoreOptions.Select(option => option.Label));
        Assert.Equal("Núcleo 2", panel.SelectedCore.Label);
        panel.AllCoresCommand.Execute(null);
        Assert.Equal(("Todos los núcleos", false), (panel.SelectedCore.Label, panel.AllCoresCommand.CanExecute(null)));
        panel.Core = 7;
        Assert.Equal(JournalPanel.AllCores, panel.Core);

        // Un minuto: alrededor de lo que se ve; con todo a la vista, lo último, y en un hueco, lo más cercano.
        var minute = panel.Lengths[0].Command;
        Assert.False(panel.Lengths[1].Command.CanExecute(null));
        panel.Show(first.AddSeconds(100), first.AddSeconds(200));
        minute.Execute(null);
        Assert.Equal((first.AddSeconds(120), first.AddSeconds(180)), (panel.Start, panel.End));
        panel.ShowAllCommand.Execute(null);
        minute.Execute(null);
        Assert.Equal((last.AddMinutes(-1), last), (panel.Start, panel.End));
        panel.Moment = first.AddSeconds(270);
        panel.ZoomOutCommand.Execute(null);
        minute.Execute(null);
        Assert.InRange(first.AddSeconds(270), panel.Start, panel.End);
        Assert.Contains("Núcleo 2", panel.Text);
        panel.ToggleProgramsCommand.Execute(null);
        Assert.Equal((false, "Mostrar programas"), (panel.ShowsPrograms, panel.ProgramsLabel));

        // Un día más corto que el minuto.
        panel.SelectedDay = panel.Days[1];
        await WaitAsync(() => panel.Day!.Times.Count == 10);
        Assert.False(minute.CanExecute(null));
    });

    [Fact]
    public Task Panel_SaysWhoDidWhatInEachTab() => OneThread.RunAsync(async () =>
    {
        var writer = new JournalWriter(new("OTRO", 1, 16 * Gigabyte, Gigabyte, TimeSpan.FromSeconds(1)));
        var text = string.Concat(Enumerable.Range(0, 61).Select(second => writer.Write(new(
            Now.AddSeconds(second), 10, 5, [15], Gigabyte, 0, 0, 0, 0, 0, 0, 0, [new("juego", 9, Gigabyte, 1), new("copias", 1, 1 << 20, 1)], null)
        {
            Disk = second == 20 ? [new("copias", 0, 50 << 20, 0)] : second == 25 ? [new("copias", 60 << 20, 0, 0)] : second == 30 ? [new("juego", 1 << 20, 0, 9)] : [],
            Network = second == 60 ? new(Now, Now.AddMinutes(1), 0, 0, [new("juego", 5 << 20, 0)]) : null,
        })));
        var path = Path.Combine(root, "otro.tsv");
        File.WriteAllText(path, text);
        var panel = CreatePanel(out _);
        await panel.OpenFileAsync(path);
        await WaitAsync(() => panel.Rows.Count > 0);

        // Cada máximo con su hora, aunque sean del mismo programa.
        Assert.Contains($"pide escribir, copias (50 MB; su máximo, a las {Now.AddSeconds(20).ToLocalTime():HH:mm:ss})", panel.Note);
        Assert.Contains($"pide leer, copias (60 MB; su máximo, a las {Now.AddSeconds(25).ToLocalTime():HH:mm:ss})", panel.Note);

        // Cambiar de pestaña no vuelve a contar: los mismos programas, con otros datos.
        foreach (var (kind, first) in new[] { (JournalChartKind.Disk, "copias"), (JournalChartKind.Paging, "juego"), (JournalChartKind.Network, "juego"), (JournalChartKind.Temperatures, "juego") })
        {
            panel.Tab = (int)kind + 1;
            Assert.Equal(first, panel.Rows[0].Name);
            Assert.Equal(JournalRows.GetColumns(JournalRows.KindOf(panel.Day!, kind), isMoment: false), panel.Columns);
            Assert.NotEqual("", panel.Note);
        }

        panel.Tab = JournalPanel.DiskTab;
        Assert.False(panel.PeakCommand.CanExecute(null));
        panel.SelectedRow = panel.Rows[0];

        // Lo que ha hecho más, contando lectura y escritura. Aunque no se vea ese rato.
        panel.Show(Now.AddSeconds(20), Now.AddSeconds(45));
        panel.PeakCommand.Execute(null);
        Assert.Equal(Now.AddSeconds(25), panel.Moment);
        await WaitAsync(() => panel.Columns.Time.Length == 0);
        Assert.Equal(("copias", "60 MB/s"), (Assert.Single(panel.Rows).Name, panel.Rows[0].Second.Text));
        Assert.Equal(("copias", false), (panel.Program, panel.PeakCommand.CanExecute(null)));
        Assert.Contains("60 MB/s", panel.Text);
    });

    [Fact]
    public Task Panel_AddsTheDaysOfTheOtherFolderAfterwards() => OneThread.RunAsync(async () =>
    {
        var today = Now.ToLocalTime().Date;
        Write(today.AddDays(-1), 1);
        store.Copy(target, today);
        store.SaveSettings(new(TimeSpan.FromSeconds(1), target));
        Assert.Empty(store.FindLocal());
        var panel = CreatePanel(out _);
        await panel.OpenAsync();
        await WaitAsync(() => panel.Day is not null);
        Assert.False(Assert.Single(panel.Days).File!.IsLocal);

        await panel.RefreshAsync();
        Assert.Single(panel.Days);
        Assert.Equal(10, panel.Day!.Times.Count);
    });

    [Fact]
    public Task Panel_SurvivesAWrongFile() => OneThread.RunAsync(async () =>
    {
        var panel = CreatePanel(out _);
        await panel.OpenAsync();
        Assert.Contains("No hay registros", panel.Empty);
        var path = Path.Combine(root, "otro.tsv.gz");
        File.WriteAllText(path, "no es un registro\n");
        await panel.OpenFileAsync(path);
        Assert.Contains("No es un registro", panel.Status);
        Assert.Null(panel.Day);
    });

    [Fact]
    public Task Setup_TestsStepByStepAndOnlyChangesAfterConfirming() => OneThread.RunAsync(async () =>
    {
        var panel = CreatePanel(out var system);
        var setup = panel.Setup;
        await setup.RefreshAsync();
        await setup.ToggleAsync();
        Assert.Equal(RecorderState.Off, system.State);
        setup.Confirm = (_, _) => true;
        await setup.ToggleAsync();
        Assert.Equal(RecorderState.On, system.State);
        Assert.StartsWith("Desactivar", setup.RecordLabel);

        setup.FolderText = target;
        await setup.TestAsync();
        Assert.False(setup.HasFailed);
        Assert.Equal(["1. Entrar en la carpeta", "2. Escribir y leer", "3. Espacio"], setup.Lines.Select(line => line.Name));
        Assert.Empty(Directory.GetFileSystemEntries(target));

        setup.UseCommand.Execute(null);
        await WaitAsync(() => store.LoadSettings().Folder.Length > 0 && !setup.IsBusy);
        Assert.Equal(target, store.LoadSettings().Folder);
        Assert.Contains("Todavía no", setup.CopyText);

        // En la red, primero el equipo y después el puerto. Si uno falla, no se sigue.
        setup.FolderText = @"\\equipo.invalid\registros";
        await setup.TestAsync();
        Assert.True(setup.HasFailed);
        Assert.Equal(["1. Encontrar el equipo", "2. Compartir archivos"], setup.Lines.Select(line => line.Name));
        Assert.Equal(["equipo.invalid", "445"], system.Sent);
    });

    [Fact]
    public Task Setup_DoesNothingAsAdministrator() => OneThread.RunAsync(async () =>
    {
        var panel = CreatePanel(out var system, isAllowed: false);
        panel.Setup.Confirm = (_, _) => true;
        panel.Setup.FolderText = @"\\equipo.invalid\registros";
        await panel.OpenAsync();
        await panel.Setup.ToggleAsync();
        await panel.Setup.TestAsync();
        await panel.Setup.ClearAsync();
        Assert.Empty(system.Sent);
        Assert.Equal(RecorderState.Off, system.State);
        Assert.False(panel.Setup.RecordCommand.CanExecute(null) || panel.Setup.TestCommand.CanExecute(null) || panel.Setup.OpenCommand.CanExecute(null));
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_GetsEverythingFromWindows()
    {
        var reader = new JournalReader();
        var header = reader.ReadHeader(TimeSpan.FromSeconds(1));
        var tracker = new JournalTracker(TimeSpan.FromSeconds(1));
        Assert.Null(tracker.Add(reader.Read(withTemperatures: true)));
        Thread.Sleep(1000);
        var sample = tracker.Add(reader.Read(withTemperatures: false))!;
        Assert.Equal(header.Cores, sample.Cores.Count);
        Assert.InRange(sample.MemoryUsed, 1, header.TotalMemory);
        Assert.InRange(sample.User + sample.System, 0, 100);
        Assert.Contains(sample.Programs, program => program.Memory > 0);
        Assert.InRange(sample.Programs.Sum(program => program.Cpu), 0, 110);
        Assert.NotNull(FolderSpace.Read(Path.GetTempPath()));
    }

    private static async Task WaitAsync(Func<bool> isDone)
    {
        for (var wait = 0; !isDone() && wait < 200; wait++)
        {
            await Task.Delay(20);
        }

        Assert.True(isDone());
    }

    private JournalPanel CreatePanel(out FakeSystem system, bool isAllowed = true)
    {
        system = new();
        return new(store, system, system, new Browser(), isAllowed);
    }

    // Cada trozo lleva 10 muestras.
    private void Write(DateTime day, int chunk, bool close = true)
    {
        for (var item = File.Exists(Path.Combine(store.Folder, JournalFormat.FileName(day))) ? chunk - 1 : 0; item < chunk; item++)
        {
            var writer = new JournalWriter(new("EQUIPO", 2, 16 * Gigabyte, 0, TimeSpan.FromSeconds(1)));
            for (var second = 0; second < 10; second++)
            {
                store.Append(day, writer.Write(new(
                    day.AddHours(1).AddSeconds((item * 10) + second).ToUniversalTime(), 5, 1, [6, 6], Gigabyte, Gigabyte, 0, 0, 0, 0, 0, 0, [new("programa", second, 1 << 20, 1)], null)));
            }

            if (close)
            {
                store.Close();
            }
        }
    }

    /// <summary>Escribe la mitad y falla, como un disco que se llena.</summary>
    private sealed class FullDisk : MemoryStream
    {
        public bool HasSpace { get; set; }

        public override void Write(ReadOnlySpan<byte> buffer) => base.Write(buffer);

        public override void Write(byte[] buffer, int offset, int count)
        {
            base.Write(buffer, offset, HasSpace || Length == 0 ? count : count / 2);
            if (!HasSpace && Position > count)
            {
                throw new IOException("lleno");
            }
        }
    }

    private sealed class FakeReader : IJournalReader
    {
        public static DateTime Now { get; set; } = JournalStoreTests.Now;

        public JournalHeader ReadHeader(TimeSpan interval) => new("EQUIPO", 1, 16 * Gigabyte, 0, interval);

        public JournalReading Read(bool withTemperatures) => new(
            Now, new(Now.ToFileTimeUtc(), [new(0, 0, Now.Ticks / 4, 0)], new(16 * Gigabyte, Gigabyte, 0, 0, 0)), Now.Ticks, 0, 0, new(Now, 0, 0),
            [new(4, 1, "programa", 0, 0, Now.Ticks / 4, 1 << 20)], withTemperatures ? [new("Disco", 40)] : null);
    }

    private sealed class FakeSystem : IRecorderTask, INetworkProbe
    {
        public RecorderState State { get; private set; } = RecorderState.Off;

        public List<string> Sent { get; } = [];

        public RecorderState Read() => State;

        public void TurnOn() => State = RecorderState.On;

        public void TurnOff() => State = RecorderState.Off;

        public Task<ProbeTarget> FindAsync(string host, CancellationToken cancellation)
        {
            Sent.Add(host);
            return Task.FromResult(new ProbeTarget(host, "192.0.2.1", true));
        }

        public Task<PortResult> ConnectAsync(ProbeTarget target, int port, CancellationToken cancellation)
        {
            Sent.Add($"{port}");
            return Task.FromResult(new PortResult(PortOutcome.NoAnswer));
        }

        public Task<PingResult> PingAsync(ProbeTarget target, int size, bool allowsFragments, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<HopResult> SendHopAsync(ProbeTarget target, int hops, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<string> FindNameAsync(string address, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<PortResult> SendUdpAsync(ProbeTarget target, int port, CancellationToken cancellation) => throw new NotSupportedException();

        public Task<ConnectionDetail> InspectAsync(ProbeTarget target, int port, CancellationToken cancellation) => throw new NotSupportedException();
    }
}
