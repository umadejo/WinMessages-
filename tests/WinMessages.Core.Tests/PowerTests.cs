using WinMessages.App;

namespace WinMessages.Core.Tests;

public sealed class PowerTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("WinMessages-perfiles-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static readonly PowerPlan Calm = Plan("Tranquilo", false, 5, 100, 33, 1200, 1, 1, 600, 0);
    private static readonly PowerPlan Fast = Plan("Veloz", true, 100, 100, 5, 0, 0, 0, 900, 0);

    [Theory]
    [InlineData(PowerSettings.MinSpeed, 5u, "5 %")]
    [InlineData(PowerSettings.Disk, 0u, "Nunca")]
    [InlineData(PowerSettings.Disk, 90u, "90 s")]
    [InlineData(PowerSettings.Disk, 1200u, "20 min")]
    [InlineData(PowerSettings.Disk, 7200u, "2 h")]
    [InlineData(PowerSettings.PciExpress, 2u, "Máximo")]
    [InlineData(PowerSettings.PciExpress, 7u, "Valor 7")]
    [InlineData(PowerSettings.Usb, uint.MaxValue, "Valor 4294967295")]
    [InlineData(PowerSettings.Usb, null, "No disponible")]
    public void Format_WritesEachUnit(string key, uint? value, string expected) => Assert.Equal(expected, Find(key).Format(value));

    [Theory]
    [InlineData(PowerSettings.MinSpeed, 5u, 100u, true)]
    [InlineData(PowerSettings.Preference, 33u, 0u, true)]
    [InlineData(PowerSettings.PciExpress, 0u, 2u, false)]
    [InlineData(PowerSettings.Usb, 1u, 0u, true)]
    [InlineData(PowerSettings.Sleep, 1800u, 0u, true)]
    [InlineData(PowerSettings.Sleep, 0u, 1800u, false)]
    [InlineData(PowerSettings.Display, 300u, 600u, true)]
    public void DescribeChange_KnowsWhichWayIsFaster(string key, uint from, uint to, bool isFaster)
    {
        var setting = Find(key);
        Assert.Equal(isFaster ? setting.More : setting.Less, setting.DescribeChange(from, to));
        Assert.Equal("", setting.DescribeChange(to, to));
    }

    [Fact]
    public void Report_PutsTheActivePlanFirstAndMarksDifferences()
    {
        var report = PowerReport.Create(new(DateTime.Now, false, [Calm, Fast]), onBattery: false);

        Assert.Equal(["Veloz", "Tranquilo"], report.Plans.Select(plan => plan.Name));
        Assert.Equal("Veloz", report.Active?.Name);
        Assert.Equal([new("100 %", false), new("5 %", true)], report.Rows.Single(row => row.Key == PowerSettings.MinSpeed).Values);
        Assert.Equal([new("100 %", false), new("100 %", false)], report.Rows.Single(row => row.Key == PowerSettings.MaxSpeed).Values);
        Assert.Contains("Veloz (activo): 100 %", report.ToText());
    }

    [Fact]
    public void Report_KeepsPlansWithoutValuesOrName()
    {
        var empty = new Dictionary<string, uint>();
        var report = PowerReport.Create(new(DateTime.Now, false, [new(Guid.NewGuid(), "a\u001b[31m\nb", true, empty, empty), new(Guid.NewGuid(), "", false, empty, empty), new(Guid.NewGuid(), new string('x', 500), false, empty, empty)]), false);

        Assert.DoesNotContain(report.Plans, plan => plan.Name.Any(char.IsControl) || plan.Name.Length is 0 or > 61);
        Assert.All(report.Rows, row => Assert.All(row.Values, cell => Assert.Equal(new("No disponible", false), cell)));
        var rows = report.Compare(PowerProfile.All[0]);
        Assert.DoesNotContain(rows, row => row.Changes);
    }

    [Fact]
    public void Compare_SaysWhatTheProfileWouldChange()
    {
        var report = PowerReport.Create(new(DateTime.Now, false, [Calm, Fast]), false);
        var rows = report.Compare(Profile("silencioso"));

        Assert.Equal(7, rows.Count(row => row.Changes));
        Assert.Equal("Cambiaría 7 ajustes de tu plan activo, Veloz.", report.Summarize(rows));
        Assert.Equal(("100 %", "80 %", true), rows.Where(row => row.Key == PowerSettings.MaxSpeed).Select(row => (row.Now, row.Then, row.Changes)).Single());
        Assert.Equal(("Nunca", "No lo toca", false), rows.Where(row => row.Key == PowerSettings.Sleep).Select(row => (row.Now, row.Then, row.Changes)).Single());

        var calm = PowerReport.Create(new(DateTime.Now, false, [Calm with { IsActive = true }]), false);
        Assert.StartsWith("No cambiaría nada", calm.Summarize(calm.Compare(Profile("equilibrado"))));
        var none = PowerReport.Create(new(DateTime.Now, false, [Calm]), false);
        Assert.StartsWith("Windows no dice", none.Summarize(none.Compare(Profile("juego"))));
    }

    [Fact]
    public void Profiles_OnlyUseKnownSettingsAndSensibleValues()
    {
        Assert.Equal(PowerSettings.All.Count, PowerSettings.All.Select(setting => setting.Key).Distinct().Count());
        Assert.Equal(PowerSettings.All.Count, PowerSettings.All.Select(setting => setting.Id).Distinct().Count());
        foreach (var profile in PowerProfile.All)
        {
            Assert.All(profile.Values, pair => Assert.DoesNotContain("Valor", Find(pair.Key).Format(pair.Value)));
            Assert.InRange(profile.Values[PowerSettings.MaxSpeed], 50u, 100u);
            Assert.InRange(profile.Values[PowerSettings.MinSpeed], 0u, profile.Values[PowerSettings.MaxSpeed]);
            Assert.InRange(profile.Values[PowerSettings.Preference], 0u, 100u);
        }
    }

    [Fact]
    public Task Panel_ShowsBatteryValuesOnlyInTheTable() => OneThread.RunAsync(async () =>
    {
        var plan = Fast with { Battery = Calm.Plugged };
        var panel = Panel(new FakeWindows([plan]) { HasBattery = true });
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        var changes = panel.Changes;
        panel.Side = panel.Sides[1];

        Assert.True(panel.HasBattery);
        Assert.Equal("5 %", panel.Rows[0].Values[0].Text);
        Assert.Equal(changes, panel.Changes);
        Assert.Equal(PowerSettings.MinSpeed, panel.SelectedRow?.Key);
        Assert.Equal("Plan activo: Veloz", panel.ActiveText);
    });

    [Fact]
    public Task Panel_KeepsTheLastReadingIfTheNextFails() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows([Calm, Fast]);
        var panel = Panel(windows);
        await panel.OpenAsync();
        windows.FailsAt = "Read";
        await panel.RefreshAsync();

        Assert.Equal(2, panel.Plans.Count);
        Assert.StartsWith("No se puede leer los planes de energía", panel.Status);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsThePlansOfThisComputer()
    {
        var snapshot = new PowerReader().Read();

        Assert.NotEmpty(snapshot.Plans);
        Assert.Single(snapshot.Plans, plan => plan.IsActive);
        Assert.All(snapshot.Plans, plan => Assert.NotEmpty(plan.Name));
        Assert.All(snapshot.Plans, plan => Assert.InRange(plan.Plugged[PowerSettings.MaxSpeed], 1u, 100u));
    }

    [Fact]
    public void Store_CreatesItsOwnPlanAndLeavesTheOthersAlone()
    {
        var windows = new FakeWindows([Calm, Fast]);
        var store = Store(windows);
        store.Apply(Fast.Id, "Silencioso", Profile("silencioso").Values);
        store.Apply(Fast.Id, "Juego", Profile("juego").Values);

        // Solo uno propio: el segundo sustituye al primero.
        Assert.Equal(["Tranquilo", "Veloz", "WinMessages: Juego"], windows.Plans.Select(plan => plan.Name));
        Assert.Equal("WinMessages: Juego", windows.Active);
        Assert.Equal(Calm, windows.Plans[0]);
        Assert.Equal(Fast with { IsActive = false }, windows.Plans[1]);
        Assert.Equal(1800u, windows.Plans[2].Plugged[PowerSettings.Display]);
        Assert.Equal(Fast.Battery, windows.Plans[2].Battery);
        Assert.Equal(new[] { windows.Plans[2].Id }, store.Load().Own);

        store.Return(Fast.Id);
        Assert.Equal("Veloz", windows.Active);
        store.Remove(Fast.Id);
        Assert.Equal([Calm, Fast], windows.Plans);
        Assert.Empty(store.Load().Own);
    }

    [Theory]
    [InlineData("Duplicate")]
    [InlineData("Rename")]
    [InlineData("Write")]
    [InlineData("Activate")]
    public void Store_LeavesEverythingAsItWasIfItFails(string step)
    {
        var windows = new FakeWindows([Calm, Fast]);
        var store = Store(windows);
        store.Apply(Fast.Id, "Silencioso", Profile("silencioso").Values);
        var before = windows.Plans.ToList();
        windows.FailsAt = step;

        Assert.ThrowsAny<Exception>(() => store.Apply(Fast.Id, "Juego", Profile("juego").Values));

        Assert.Equal(before, windows.Plans);
        Assert.Equal(new[] { before[2].Id }, store.Load().Own);
        Assert.Equal(Fast.Id, store.Load().Previous);
    }

    [Fact]
    public void Store_KeepsNoteOfAPlanItCannotDelete()
    {
        var windows = new FakeWindows([Calm, Fast]) { FailsAt = "Write", CannotDelete = true };
        var store = Store(windows);
        Assert.Throws<System.ComponentModel.Win32Exception>(() => store.Apply(Fast.Id, "Juego", Profile("juego").Values));
        Assert.Equal(new[] { windows.Plans[2].Id }, store.Load().Own);

        // Después sí se puede quitar.
        windows.CannotDelete = false;
        store.Remove(Fast.Id);
        Assert.Equal([Calm, Fast], windows.Plans);
    }

    [Fact]
    public void Read_SaysWhenThereAreTooManyFiles()
    {
        for (var index = 0; index < 21; index++)
        {
            File.WriteAllText(Path.Combine(folder, $"{index:00}.conf"), $"[perfil]\nnombre=P{index}\n[usb]\nahorro=si");
        }

        var (profiles, problems) = ProfileFiles.Read(folder);
        Assert.Equal("P19", profiles[^1].Label);
        Assert.Contains("20", Assert.Single(problems));
    }

    [Fact]
    public void Store_NeverDeletesAPlanItDoesNotRecognize()
    {
        // Anotado por error o a mano, pero con otro nombre: es del usuario.
        var windows = new FakeWindows([Calm, Fast]);
        Directory.CreateDirectory(Path.Combine(folder, "memoria"));
        File.WriteAllLines(Path.Combine(folder, "memoria", "plan-anterior.txt"), new PowerMemory(Fast.Id, [Calm.Id, Fast.Id]).Format());
        var store = Store(windows);
        store.Remove(Fast.Id);
        store.Apply(Fast.Id, "Juego", Profile("juego").Values);
        store.Remove(Fast.Id);

        Assert.Equal([Calm, Fast], windows.Plans);
        Assert.Throws<InvalidOperationException>(() => store.Return(Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => store.Apply(Guid.NewGuid(), "Juego", Profile("juego").Values));
        Assert.Equal([Calm, Fast], windows.Plans);
    }

    [Fact]
    public Task Panel_AppliesReturnsAndRemoves() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows([Calm, Fast]);
        var panel = Panel(windows);
        await panel.OpenAsync();
        Assert.True(panel.ApplyCommand.CanExecute(null));
        Assert.False(panel.ReturnCommand.CanExecute(null));
        Assert.False(panel.RemoveCommand.CanExecute(null));

        answer = false;
        await panel.ApplyAsync();
        Assert.Equal([Calm, Fast], windows.Plans);

        answer = true;
        await panel.ApplyAsync();
        Assert.Contains("- Procesador: máximo: 100 % → 80 %", questions[^1]);
        Assert.Contains("Tu plan Veloz no se modifica", questions[^1]);
        Assert.Equal("Perfil aplicado. El plan activo es ahora WinMessages: Silencioso.", panel.Message);
        Assert.False(panel.ApplyCommand.CanExecute(null));

        // Con otro perfil se parte otra vez del plan del usuario.
        panel.Profile = panel.Profiles[2];
        await panel.ApplyAsync();
        Assert.Contains("copia de tu plan Veloz", questions[^1]);
        Assert.Contains("Sustituye al plan", questions[^1]);
        Assert.Equal(3, windows.Plans.Count);

        await panel.ReturnAsync();
        Assert.Equal("El plan activo vuelve a ser Veloz.", panel.Message);
        await panel.RemoveAsync();
        Assert.Equal("El plan de WinMessages ya no está.", panel.Message);
        Assert.Equal([Calm, Fast], windows.Plans);
    });

    [Fact]
    public Task Panel_ExplainsWhenWindowsRefuses() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows([Calm, Fast]) { FailsAt = "Duplicate" };
        var panel = Panel(windows);
        await panel.OpenAsync();
        await panel.ApplyAsync();
        Assert.StartsWith("Windows no permite cambiar", panel.Message);
        Assert.False(panel.IsBusy);
    });

    [Fact]
    public Task Panel_ChangesNothingAsAdministrator() => OneThread.RunAsync(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "mio.conf"), "[perfil]\nnombre = Mío\n[usb]\nahorro = no");
        var windows = new FakeWindows([Calm, Fast]);
        var panel = Panel(windows, isAllowed: false);
        await panel.OpenAsync();
        await panel.ApplyAsync();

        Assert.Empty(questions);
        Assert.Equal(PowerProfile.All.Count, panel.Profiles.Count);
        Assert.False(panel.ApplyCommand.CanExecute(null));
        Assert.StartsWith("Como administrador", panel.Message);
    });

    [Fact]
    public Task Panel_AddsTheUsersProfiles() => OneThread.RunAsync(async () =>
    {
        File.WriteAllText(Path.Combine(folder, "mio.conf"), "[perfil]\nnombre = Mío\n[usb]\nahorro = si");
        File.WriteAllText(Path.Combine(folder, "roto.conf"), "[perfil]\nnombre = Roto\n[usb]\nahorro = quizá");
        File.WriteAllText(Path.Combine(folder, "PERFILES.txt"), "no es un perfil");
        var windows = new FakeWindows([Calm, Fast]);
        var panel = Panel(windows);
        panel.ProfileKey = "archivo:mio.conf";
        await panel.OpenAsync();

        Assert.Equal("Mío", panel.Profile?.Label);
        Assert.Equal(PowerProfile.All.Count + 1, panel.Profiles.Count);
        Assert.Contains("roto.conf: línea 4", panel.Message);
        await panel.ApplyAsync();
        Assert.Equal("WinMessages: Mío", windows.Active);
        Assert.Equal(1u, windows.Plans[2].Plugged[PowerSettings.Usb]);
    });

    [Fact]
    public void FindProblem_ComparesTheProfileWithTheBasePlan()
    {
        var slow = Calm with { IsActive = true, Plugged = new Dictionary<string, uint>(Calm.Plugged) { [PowerSettings.MaxSpeed] = 60 } };
        var report = PowerReport.Create(new(DateTime.Now, false, [slow]), false);
        Assert.StartsWith("No se puede aplicar", report.FindProblem(ProfileFiles.Parse("a.conf", "[perfil]\nnombre=a\n[procesador]\nminimo=90")));
        Assert.Equal("", report.FindProblem(Profile("juego")));
    }

    [Fact]
    public void Base_FallsBackToBalancedIfThePreviousPlanIsGone()
    {
        var balanced = Calm with { Id = new("381b4222-f694-41f0-9685-ff5bb260df2e") };
        var own = Plan("WinMessages: Juego", true, 100);
        var other = Calm with { Id = Guid.NewGuid(), Name = "Aaa" };
        var report = PowerReport.Create(new(DateTime.Now, false, [other, balanced, own]), false, new(Guid.NewGuid(), [own.Id]));
        Assert.True(report.IsOwnActive);
        Assert.Equal(balanced.Id, report.Base?.Id);
        Assert.Null(PowerReport.Create(new(DateTime.Now, false, [own]), false, new(null, [own.Id])).Base);
    }

    [Theory]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nmaximo=49", "línea 4")]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nmaximo=101", "línea 4")]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nmaximo=99999999999", "línea 4")]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nminimo=-1", "línea 4")]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nminimo=80\nmaximo=60", "mayor que su máximo")]
    [InlineData("[perfil]\nnombre=a\n[procesador]\nminimo=5\nminimo=6", "repetido")]
    [InlineData("[perfil]\nnombre=a\n[pantalla]\napagar=10", "con su unidad")]
    [InlineData("[perfil]\nnombre=a\n[pantalla]\napagar=30 s", "entre 1 min y 24 h")]
    [InlineData("[perfil]\nnombre=a\n[equipo]\nsuspender=99999 h", "entre 5 min y 24 h")]
    [InlineData("[perfil]\nnombre=a\n[registro]\nclave=1", "no existe el apartado")]
    [InlineData("[perfil]\nnombre=a\n[usb]\ntension=1", "no existe el ajuste")]
    [InlineData("[perfil]\nnombre=a\nhola", "no se entiende")]
    [InlineData("[perfil]\nnombre=a", "no cambia ningún ajuste")]
    [InlineData("[usb]\nahorro=si", "falta el nombre")]
    [InlineData("minimo=5", "no existe el ajuste")]
    [InlineData("", "falta el nombre")]
    public void Parse_RejectsTheWholeFile(string text, string reason) =>
        Assert.Contains(reason, Assert.Throws<FormatException>(() => ProfileFiles.Parse("a.conf", text)).Message);

    [Fact]
    public void Parse_ReadsBothLanguages()
    {
        var spanish = ProfileFiles.Parse("a.conf", "# nota\r\n[Perfil]\r\nNombre = Prueba\r\n[procesador]\r\nMÍNIMO = 5 %  # nota\r\nmáximo = 70\r\npreferencia=80\r\n[disco]\r\napagar=nunca\r\n[pci]\r\nahorro=máximo\r\n[usb]\r\nahorro=sí\r\n[wifi]\r\nahorro=medio\r\n[pantalla]\r\napagar=90 s\r\n[equipo]\r\nsuspender=2 h\r\n");
        var english = ProfileFiles.Parse("a.conf", "[profile]\nname=Prueba\n[processor]\nminimum=5\nmaximum=70\npreference=80\n[disk]\nturn-off=never\n[pci]\nsaving=maximum\n[usb]\nsaving=yes\n[wifi]\nsaving=medium\n[screen]\nturn-off=90s\n[computer]\nsleep=2h");

        Assert.Equal(PowerSettings.All.Count, spanish.Values.Count);
        Assert.Equal(spanish.Values.Order(Comparer), english.Values.Order(Comparer));
        Assert.Equal((5u, 0u, 7200u), (spanish.Values[PowerSettings.MinSpeed], spanish.Values[PowerSettings.Disk], spanish.Values[PowerSettings.Sleep]));
    }

    private static readonly IComparer<KeyValuePair<string, uint>> Comparer = Comparer<KeyValuePair<string, uint>>.Create((left, right) => string.CompareOrdinal(left.Key, right.Key));

    [Fact]
    public void Read_RejectsFilesThatAreTooBigOrNotUtf8()
    {
        File.WriteAllText(Path.Combine(folder, "a.conf"), new string('#', 20_000));
        File.WriteAllBytes(Path.Combine(folder, "b.conf"), [.. "[perfil]\nnombre=M"u8, 0xED, .. "o\n[usb]\nahorro=si"u8]);
        var (profiles, problems) = ProfileFiles.Read(folder);
        Assert.Empty(profiles);
        Assert.Contains("demasiado grande", problems[0]);
        Assert.Contains("UTF-8", problems[1]);
        Assert.Empty(ProfileFiles.Read(Path.Combine(folder, "no-existe")).Problems);
    }

    [Fact]
    public void Template_ExamplesAreValid()
    {
        var text = File.ReadAllText(Path.Combine(FindRoot(), "docs", "PERFILES.txt")).ReplaceLineEndings("\n");
        var examples = System.Text.RegularExpressions.Regex.Matches(text, @"(?:EJEMPLO|EXAMPLE)\n(.*?)\n\n[A-Z]", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.Equal(["Lectura", "Reading"], examples.Select(match => ProfileFiles.Parse("a.conf", match.Groups[1].Value).Label));
    }

    [Fact]
    public void Memory_IgnoresWhatItDoesNotUnderstand()
    {
        var memory = new PowerMemory(Calm.Id, [Fast.Id]);
        var read = PowerMemory.Parse([.. memory.Format(), "propio\tno", "", "otra cosa"]);
        Assert.Equal(memory.Previous, read.Previous);
        Assert.Equal(memory.Own, read.Own);
        Assert.False(read.Owns(Fast));
        Assert.True(read.Owns(Fast with { Name = "WinMessages: Juego" }));
    }

    private static string FindRoot()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "WinMessages.slnx")))
        {
            root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException();
        }

        return root;
    }

    private static PowerSetting Find(string key) => PowerSettings.All.Single(setting => setting.Key == key);

    private static PowerProfile Profile(string key) => PowerProfile.All.Single(profile => profile.Key == key);

    private static PowerPlan Plan(string name, bool isActive, params uint[] values)
    {
        var all = PowerSettings.All.Zip(values).ToDictionary(pair => pair.First.Key, pair => pair.Second);
        return new(Guid.NewGuid(), name, isActive, all, all);
    }

    private PowerStore Store(FakeWindows windows) => new(windows, windows, Path.Combine(folder, "memoria"));

    private PowerPanel Panel(FakeWindows windows, bool isAllowed = true) =>
        new(windows, Store(windows), new FakeBrowser(), folder, isAllowed) { Confirm = (_, text) => { questions.Add(text); return answer; } };

    private readonly List<string> questions = [];
    private bool answer = true;

    // Lo que hace Windows con los planes, en memoria: las pruebas no cambian los de este equipo.
    private sealed class FakeWindows(IEnumerable<PowerPlan> plans) : IPowerReader, IPowerWriter
    {
        public List<PowerPlan> Plans { get; } = [.. plans];

        public bool HasBattery { get; init; }

        public string FailsAt { get; set; } = "";

        public bool CannotDelete { get; set; }

        public string Active => Plans.Single(plan => plan.IsActive).Name;

        public PowerSnapshot Read()
        {
            Check("Read");
            return new(DateTime.Now, HasBattery, [.. Plans]);
        }

        public Guid Duplicate(Guid plan)
        {
            Check("Duplicate");
            var copy = Plans.Single(item => item.Id == plan) with { Id = Guid.NewGuid(), IsActive = false };
            Plans.Add(copy);
            return copy.Id;
        }

        public void Rename(Guid plan, string name) => Change("Rename", plan, item => item with { Name = name });

        public void Write(Guid plan, PowerSetting setting, uint value) =>
            Change("Write", plan, item => item with { Plugged = new Dictionary<string, uint>(item.Plugged) { [setting.Key] = value } });

        public void Activate(Guid plan)
        {
            Check("Activate");
            Assert.Contains(Plans, item => item.Id == plan);
            for (var index = 0; index < Plans.Count; index++)
            {
                Plans[index] = Plans[index] with { IsActive = Plans[index].Id == plan };
            }
        }

        public void Delete(Guid plan)
        {
            Check(CannotDelete ? FailsAt : "Delete");
            Assert.False(Plans.Single(item => item.Id == plan).IsActive);
            Plans.RemoveAll(item => item.Id == plan);
        }

        private void Change(string name, Guid plan, Func<PowerPlan, PowerPlan> change)
        {
            Check(name);
            var index = Plans.FindIndex(item => item.Id == plan);
            Plans[index] = change(Plans[index]);
        }

        private void Check(string name)
        {
            if (FailsAt == name)
            {
                throw new System.ComponentModel.Win32Exception(5);
            }
        }
    }

    private sealed class FakeBrowser : IBrowser
    {
        public void Open(Uri address) => throw new NotSupportedException();

        public void OpenUpdates() => throw new NotSupportedException();

        public void ShowInExplorer(string path) => throw new NotSupportedException();

        public void OpenFolder(string path) => throw new ArgumentException("prueba");
    }
}
