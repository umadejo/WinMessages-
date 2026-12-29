using System.Diagnostics;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class QuotaTests
{
    private const string Editor = @"C:\Programas\editor.exe";
    private const string Browser = @"C:\Programas\navegador.exe";
    private const long Megabyte = 1 << 20;
    private const long Second = TimeSpan.TicksPerSecond;

    [Theory]
    [InlineData(@"C:\Programas\editor.exe", true)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"c:\WINDOWS\System32\svchost.exe", false)]
    [InlineData(@"C:\WindowsApps\juego.exe", true)]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4\MsMpEng.exe", false)]
    [InlineData(@"C:\Yo\propio.exe", false)]
    [InlineData(@"D:\Copia\WinMessages.App.exe", false)]
    [InlineData("editor.exe", false)]
    [InlineData("", false)]
    public void Guard_ProtectsWindowsAndItself(string path, bool expected) => Assert.Equal(expected, QuotaGuard.Allows(path, @"C:\Windows", @"C:\Yo\propio.exe"));

    [Fact]
    public void Guard_AllowsNothingIfItDoesNotKnowWhereWindowsIs() => Assert.False(QuotaGuard.Allows(Editor, "", ""));

    [Fact]
    public void Parse_AcceptsOneLimitOrBoth()
    {
        Assert.Equal(new Quota(20, null), QuotaReport.Parse(" 20 ", ""));
        Assert.Equal(new Quota(null, 2048 * Megabyte), QuotaReport.Parse("", "2048"));
        Assert.Equal(new Quota(1, 50 * Megabyte), QuotaReport.Parse("1", "50"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("0", "")]
    [InlineData("100", "")]
    [InlineData("-1", "")]
    [InlineData("20 %", "")]
    [InlineData("2.5", "100")]
    [InlineData("", "49")]
    [InlineData("", "9999999")]
    public void Parse_RejectsTheRest(string cpu, string memory) => Assert.Throws<FormatException>(() => QuotaReport.Parse(cpu, memory));

    [Fact]
    public void Share_NeverGoesOverTheTotal()
    {
        Assert.Equal([2000], QuotaShare.SplitCpu(2000, [3]));
        Assert.Equal([1000, 1000], QuotaShare.SplitCpu(2000, [0, 0]));
        Assert.Equal([1750, 250], QuotaShare.SplitCpu(2000, [10, 0]));
        Assert.InRange(QuotaShare.SplitCpu(2000, [.. Enumerable.Range(0, 30).Select(index => index * 1.7)]).Sum(), 1900, 2000);

        // Cada uno puede crecer hasta lo que queda libre; sin nada libre, se queda en lo que tiene.
        Assert.Equal([600 * Megabyte, 500 * Megabyte], QuotaShare.SplitMemory(1000 * Megabyte, [500 * Megabyte, 400 * Megabyte]));
        Assert.Equal([700 * Megabyte, 500 * Megabyte], QuotaShare.SplitMemory(1000 * Megabyte, [700 * Megabyte, 500 * Megabyte]));
    }

    [Fact]
    public void Meter_ComparesWithTheLastReading()
    {
        var meter = new QuotaMeter(4);
        var process = Create(1, Editor, cpu: 50 * Second);
        meter.Add(new(100 * Second, [process]));
        Assert.False(meter.HasUse);

        // Dos segundos de procesador en uno, con cuatro núcleos: la mitad. Uno recién abierto cuenta desde que empezó.
        var fresh = new QuotaProcess(2, 100 * Second + 5, Editor, Second, 0, 0);
        var old = new QuotaProcess(3, 5, Editor, 80 * Second, 0, 0);
        meter.Add(new(101 * Second, [process with { Cpu = 52 * Second }, fresh, old]));
        Assert.Equal((50, 25, 0), (meter.GetUse(process), meter.GetUse(fresh), meter.GetUse(old)));
    }

    [Fact]
    public void Quota_KeepsTheWholeProgramInOneGroup()
    {
        var jobs = new FakeJobs();
        var quota = new ActiveQuota(Editor, jobs);
        quota.Set(new(20, 500 * Megabyte));
        quota.Update([Create(1, Editor), Create(2, Editor)], _ => 0);
        var job = Assert.Single(jobs.Open);
        Assert.Equal((2000, 500 * Megabyte), jobs.Limits[job.Key]);
        Assert.Equal([1, 2], job.Value);

        // Uno se cierra y el programa abre otro.
        quota.Update([Create(2, Editor), Create(3, Editor)], _ => 0);
        Assert.Equal([1, 2, 3], Assert.Single(jobs.Open).Value);
        Assert.Equal(1, jobs.Changes);

        quota.Lift();
        Assert.Empty(jobs.Open);
        Assert.Equal((null, null), jobs.Limits[job.Key]);
    }

    [Fact]
    public void Quota_IsSharedIfTheProcessesCannotBeTogether()
    {
        var jobs = new FakeJobs { Alone = [2, 3], Closed = [4] };
        var quota = new ActiveQuota(Browser, jobs);
        quota.Set(new(20, 1000 * Megabyte));
        QuotaProcess[] processes = [Create(1, Browser, commit: 300), Create(2, Browser, commit: 200), Create(3, Browser, commit: 100), Create(4, Browser)];
        quota.Update(processes, process => process.Id == 2 ? 10 : 0);
        Assert.Equal(3, jobs.Open.Count);
        Assert.Equal(1, quota.Missing);
        Assert.InRange(jobs.Open.Keys.Sum(job => jobs.Limits[job].Cpu!.Value), 1900, 2000);
        Assert.Equal([700 * Megabyte, 600 * Megabyte, 500 * Megabyte], jobs.Open.Keys.Select(job => jobs.Limits[job].Memory!.Value));

        // Al cerrarse uno, su grupo se suelta sin tope y los demás se lo reparten.
        quota.Update([processes[0], processes[1]], _ => 0);
        Assert.Equal(2, jobs.Open.Count);
        Assert.Equal([1000, 1000], jobs.Open.Keys.Select(job => jobs.Limits[job].Cpu!.Value));
        Assert.Equal(0, quota.Missing);
    }

    [Fact]
    public void Lift_GoesOnIfOneFails()
    {
        var jobs = new FakeJobs { Alone = [2, 3] };
        var quota = new ActiveQuota(Browser, jobs);
        quota.Set(new(20, null));
        quota.Update([Create(1, Browser), Create(2, Browser), Create(3, Browser)], _ => 0);
        jobs.Broken = jobs.Open.Keys.First();
        Assert.Throws<InvalidOperationException>(quota.Lift);
        Assert.Empty(jobs.Open);
        Assert.Equal(2, jobs.Limits.Values.Count(limits => limits is (null, null)));
    }

    [Fact]
    public Task Panel_SetsAndRemovesAQuota() => OneThread.RunAsync(async () =>
    {
        var (jobs, reader) = (new FakeJobs(), new FakeReader());
        var asked = "";
        var panel = Create(reader, jobs);
        panel.Confirm = (_, text) => (asked = text).Length > 0;
        await panel.SampleAsync();
        Assert.Equal(["editor", "navegador"], panel.Items.Select(item => item.Name));
        Assert.False(panel.SetCommand.CanExecute(null));

        panel.Selected = panel.Items[1];
        panel.CpuText = "20";
        Assert.Contains("0,8", panel.Hint);
        panel.SetCommand.Execute(null);
        Assert.Contains("20 %", asked);
        Assert.Contains(Browser, asked);
        Assert.Contains("Cuota puesta", panel.Message);
        Assert.Equal((2000, null), jobs.Limits[Assert.Single(jobs.Open).Key]);

        // Con una cuota puesta empieza a vigilar por su cuenta.
        await panel.SampleAsync();

        // Pasa a ser la primera y sigue elegida.
        Assert.Equal(["navegador", "editor"], panel.Items.Select(item => item.Name));
        Assert.Equal("navegador", panel.Selected?.Name);
        Assert.Equal("CPU 20 %", panel.Items[0].Quota);

        // Lo escrito para uno no pasa a otro, y al volver se ve su cuota.
        panel.Selected = panel.Items[1];
        Assert.Equal("", panel.CpuText);
        panel.Selected = panel.Items[0];
        Assert.Equal("20", panel.CpuText);

        // Cerrado, conserva la cuota, y al abrirlo otra vez se le pone.
        reader.Processes = [Create(1, Editor)];
        await panel.SampleAsync();
        Assert.Empty(jobs.Open);
        Assert.Contains("cerrado", panel.Detail);
        reader.Processes = [Create(1, Editor), Create(9, Browser)];
        await panel.SampleAsync();
        Assert.Equal([9], Assert.Single(jobs.Open).Value);

        panel.RemoveCommand.Execute(null);
        Assert.Empty(jobs.Open);
        Assert.False(panel.HasQuotas);
        Assert.False(panel.RemoveAllCommand.CanExecute(null));
        panel.Close();
    });

    [Fact]
    public Task Panel_ChangesNothingIfTheAnswerIsNoOrItWouldFail() => OneThread.RunAsync(async () =>
    {
        var jobs = new FakeJobs();
        var panel = Create(new FakeReader(), jobs);
        await panel.SampleAsync();
        panel.Selected = panel.Items[0];
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        Assert.Equal(0, jobs.Created);

        // Menos de lo que ya ha pedido: ni se pregunta.
        panel.Confirm = (_, _) => throw new InvalidOperationException("No se debe preguntar.");
        panel.MemoryText = "60";
        panel.SetCommand.Execute(null);
        Assert.Contains("Ya ha pedido", panel.Message);
        panel.MemoryText = "mucho";
        panel.SetCommand.Execute(null);
        Assert.Contains("número entero", panel.Message);
        Assert.Equal(0, jobs.Created);
        panel.Close();
    });

    [Fact]
    public Task Panel_DoesNotSayItIsDoneIfWindowsRefuses() => OneThread.RunAsync(async () =>
    {
        var jobs = new FakeJobs { Closed = [1] };
        var panel = Create(new FakeReader(), jobs);
        panel.Confirm = (_, _) => true;
        await panel.SampleAsync();
        panel.Selected = panel.Items[0];
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        Assert.Contains("no deja limitar", panel.Message);
        Assert.False(panel.HasQuotas);
        Assert.Empty(jobs.Open);

        // Si falla a medias, tampoco se queda nada puesto.
        jobs.Closed = [];
        jobs.BreaksAll = true;
        panel.SetCommand.Execute(null);
        Assert.Contains("No se ha podido poner", panel.Message);
        Assert.False(panel.HasQuotas);
        Assert.Empty(jobs.Open);
        panel.Close();
    });

    [Fact]
    public Task Panel_LiftsEverythingOnClosingButNotOnChangingLanguage() => OneThread.RunAsync(async () =>
    {
        var jobs = new FakeJobs();
        var first = Create(new FakeReader(), jobs);
        first.Confirm = (_, _) => true;
        await first.SampleAsync();
        first.Selected = first.Items[0];
        first.CpuText = "10";
        first.SetCommand.Execute(null);

        var second = Create(new FakeReader(), jobs);
        second.TakeFrom(first);
        first.Close();
        Assert.Equal((1000, null), jobs.Limits[Assert.Single(jobs.Open).Key]);
        await second.SampleAsync();
        Assert.True(second.HasQuotas);

        second.Close();
        Assert.Empty(jobs.Open);
        Assert.All(jobs.Limits.Values, limits => Assert.Equal((null, null), limits));
    });

    [Fact]
    public Task Panel_DoesNothingAsAdministrator() => OneThread.RunAsync(async () =>
    {
        var panel = new QuotaPanel(new FakeReader(), new FakeJobs(), new FakeBackground(), new FakeBackground(), () => false, isAllowed: false, 4, TimeSpan.FromHours(1));
        await panel.SampleAsync();
        panel.Selected = panel.Items[0];
        Assert.False(panel.SetCommand.CanExecute(null));
        Assert.Contains("administrador", panel.Message);
        panel.Close();
    });

    [Fact]
    public void Upload_GoesWholeToEachGroupAndIsLifted()
    {
        var jobs = new FakeJobs { Alone = [2] };
        var quota = new ActiveQuota(Browser, jobs);
        quota.Set(new(null, null, 200 * 1024));
        quota.Update([Create(1, Browser), Create(2, Browser)], _ => 0);
        Assert.Equal([200 * 1024, 200 * 1024], jobs.Uploads.Values);
        quota.Lift();
        Assert.All(jobs.Uploads.Values, Assert.Null);
    }

    [Fact]
    public void NoticeOnly_DoesNotTouchTheProgram()
    {
        var jobs = new FakeJobs();
        var quota = new ActiveQuota(Browser, jobs);
        quota.Set(new(null, null, null, 60));
        quota.Update([Create(1, Browser)], _ => 0);
        Assert.Equal((0, 0), (jobs.Created, quota.Missing));

        // Si antes tenía un tope, se le quita.
        quota.Set(new(20, null, null, 60));
        quota.Update([Create(1, Browser)], _ => 0);
        Assert.Single(jobs.Open);
        quota.Set(new(null, null, null, 60));
        quota.Update([Create(1, Browser)], _ => 0);
        Assert.Empty(jobs.Open);
        Assert.All(jobs.Limits.Values, limits => Assert.Equal((null, null), limits));
    }

    [Fact]
    public void Parse_AcceptsUploadAndNotice()
    {
        Assert.Equal(new Quota(null, null, 200 * 1024, 60), QuotaReport.Parse("", "", "200", "60"));
        Assert.Equal("subida 200 KB/s · aviso 60 min", QuotaReport.Describe(new(null, null, 200 * 1024, 60)));
        Assert.Equal(["", "", "200", "60"], QuotaReport.ToFields(new(null, null, 200 * 1024, 60)));
        Assert.Throws<FormatException>(() => QuotaReport.Parse("", "", "9", ""));
        Assert.Throws<FormatException>(() => QuotaReport.Parse("", "", "", "1441"));
        Assert.Throws<FormatException>(() => QuotaReport.Parse("", "", "", "0"));
        Assert.DoesNotContain("antitrampas", QuotaReport.Ask(Browser, new(null, null, null, 60), isSaved: false).Text);
        Assert.Contains("conexiones nuevas", QuotaReport.Ask(Browser, new(null, null, 200 * 1024), isSaved: false).Text);
    }

    [Fact]
    public void Saved_StillReadsTheListOfTheFirstVersion()
    {
        var old = SavedQuotas.Parse(["WinMessages cuotas 1", "20\t-\t" + Browser]);
        Assert.Equal(new Quota(20, null), old[Browser]);
        var quotas = new Dictionary<string, Quota> { [Browser] = new(20, null, 200 * 1024, 60), [Editor] = new(null, null, null, 5) };
        Assert.Equal(quotas.OrderBy(item => item.Key), SavedQuotas.Parse(SavedQuotas.Format(quotas)).OrderBy(item => item.Key));
    }

    [Fact]
    public void Counter_OnlyCountsWhileTheWindowIsInFront()
    {
        var quotas = new Dictionary<string, Quota>(StringComparer.OrdinalIgnoreCase) { [Browser] = new(null, null, null, 1), [Editor] = new(20, null) };
        var day = new DateOnly(2026, 12, 29);
        var counter = new UsageCounter(UsageDay.Create(day));
        var clock = TimeSpan.Zero;
        var notices = new List<double>();
        void Pass(int seconds, string? front, int step = 2)
        {
            for (var done = 0; done < seconds; done += step)
            {
                clock += TimeSpan.FromSeconds(step);
                if (counter.Add(day, clock, front, quotas) is { } path)
                {
                    Assert.Equal(Browser, path);
                    notices.Add(counter.Current.Programs[path].Used.TotalMinutes);
                }
            }
        }

        // La primera revisión solo pone el reloj. Lo de los demás programas no se guarda, ni lo que dura una suspensión.
        Pass(2, Browser);
        Pass(40, Browser);
        Pass(300, Editor);
        Pass(300, null);
        Pass(3600, Browser, 3600);
        Assert.Equal(40, counter.Current.Programs[Browser].Used.TotalSeconds);
        Assert.Single(counter.Current.Programs);
        Assert.Empty(notices);

        // Al minuto, y después cada 30 de uso.
        Pass(20, Browser);
        Assert.Equal([1], notices);
        Pass(1798, Browser);
        Assert.Single(notices);
        Pass(2, Browser);
        Assert.Equal([1, 31], notices);

        // Con más minutos se vuelve a contar hasta los nuevos; silenciado, no avisa hasta mañana.
        quotas[Browser] = new(null, null, null, 40);
        Pass(9 * 60, Browser);
        Assert.Equal([1, 31, 40], notices);
        counter.Mute(Browser);
        Pass(3600, Browser);
        Assert.Equal(3, notices.Count);
        Assert.True(UsageDay.Parse(counter.Current.Format())!.Programs[Browser].IsMuted);
        day = day.AddDays(1);
        Pass(60, Browser);
        Assert.Equal((60, false), (counter.Current.Programs[Browser].Used.TotalSeconds, counter.Current.Programs[Browser].IsMuted));

        // Sin aviso, se olvida.
        quotas.Remove(Browser);
        Pass(2, Browser);
        Assert.Empty(counter.Current.Programs);
    }

    [Fact]
    public void Day_IgnoresWhatDoesNotFit()
    {
        var day = new UsageDay(new(2026, 12, 29), new Dictionary<string, ProgramTime> { [Browser] = new(TimeSpan.FromSeconds(75), TimeSpan.FromSeconds(60), true), [Editor] = new(TimeSpan.FromSeconds(5), null, false) });
        var read = UsageDay.Parse(["basura", "programa\t-5\t-\t0\t" + Editor, "programa\t999999\t-\t0\t" + Editor, "programa\t5\t-\t2\t" + Editor, .. day.Format()])!;
        Assert.Equal(day.Day, read.Day);
        Assert.Equal(day.Programs.OrderBy(item => item.Key), read.Programs.OrderBy(item => item.Key));
        Assert.Null(UsageDay.Parse(["programa\t5\t-\t0\t" + Editor]));
        Assert.Null(UsageDay.Parse(["dia\tayer"]));
    }

    [Fact]
    public void Keeper_CountsAndTellsButNeverLimitsForANotice()
    {
        var (jobs, store, front, notifier) = (new FakeJobs(), new FakeBackground(), new FakeFront { Id = 2 }, new FakeNotifier());
        store.Quotas[Browser] = new(null, null, null, 1);
        var clock = TimeSpan.Zero;
        var keeper = new QuotaKeeper(new FakeReader(), jobs, store, 4, new(store, front, notifier, () => new(2026, 12, 29, 10, 0, 0), () => clock));
        for (var pass = 0; pass <= 30; pass++)
        {
            keeper.Step();
            clock += TimeSpan.FromSeconds(2);
        }

        Assert.Equal(Browser, Assert.Single(notifier.Shown).Path);
        Assert.Equal(0, jobs.Created);
        Assert.Equal(60, store.Usage!.Programs[Browser].Used.TotalSeconds);

        // «No avisar más hoy» se guarda, para que lo respete también la copia siguiente.
        notifier.Shown[0].Mute();
        Assert.True(store.Usage.Programs[Browser].IsMuted);
        keeper.Finish();
        Assert.True(notifier.IsClosed);

        // Al quitar el aviso, sus minutos se borran.
        store.Quotas.Clear();
        keeper.Step();
        Assert.Empty(store.Usage.Programs);
    }

    [Fact]
    public Task Panel_CountsOnlyIfNobodyElseDoes() => OneThread.RunAsync(async () =>
    {
        var (background, front, clock, created) = (new FakeBackground(), new FakeFront { Id = 1 }, TimeSpan.Zero, 0);
        var notifier = new FakeNotifier();
        var panel = new QuotaPanel(new FakeReader(), new FakeJobs(), background, background, () => background.State == RecorderState.On, isAllowed: true, 4, TimeSpan.FromDays(1), () =>
        {
            created++;
            return new(background, front, notifier, null, () => clock);
        })
        {
            Confirm = (_, _) => true,
        };
        background.Usage = new(DateOnly.FromDateTime(DateTime.Now).AddDays(-1), new Dictionary<string, ProgramTime> { [Browser] = new(TimeSpan.FromMinutes(9), null, false) });
        await panel.SampleAsync();

        // Lo de ayer se borra.
        Assert.Empty(background.Usage.Programs);
        Assert.Equal(0, created);
        panel.Selected = panel.Items.Single(item => item.Name == "editor");
        panel.MinutesText = "2";
        panel.SetCommand.Execute(null);
        Assert.Contains("Cuota puesta: aviso 2 min", panel.Message);
        for (var pass = 0; pass < 16; pass++)
        {
            await panel.SampleAsync();
            clock += TimeSpan.FromSeconds(9);
        }

        Assert.Equal(1, created);
        Assert.Single(notifier.Shown);
        Assert.Contains("Aviso puesto", panel.Detail);
        Assert.Contains("Hoy lleva 2 min", panel.Detail);

        // Al guardarlas cuenta la otra copia, y aquí se ve lo que ella anota.
        await panel.ToggleSavedAsync();
        Assert.True(notifier.IsClosed);
        Assert.Equal(135, background.Usage.Programs[Editor].Used.TotalSeconds);
        background.Usage = new(background.Usage.Day, new Dictionary<string, ProgramTime> { [Editor] = new(TimeSpan.FromMinutes(7), null, true) });
        await panel.SampleAsync();
        Assert.Contains("Hoy lleva 7 min", panel.Detail);
        Assert.Contains("No avisa más hoy", panel.Detail);
        Assert.Equal(1, created);
        panel.Close();
    });

    private sealed class FakeFront : IForegroundReader
    {
        public int? Id { get; set; }

        public int? Read() => Id;
    }

    private sealed class FakeNotifier : IUsageNotifier
    {
        public List<(string Path, TimeSpan Used, Action Mute)> Shown { get; } = [];

        public bool IsClosed { get; private set; }

        public void Show(string path, TimeSpan used, Action mute) => Shown.Add((path, used, mute));

        public void Close() => IsClosed = true;
    }

    [Fact]
    public void Memory_WaitsIfTheProgramAlreadyHasMore()
    {
        var jobs = new FakeJobs();
        var quota = new ActiveQuota(Editor, jobs);
        quota.Set(new(20, 500 * Megabyte));
        quota.Update([Create(1, Editor, commit: 600)], _ => 0);
        Assert.True(quota.MemoryWaits);
        Assert.Equal((2000, null), jobs.Limits[1]);

        // Al bajar se le pone, y ya no se le quita aunque llegue al tope.
        quota.Update([Create(1, Editor, commit: 400)], _ => 0);
        quota.Update([Create(1, Editor, commit: 500)], _ => 0);
        Assert.False(quota.MemoryWaits);
        Assert.Equal((2000, 500 * Megabyte), jobs.Limits[1]);

        // Cerrado y vuelto a abrir, se mira otra vez.
        quota.Update([], _ => 0);
        quota.Update([Create(2, Editor, commit: 600)], _ => 0);
        Assert.True(quota.MemoryWaits);
        Assert.Null(jobs.Limits[2].Memory);
    }

    [Fact]
    public Task Panel_LimitsTheOthersIfOneProgramFails() => OneThread.RunAsync(async () =>
    {
        var (jobs, reader) = (new FakeJobs(), new FakeReader());
        var panel = Create(reader, jobs);
        panel.Confirm = (_, _) => true;
        await panel.SampleAsync();
        foreach (var path in new[] { Editor, Browser })
        {
            panel.Selected = panel.Items.First(item => item.Path == path);
            (panel.CpuText, panel.MemoryText) = ("20", "");
            panel.SetCommand.Execute(null);
        }

        // El editor se cierra y se abre, y Windows falla con su grupo nuevo. El navegador abre otro proceso.
        reader.Processes = [Create(2, Browser), Create(3, Browser)];
        await panel.SampleAsync();
        jobs.Broken = jobs.Created + 1;
        reader.Processes = [Create(5, Editor), Create(2, Browser), Create(3, Browser), Create(4, Browser)];
        await panel.SampleAsync();
        Assert.Contains(jobs.Open.Values, members => members.SequenceEqual([2, 3, 4]));
        Assert.Contains("roto", panel.Status);
        Assert.Equal(1, panel.Items.First(item => item.Path == Editor).Count);

        jobs.Broken = 0;
        await panel.SampleAsync();
        Assert.DoesNotContain("roto", panel.Status);
        panel.Close();
    });

    [Fact]
    public void Memory_IsNotTakenAsSetIfWindowsFails()
    {
        var jobs = new FakeJobs { BreaksAll = true };
        var quota = new ActiveQuota(Editor, jobs);
        quota.Set(new(null, 500 * Megabyte));
        Assert.Throws<InvalidOperationException>(() => quota.Update([Create(1, Editor, commit: 400)], _ => 0));

        // Mientras tanto ha pedido más: ponérselo ahora lo haría fallar.
        jobs.BreaksAll = false;
        quota.Update([Create(1, Editor, commit: 600)], _ => 0);
        Assert.True(quota.MemoryWaits);
        Assert.Null(jobs.Limits[1].Memory);
    }

    [Fact]
    public void Store_ReplacesAStateThatIsNotItsOwn()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WinMessages-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new QuotaStore(folder);
            foreach (var name in new[] { "estado.txt", "tiempo.txt", "cuotas.txt" })
            {
                File.WriteAllText(Path.Combine(folder, name), new string('x', 1_100_000));
            }

            // Sin esto, las cuotas guardadas no se pondrían nunca más. La lista sí se respeta: es lo que ha elegido el usuario.
            Assert.Empty(store.LoadState().Limited);
            Assert.Null(store.LoadUsage());
            Assert.Throws<InvalidDataException>(() => store.Load());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Store_WaitsIfTheOtherCopyIsReading()
    {
        if (Environment.IsPrivilegedProcess)
        {
            return;
        }

        var folder = Path.Combine(Path.GetTempPath(), "WinMessages-" + Guid.NewGuid().ToString("N"));
        var store = new QuotaStore(folder);
        store.Save(new Dictionary<string, Quota> { [Editor] = new(20, null) });
        try
        {
            var reader = new FileStream(Path.Combine(folder, "cuotas.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
            var closing = Task.Run(async () =>
            {
                await Task.Delay(30);
                reader.Dispose();
            });
            store.Save(new Dictionary<string, Quota> { [Editor] = new(10, null) });
            await closing;
            Assert.Equal(new Quota(10, null), store.Load()[Editor]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Saved_AreReadAsTheyWereWritten()
    {
        var quotas = new Dictionary<string, Quota> { [Browser] = new(20, null), [Editor] = new(null, 500 * Megabyte), [@"D:\Juegos\juego ñ.exe"] = new(5, 2000 * Megabyte) };
        var read = SavedQuotas.Parse(SavedQuotas.Format(quotas));
        Assert.Equal(quotas.OrderBy(item => item.Key), read.OrderBy(item => item.Key));
        Assert.True(read.ContainsKey(Editor.ToUpperInvariant()));

        // Lo que no encaja se ignora.
        string[] lines = [.. SavedQuotas.Format(quotas).Take(1), "200\t-\t" + Editor, "-\t-\t" + Editor, "20\t-\teditor.exe", "20", "", "20\t10\t" + Editor, "20\t-\t" + Browser];
        Assert.Equal(Browser, Assert.Single(SavedQuotas.Parse(lines)).Key);
        Assert.Equal(SavedQuotas.Max, SavedQuotas.Parse([lines[0], .. Enumerable.Range(0, 200).Select(index => $"20\t-\tC:\\p{index}.exe")]).Count);
        Assert.Throws<InvalidDataException>(() => SavedQuotas.Parse(["otra cosa"]));
        Assert.Empty(SavedQuotas.Parse([]));
    }

    [Fact]
    public void State_IsReadAsItWasWritten()
    {
        var state = new QuotaState(new HashSet<(int, long)> { (4, 100), (8, 200) }, new Dictionary<(string, QuotaNotice), int> { [(Editor, QuotaNotice.Refused)] = 2, [(Browser, QuotaNotice.MemoryWaits)] = 1 });
        var read = QuotaState.Parse(["basura", "proceso\tx\t1", "aviso\tOtro\t1\tC:\\a.exe", "aviso\t99\t1\tC:\\a.exe", .. state.Format()]);
        Assert.Equal(state.Limited.Order(), read.Limited.Order());
        Assert.Equal((2, 1, 0), (read.Get(Editor, QuotaNotice.Refused), read.Get(Browser.ToUpperInvariant(), QuotaNotice.MemoryWaits), read.Get(Editor, QuotaNotice.Leftover)));
        Assert.Equal(2, read.Notices.Count);
    }

    [Fact]
    public void Store_KeepsBothFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WinMessages-" + Guid.NewGuid().ToString("N"));
        var store = new QuotaStore(folder);
        Assert.Empty(store.Load());
        Assert.Empty(store.LoadState().Limited);
        if (Environment.IsPrivilegedProcess)
        {
            Assert.Throws<InvalidOperationException>(() => store.Save(new Dictionary<string, Quota>()));
            return;
        }

        try
        {
            store.Save(new Dictionary<string, Quota> { [Editor] = new(20, null) });
            store.SaveState(new(new HashSet<(int, long)> { (4, 5) }, new Dictionary<(string, QuotaNotice), int>()));
            Assert.Equal(new Quota(20, null), store.Load()[Editor]);
            Assert.Equal((4, 5L), Assert.Single(store.LoadState().Limited));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Keeper_SetsTheSavedOnesWhenTheProgramOpens()
    {
        var (jobs, reader, store) = (new FakeJobs(), new FakeReader { Processes = [Create(1, Editor)] }, new FakeBackground());
        store.Quotas[Browser] = new(20, null);
        var keeper = new QuotaKeeper(reader, jobs, store, 4);
        keeper.Step();
        Assert.Empty(jobs.Open);

        reader.Processes = [Create(1, Editor), Create(2, Browser), Create(3, Browser)];
        keeper.Step();
        Assert.Equal([2, 3], Assert.Single(jobs.Open).Value);
        Assert.Equal([(2, 2L), (3, 3L)], store.Written.Limited.Order());

        // Sin cambios no se escribe nada. Cambiar la lista se nota en la siguiente revisión.
        var writes = store.Writes;
        keeper.Step();
        Assert.Equal(writes, store.Writes);
        store.Quotas[Browser] = new(10, null);
        keeper.Step();
        Assert.Equal((1000, null), jobs.Limits[Assert.Single(jobs.Open).Key]);

        // Si la lista no se puede leer, siguen puestas.
        store.IsBroken = true;
        keeper.Step();
        Assert.Single(jobs.Open);
        store.IsBroken = false;
        store.Quotas.Clear();
        keeper.Step();
        Assert.Empty(jobs.Open);
        Assert.All(jobs.Limits.Values, limits => Assert.Equal((null, null), limits));
        Assert.Empty(store.Written.Limited);
    }

    [Fact]
    public void Keeper_LiftsEverythingWhenAskedToStop()
    {
        var (jobs, store) = (new FakeJobs(), new FakeBackground());
        store.Quotas[Browser] = new(20, null);
        using var stop = new ManualResetEvent(true);
        new QuotaKeeper(new FakeReader(), jobs, store, 4).Run(stop);

        Assert.Equal((null, null), Assert.Single(jobs.Limits).Value);
        Assert.Empty(jobs.Open);
        Assert.Empty(store.Written.Limited);
        Assert.Equal(2, store.Writes);
    }

    [Fact]
    public void Keeper_DoesNotLimitTwiceWhatAnotherLeftLimited()
    {
        // La anterior se cerró a la fuerza: el proceso 2 conserva su tope.
        var (jobs, store) = (new FakeJobs(), new FakeBackground { Written = new(new HashSet<(int, long)> { (2, 2), (77, 1) }, new Dictionary<(string, QuotaNotice), int>()) });
        store.Quotas[Browser] = new(20, null);
        var reader = new FakeReader();
        var keeper = new QuotaKeeper(reader, jobs, store, 4);
        keeper.Step();
        Assert.Equal([3], Assert.Single(jobs.Open).Value);
        Assert.Equal(1, store.Written.Get(Browser, QuotaNotice.Leftover));
        Assert.Equal([(2, 2L), (3, 3L)], store.Written.Limited.Order());

        // Al parar bien, lo que no ha podido quitar sigue apuntado.
        keeper.Finish();
        Assert.Equal((2, 2L), Assert.Single(store.Written.Limited));

        // Al volver a abrirlo es otro proceso.
        reader.Processes = [Create(9, Browser)];
        keeper = new QuotaKeeper(reader, jobs, store, 4);
        keeper.Step();
        Assert.Equal([9], Assert.Single(jobs.Open).Value);
        Assert.Equal(0, store.Written.Get(Browser, QuotaNotice.Leftover));
    }

    [Fact]
    public void Keeper_TellsWhatItCouldNotDo()
    {
        var (jobs, store) = (new FakeJobs { Closed = [2] }, new FakeBackground());
        store.Quotas[Browser] = new(20, null);
        store.Quotas[Editor] = new(null, 60 * Megabyte);
        new QuotaKeeper(new FakeReader(), jobs, store, 4).Step();
        Assert.Equal((1, 1), (store.Written.Get(Browser, QuotaNotice.Refused), store.Written.Get(Editor, QuotaNotice.MemoryWaits)));
    }

    [Fact]
    public Task Panel_OnlyWritesTheListWhenTheyAreSaved() => OneThread.RunAsync(async () =>
    {
        var (jobs, background) = (new FakeJobs(), new FakeBackground());
        background.Quotas[Editor] = new(30, null);
        var panel = Create(new FakeReader(), jobs, background);
        await panel.SampleAsync();
        Assert.All(panel.Items, item => Assert.False(item.IsLimited));
        panel.Confirm = (_, _) => true;
        panel.Selected = panel.Items.Single(item => item.Name == "navegador");
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        Assert.Single(jobs.Open);

        // Con «no» no cambia nada.
        panel.Confirm = (_, _) => false;
        await panel.ToggleSavedAsync();
        Assert.Equal((RecorderState.Off, 1), (background.State, jobs.Open.Count));

        // Pasan a la otra copia: la ventana quita la suya para que no haya dos topes.
        var asked = "";
        panel.Confirm = (_, text) => (asked = text).Length > 0;
        await panel.ToggleSavedAsync();
        Assert.Contains("navegador: CPU 20 %", asked);
        Assert.Contains("editor: CPU 30 %", asked);
        Assert.Contains("tarea programada", asked);
        Assert.Equal(RecorderState.On, background.State);
        Assert.Empty(jobs.Open);
        Assert.Equal([Editor, Browser], background.Quotas.Keys.Order());
        await panel.SampleAsync();
        await panel.SampleAsync();
        Assert.All(panel.Items, item => Assert.True(item.IsLimited));
        Assert.Contains("segundo plano", panel.Detail);

        var created = jobs.Created;
        panel.CpuText = "15";
        panel.SetCommand.Execute(null);
        Assert.Equal(new Quota(15, null), background.Quotas[Browser]);
        Assert.Contains("se pone sola", asked);
        panel.RemoveCommand.Execute(null);
        Assert.Equal(Editor, Assert.Single(background.Quotas).Key);
        Assert.Equal(created, jobs.Created);

        // Cerrar la ventana no las quita. Desactivarlas conserva la lista.
        await panel.ToggleSavedAsync();
        Assert.Equal((RecorderState.Off, 1), (background.State, background.Quotas.Count));
        await panel.SampleAsync();
        await panel.SampleAsync();
        Assert.False(panel.HasQuotas);
        panel.Close();
    });

    [Fact]
    public Task Panel_GivesUpItsOwnIfAnotherWindowSavesThem() => OneThread.RunAsync(async () =>
    {
        var (jobs, background) = (new FakeJobs(), new FakeBackground());
        var panel = Create(new FakeReader(), jobs, background);
        panel.Confirm = (_, _) => true;
        await panel.SampleAsync();
        panel.Selected = panel.Items[0];
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        await panel.SampleAsync();
        Assert.Single(jobs.Open);

        background.State = RecorderState.On;
        background.Quotas[Browser] = new(10, null);
        await panel.RefreshAsync();
        await panel.SampleAsync();
        Assert.Empty(jobs.Open);
        Assert.Equal("navegador", Assert.Single(panel.Items, item => item.IsLimited).Name);
        panel.Close();
    });

    [Fact]
    public Task Panel_AddsNoSecondLimitIfAnotherCopyIsSettingThem() => OneThread.RunAsync(async () =>
    {
        var jobs = new FakeJobs();
        var task = new FakeBackground { State = RecorderState.Elsewhere };
        var isKeeping = true;
        var panel = new QuotaPanel(new FakeReader(), jobs, new FakeBackground(), task, () => isKeeping, isAllowed: true, 4, TimeSpan.FromDays(1)) { Confirm = (_, _) => true };
        await panel.SampleAsync();
        Assert.Contains("otra copia", panel.Message);
        panel.Selected = panel.Items[0];
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        Assert.Contains("otra copia", panel.Message);
        Assert.Empty(jobs.Open);

        // Si no termina al desactivarlas, se dice.
        await panel.ToggleSavedAsync();
        await panel.ToggleSavedAsync();
        Assert.Equal(RecorderState.Off, task.State);
        Assert.Contains("sigue en marcha", panel.Message);
        panel.Close();
    });

    [Fact]
    public Task Panel_KeepsItsQuotasIfWindowsRefusesTheTask() => OneThread.RunAsync(async () =>
    {
        var (jobs, background) = (new FakeJobs(), new FakeBackground { Refuses = true });
        var panel = Create(new FakeReader(), jobs, background);
        panel.Confirm = (_, _) => true;
        await panel.SampleAsync();
        panel.Selected = panel.Items[0];
        panel.CpuText = "20";
        panel.SetCommand.Execute(null);
        await panel.ToggleSavedAsync();
        Assert.Contains("No se ha podido hacer el cambio", panel.Message);
        Assert.False(panel.IsBusy);
        Assert.Single(jobs.Open);
        panel.Close();
        Assert.Empty(jobs.Open);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Jobs_WorkOnThisComputer()
    {
        var jobs = new QuotaJobs();
        var reading = jobs.Read();
        Assert.All(reading.Processes, process => Assert.True(QuotaGuard.Allows(process.Path, Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.ProcessPath!)));

        // La memoria pedida es la que da .NET por otra vía.
        using var own = Process.GetCurrentProcess();
        var counter = new PagingReader().Read()!.Single(item => item.Id == own.Id);
        Assert.InRange(counter.Commit, own.PrivateMemorySize64 * 0.8, own.PrivateMemorySize64 * 1.25);
        if (Environment.IsPrivilegedProcess)
        {
            return;
        }

        // Un grupo vacío, sin limitar a nadie: Windows rechazaría unas estructuras mal hechas.
        var job = jobs.Create();
        jobs.Limit(job, 500, 100 * Megabyte, 200 * 1024);
        jobs.Limit(job, null, null, null);
        Assert.False(jobs.Add(job, new(Environment.ProcessId, 1, Editor, 0, 0, 0)));
        jobs.Close(job);
    }

    private static QuotaPanel Create(IQuotaReader reader, IQuotaJobs jobs, FakeBackground? background = null) => new(reader, jobs, background ??= new(), background, () => background.State == RecorderState.On, isAllowed: true, 4, TimeSpan.FromHours(1));

    private static QuotaProcess Create(int id, string path, long cpu = 0, long commit = 100) => new(id, id, path, cpu, 50 * Megabyte, commit * Megabyte);

    private sealed class FakeReader : IQuotaReader
    {
        private long clock = 1000 * Second;

        public IReadOnlyList<QuotaProcess> Processes { get; set; } = [Create(1, Editor), Create(2, Browser), Create(3, Browser)];

        public QuotaReading Read() => new(clock += Second, Processes);
    }

    private sealed class FakeBackground : IQuotaStore, IRecorderTask
    {
        public Dictionary<string, Quota> Quotas { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

        public QuotaState Written { get; set; } = QuotaState.Empty;

        public int Writes { get; private set; }

        public bool IsBroken { get; set; }

        public bool Refuses { get; set; }

        public RecorderState State { get; set; }

        public Dictionary<string, Quota> Load() => IsBroken ? throw new IOException("roto") : new(Quotas, Quotas.Comparer);

        public void Save(IReadOnlyDictionary<string, Quota> quotas) => Quotas = new(quotas, StringComparer.OrdinalIgnoreCase);

        public QuotaState LoadState() => Written;

        public UsageDay? Usage { get; set; }

        public UsageDay? LoadUsage() => Usage;

        public void SaveUsage(UsageDay day) => Usage = day;

        public void SaveState(QuotaState state) => (Written, Writes) = (state, Writes + 1);

        public RecorderState Read() => State;

        public void TurnOn() => State = Refuses ? throw new UnauthorizedAccessException("no") : RecorderState.On;

        public void TurnOff() => State = RecorderState.Off;
    }

    private sealed class FakeJobs : IQuotaJobs
    {
        /// <summary>Grupos abiertos y quién ha entrado.</summary>
        public SortedDictionary<nint, List<int>> Open { get; } = [];

        public Dictionary<nint, (int? Cpu, long? Memory)> Limits { get; } = [];

        public SortedDictionary<nint, long?> Uploads { get; } = [];

        /// <summary>Los que solo entran en un grupo vacío.</summary>
        public int[] Alone { get; set; } = [];

        /// <summary>Los que Windows no deja limitar.</summary>
        public int[] Closed { get; set; } = [];

        public nint Broken { get; set; }

        public bool BreaksAll { get; set; }

        public int Created { get; private set; }

        public int Changes { get; private set; }

        public nint Create()
        {
            Open[++Created] = [];
            return Created;
        }

        public bool Add(nint job, QuotaProcess process)
        {
            if (Closed.Contains(process.Id) || (Alone.Contains(process.Id) && Open[job].Count > 0))
            {
                return false;
            }

            Open[job].Add(process.Id);
            return true;
        }

        public void Limit(nint job, int? cpu, long? memory, long? upload)
        {
            Uploads[job] = upload;
            if (BreaksAll || job == Broken)
            {
                throw new InvalidOperationException("roto");
            }

            Changes++;
            Limits[job] = (cpu, memory);
        }

        public void Close(nint job) => Assert.True(Open.Remove(job));
    }
}
