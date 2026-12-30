using WinMessages.App;

namespace WinMessages.Core.Tests;

public sealed class AdapterTests : IDisposable
{
    private static readonly Guid Cable = new("11111111-2222-3333-4444-555555555555");
    private static readonly string[] OnOff = ["0", "1"];

    private readonly string folder = Directory.CreateTempSubdirectory("WinMessages-tarjetas-").FullName;
    private readonly List<string> questions = [];
    private bool answer = true;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Rows_ExplainEachSavingAndSayWhoMadeIt()
    {
        var rows = AdapterReport.CreateRows(Card(), AdapterMemory.Empty.Remember(Cable, "GigaLite", "0"));

        Assert.Equal(["Ethernet de bajo consumo (EEE)", "Giga Lite", "Windows puede apagar la tarjeta"], rows.Select(row => row.Name));
        Assert.Equal(["Desactivado", "Activado", "Activado"], rows.Select(row => row.Now));
        Assert.Equal(["Activado", "", ""], rows.Select(row => row.Factory));
        Assert.Equal(["", "Desactivado", ""], rows.Select(row => row.Before));
        Assert.Equal(["Común a todas las marcas", "Propio del fabricante", "De Windows"], rows.Select(row => row.Kind));
        Assert.Contains("«Giga Lite»", rows[1].Meaning);

        Assert.Equal(["1", "0", "0"], rows.Select(row => row.Turns));
        Assert.Equal(["", "0", ""], rows.Select(row => row.Previous));
    }

    [Theory]
    [InlineData("2", "0", "1", "2")]
    [InlineData("1", "1")]
    [InlineData("0")]
    [InlineData("", "0", "1")]
    public void Settings_ThatAreNotASwitchAreOnlyShown(string value, params string[] valid)
    {
        var card = Card() with { CanTurnOff = null, Settings = [new("*EEE", "EEE", value, "", valid)] };
        var row = Assert.Single(AdapterReport.CreateRows(card, AdapterMemory.Empty.Remember(Cable, "*EEE", "1")));
        Assert.Equal(("", ""), (row.Turns, row.Previous));
    }

    [Fact]
    public void Report_CleansNamesAndHidesOtherSettings()
    {
        var card = Card() with
        {
            Name = "a\u001b[31m\nb", Description = new string('x', 500),
            Settings = [new("NetworkAddress", "Dirección", "1", "", OnOff), new("SipsEnabled", "\u001b[2J" + new string('y', 500), "1", "", OnOff)],
        };
        var text = AdapterReport.ToText([card], AdapterMemory.Empty);

        Assert.DoesNotContain("Dirección", text);
        Assert.DoesNotContain('\u001b', text);
        Assert.All(text.Split(Environment.NewLine), line => Assert.True(line.Length < 120));
        Assert.Equal("Tarjeta sin nombre", AdapterReport.NameOf(card with { Name = " " }));
    }

    [Fact]
    public void Sort_PutsConnectedCardsFirst()
    {
        var off = Card() with { Name = "A", IsConnected = false };
        Assert.Equal(["Ethernet", "A", "Z"], AdapterReport.Sort([off with { Name = "Z", Settings = [] }, off, Card()]).Select(card => card.Name));
    }

    [Fact]
    public void Command_OnlyAcceptsKnownSavings()
    {
        Assert.All(["*EEE", "GigaLite", "apagar"], keyword => Assert.Equal(new(Cable, keyword, "0"), AdapterCommand.Parse(new AdapterCommand(Cable, keyword, "0").ToArguments())));

        var id = Cable.ToString();
        string[][] bad =
        [
            [], ["--adapter"], ["--adapter", id, "*EEE"], ["--adapter", id, "*EEE", "2"], ["--adapter", id, "*EEE", ""], ["--adapter", id, "*EEE", "1", "x"],
            ["--adapter", id, "NetworkAddress", "1"], ["--adapter", id, "Apagar", "1"], ["--adapter", id, "", "1"], ["--adapter", $"{{{id}}}", "*EEE", "1"],
            ["--adapter", "Ethernet", "*EEE", "1"], ["--firewall", id, "*EEE", "1"],
        ];
        Assert.All(bad, arguments => Assert.Null(AdapterCommand.Parse(arguments)));
    }

    [Fact]
    public void Apply_NeedsPermission()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.Equal(AdapterResult.NotElevated, AdapterStore.Apply(new AdapterCommand(Cable, "*EEE", "0").ToArguments()));
        }
    }

    [Fact]
    public void Memory_KeepsTheFirstValueAndIgnoresWhatItDoesNotUnderstand()
    {
        var memory = AdapterMemory.Empty.Remember(Cable, "*EEE", "1").Remember(Cable, "*eee", "0").Remember(Cable, "GigaLite", "0");
        Assert.Equal("1", memory.Find(Cable, "*EEE"));

        var read = AdapterMemory.Parse([.. memory.Format(), $"{Cable}\t*eee\t0", "", "otra cosa", $"{Cable}\tNetworkAddress\t1", $"{Cable}\t*EEE\t9"]);
        Assert.Equal(memory.Values, read.Values);
        Assert.Null(read.Forget(Cable, "*EEE").Find(Cable, "*EEE"));
        Assert.Equal("0", read.Forget(Cable, "*EEE").Find(Cable, "GigaLite"));
    }

    [Fact]
    public void Notes_AreKeptInTheirFolder()
    {
        var notes = new AdapterNotes(Path.Combine(folder, "nueva"));
        Assert.Empty(notes.Load().Values);
        notes.Save(AdapterMemory.Empty.Remember(Cable, "*EEE", "1"));
        Assert.Equal("1", notes.Load().Find(Cable, "*EEE"));

        File.WriteAllText(Path.Combine(folder, "nueva", "tarjetas-de-red.txt"), new string('x', 200_000));
        Assert.Empty(notes.Load().Values);
    }

    [Fact]
    public Task Panel_ChangesOneSavingAndGoesBack() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = Panel(windows);
        await panel.OpenAsync();
        Assert.False(panel.ToggleCommand.CanExecute(null));
        panel.SelectedRow = panel.Rows[1];
        Assert.False(panel.UndoCommand.CanExecute(null));

        await panel.ToggleAsync();
        Assert.Equal("0", windows.Value("GigaLite"));
        Assert.Equal("Ahorro desactivado.", panel.Message);
        Assert.Equal(("Desactivado", "Activado"), (panel.SelectedRow!.Now, panel.SelectedRow.Before));
        Assert.Contains("Se desactiva «Giga Lite» en la tarjeta Ethernet.", questions[0]);
        Assert.Contains("cortarse", questions[0]);

        Assert.True(panel.UndoCommand.CanExecute(null));
        await panel.UndoAsync();
        Assert.Equal("1", windows.Value("GigaLite"));
        Assert.Equal("Ahorro activado.", panel.Message);
        Assert.Equal("", panel.SelectedRow!.Before);
        Assert.Empty(windows.Memory.Values);
        Assert.Equal(2, windows.Sent.Count);
        Assert.False(panel.IsBusy);
    });

    [Fact]
    public Task Panel_ChangesNothingIfTheUserSaysNo() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];

        answer = false;
        await panel.ToggleAsync();
        Assert.Empty(windows.Sent);
        Assert.Empty(windows.Memory.Values);

        // Dice que sí en la ventana y que no a Windows.
        answer = true;
        windows.Code = null;
        await panel.ToggleAsync();
        Assert.Equal("No se ha dado el permiso: no se ha cambiado nada.", panel.Message);
        Assert.Empty(windows.Memory.Values);
    });

    [Fact]
    public Task Panel_ChangesWhetherWindowsTurnsItOff() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[^1];
        Assert.Contains("Administrador de dispositivos", panel.Detail);

        await panel.ToggleAsync();
        Assert.Equal(new(Cable, "apagar", "0"), Assert.Single(windows.Sent));
        Assert.Contains("Se desactiva «Windows puede apagar la tarjeta» en la tarjeta Ethernet.", questions[0]);
        Assert.Equal(("Ahorro desactivado.", "Desactivado", "Activado"), (panel.Message, panel.SelectedRow!.Now, panel.SelectedRow.Before));
        Assert.Equal("1", AdapterMemory.Parse(windows.Memory.Format()).Find(Cable, "apagar"));

        await panel.UndoAsync();
        Assert.Equal(("Activado", ""), (panel.SelectedRow!.Now, panel.SelectedRow.Before));
        Assert.Empty(windows.Memory.Values);

        // No todas las tarjetas tienen la casilla.
        Assert.Null((Card() with { CanTurnOff = null }).Find("apagar"));
    });

    [Fact]
    public Task Panel_SaysWhenTheCardDoesNotAnswerOrObey() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows { Ignores = true };
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        Assert.Equal("La tarjeta no ha aceptado el cambio.", panel.Message);

        // La tarjeta desaparece mientras se reinicia: lo anotado se conserva para volver.
        windows.Ignores = false;
        windows.Vanishes = true;
        await panel.ToggleAsync();
        Assert.StartsWith("El cambio está hecho, pero la tarjeta aún no contesta.", panel.Message);
        Assert.Equal("0", windows.Memory.Find(Cable, "*EEE"));
        Assert.Equal("Windows no da ninguna tarjeta de red.", panel.Empty);

        windows.Vanishes = false;
        await panel.RefreshAsync();
        panel.SelectedRow = panel.Rows[0];
        Assert.True(panel.UndoCommand.CanExecute(null));
    });

    [Fact]
    public Task Panel_DoesNotChangeWhatItCannotNote() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows { CannotSave = true };
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        Assert.Empty(windows.Sent);
        Assert.StartsWith("No se ha podido hacer el cambio", panel.Message);
        Assert.False(panel.IsBusy);
    });

    [Fact]
    public Task Panel_SaysItIsDoneEvenIfItCannotForget() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        windows.SavesLeft = 1;
        await panel.UndoAsync();
        Assert.Equal("0", windows.Value("*EEE"));
        Assert.Equal("Ahorro desactivado.", panel.Message);
        Assert.Equal("", panel.SelectedRow!.Before);
    });

    [Fact]
    public Task Panel_DoesNotTrustAReadingFromBeforeTheChange() => OneThread.RunAsync(async () =>
    {
        // Una lectura estaba a medias al cambiar, y la siguiente falla: no se sabe cómo ha quedado.
        var windows = new FakeWindows();
        var panel = Panel(windows);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        using var gate = new ManualResetEventSlim();
        windows.Gate = gate;
        windows.WhenAsked = () =>
        {
            _ = panel.RefreshAsync();
            _ = Task.Run(async () =>
            {
                await Task.Delay(200);
                windows.FailsAfter = 1;
                gate.Set();
            });
        };
        await panel.ToggleAsync();
        Assert.StartsWith("El cambio está hecho, pero", panel.Message);
    });

    [Fact]
    public Task Panel_ChangesNothingAsAdministrator() => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = Panel(windows, isAllowed: false);
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        Assert.False(panel.ToggleCommand.CanExecute(null));
        await panel.ToggleAsync();
        Assert.Empty(windows.Sent);
        Assert.StartsWith("Como administrador", panel.Message);
    });

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsTheCardsOfThisComputer()
    {
        var snapshot = new AdapterStore().Read();
        Assert.All(snapshot.Cards, card => Assert.NotEqual(Guid.Empty, card.Id));
        Assert.All(snapshot.Cards.SelectMany(card => card.Settings), setting => Assert.True(AdapterSettings.IsKnown(setting.Keyword)));
    }

    internal static Task AskEverythingAsync(Func<string, string, bool> confirm) => OneThread.RunAsync(async () =>
    {
        var windows = new FakeWindows();
        var panel = new AdapterPanel(windows, windows, windows, true) { Confirm = confirm };
        await panel.OpenAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.ToggleAsync();
        Assert.Empty(windows.Sent);
    });

    private static NetworkCard Card() => new(Cable, "Ethernet", "Tarjeta de ejemplo", false, true, true,
        [new("*EEE", "Energy-Efficient Ethernet", "0", "1", OnOff), new("GigaLite", "Giga Lite", "1", "", OnOff)]);

    private AdapterPanel Panel(FakeWindows windows, bool isAllowed = true) =>
        new(windows, windows, windows, isAllowed) { Confirm = (_, text) => { questions.Add(text); return answer; } };

    // Una tarjeta en memoria: las pruebas no cambian las de este equipo.
    private sealed class FakeWindows : IAdapterReader, IAdapterNotes, IAdminTask
    {
        private NetworkCard card = Card();

        public AdapterMemory Memory { get; private set; } = AdapterMemory.Empty;

        public List<AdapterCommand> Sent { get; } = [];

        public int? Code { get; set; } = AdapterResult.Done;

        public bool Ignores { get; set; }

        public bool Vanishes { get; set; }

        public bool CannotSave { get; init; }

        public int SavesLeft { get; set; } = int.MaxValue;

        public ManualResetEventSlim? Gate { get; set; }

        public Action? WhenAsked { get; set; }

        /// <summary>Lecturas que salen bien antes de empezar a fallar.</summary>
        public int FailsAfter { get; set; } = int.MaxValue;

        public string Value(string keyword) => card.Settings.Single(setting => setting.Keyword == keyword).Value;

        public AdapterSnapshot Read()
        {
            var snapshot = new AdapterSnapshot(DateTime.Now, Vanishes ? [] : [card]);
            Gate?.Wait();
            return FailsAfter-- > 0 ? snapshot : throw new IOException("prueba");
        }

        public AdapterMemory Load() => Memory;

        public void Save(AdapterMemory memory) => Memory = CannotSave || SavesLeft-- <= 0 ? throw new IOException("lleno") : memory;

        public async Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            await Task.Yield();
            var command = AdapterCommand.Parse(arguments)!;
            WhenAsked?.Invoke();
            Sent.Add(command);
            if (Code == AdapterResult.Done && !Ignores)
            {
                card = command.Keyword == AdapterSettings.TurnOff ? card with { CanTurnOff = command.Value == "1" } : card with { Settings = [.. card.Settings.Select(setting => setting.Keyword == command.Keyword ? setting with { Value = command.Value } : setting)] };
            }

            return Code;
        }
    }
}
