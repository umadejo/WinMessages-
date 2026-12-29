using System.IO.Pipes;
using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>Con datos inventados: ninguna prueba lee ni cambia las excepciones de este equipo.</summary>
public class DefenderTests
{
    private const string Game = @"C:\Juegos\MiJuego";
    private const string Id = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData(@"C:\Juegos\MiJuego")]
    [InlineData(@"D:\Juegos")]
    [InlineData(@"C:\Program Files\Editor")]
    [InlineData(@"C:\Program Files (x86)\Editor\editor.exe")]
    [InlineData(@"C:\ProgramData\Editor")]
    [InlineData(@"C:\Users\ana\Documents\Proyecto")]
    [InlineData(@"C:\Users\ana\AppData\Local\Programs\Editor")]
    [InlineData(@"C:\Users\ana\AppData\Roaming\Editor")]
    [InlineData(@"C:\Users\ana\OneDrive\Documentos\Proyecto")]
    public void Guard_AcceptsOneProgram(string path) => Assert.Null(ExclusionGuard.Check(path, _ => true, item => item));

    [Theory]
    [InlineData(@"C:\", "unidad entera")]
    [InlineData(@"D:\", "unidad entera")]
    [InlineData(@"C:\Windows", "Es de Windows")]
    [InlineData(@"c:\windows\System32\Tasks", "Es de Windows")]
    [InlineData(@"D:\Windows.old\x", "Es de Windows")]
    [InlineData(@"C:\Users\ana\Downloads", "descargas")]
    [InlineData(@"C:\Users\ana\Downloads\programa\a.exe", "descargas")]
    [InlineData(@"D:\Descargas", "descargas")]
    [InlineData(@"C:\Temp", "descargas")]
    [InlineData(@"C:\Users\ana\AppData\Local\Temp\x", "descargas")]
    [InlineData(@"C:\Users\ana\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup", "descargas")]
    [InlineData(@"C:\Program Files", "amplia")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender", "amplia")]
    [InlineData(@"C:\Program Files\Common Files", "amplia")]
    [InlineData(@"C:\Users", "amplia")]
    [InlineData(@"C:\Users\ana", "amplia")]
    [InlineData(@"C:\Users\ana\Desktop", "amplia")]
    [InlineData(@"C:\Users\ana\OneDrive - Empresa", "amplia")]
    [InlineData(@"C:\Users\ana\OneDrive\Escritorio", "amplia")]
    [InlineData(@"C:\Users\ana\AppData\Local", "amplia")]
    [InlineData(@"C:\Users\ana\AppData\Local\Programs", "amplia")]
    [InlineData("", "ruta completa")]
    [InlineData("juego.exe", "ruta completa")]
    [InlineData("*.exe", "ruta completa")]
    [InlineData(@"C:\Juegos\*", "ruta completa")]
    [InlineData(@"C:\Juegos\jueg?", "ruta completa")]
    [InlineData(@"C:\%TEMP%\x", "ruta completa")]
    [InlineData(@"C:Juegos", "ruta completa")]
    [InlineData(@"C:/Juegos/x", "ruta completa")]
    [InlineData(@"\\nas\juegos\x", "ruta completa")]
    [InlineData(@"\\?\C:\Juegos\x", "ruta completa")]
    [InlineData(@"C:\Juegos\..\Windows", "ruta completa")]
    [InlineData(@"C:\Juegos\", "ruta completa")]
    [InlineData(@"C:\Juegos. ", "ruta completa")]
    [InlineData(@"C:\Juegos\a.exe:oculto", "ruta completa")]
    [InlineData("C:\\Juegos\\a\u202Eexe.txt", "ruta completa")]
    [InlineData("C:\\Juegos\\a\nb", "ruta completa")]
    public void Guard_RejectsWhatIsNotOneProgram(string path, string reason)
    {
        Assert.Contains(reason, ExclusionGuard.Check(path, _ => true, item => item));
        Assert.Null(DefenderCommand.Parse([DefenderCommand.Switch, Id, "es", "Add", path]));
    }

    [Fact]
    public void Guard_RejectsLinksAndWhatDoesNotExist()
    {
        Assert.Contains("no existe", ExclusionGuard.Check(Game, _ => false, item => item));
        Assert.Contains("enlace", ExclusionGuard.Check(Game, _ => true, _ => @"C:\Windows"));
        Assert.Equal("roto", ExclusionGuard.Check(Game, _ => true, _ => throw new IOException("roto")));
        Assert.Contains("ruta completa", ExclusionGuard.CheckForm(@"C:\" + new string('a', ExclusionGuard.MaxPath)));
        Assert.Equal(Game, ExclusionGuard.Clean($" \"{Game}\\\" "));
    }

    [Fact]
    public void Command_ArrivesAsItWasSent()
    {
        DefenderCommand[] commands =
        [
            new(Id, "es", DefenderAction.List), new(Id, "en", DefenderAction.Add, new(ExclusionKind.Path, Game)),
            new(Id, "es", DefenderAction.Remove, new(ExclusionKind.Extension, ".abc")), new(Id, "es", DefenderAction.Remove, new(ExclusionKind.Path, @"C:\*")),
        ];
        Assert.All(commands, command => Assert.Equal(command, DefenderCommand.Parse(command.ToArguments())));
    }

    [Theory]
    [InlineData]
    [InlineData("--defender")]
    [InlineData("--defender", Id, "es")]
    [InlineData("--defender", Id, "es", "Set", Game)]
    [InlineData("--defender", Id, "es", "List", "x")]
    [InlineData("--defender", Id, "es", "Add", Game, "x")]
    [InlineData("--defender", Id, "es", "Remove", Game)]
    [InlineData("--defender", Id, "es", "Remove", "4", Game)]
    [InlineData("--defender", Id, "es", "Remove", "0", "")]
    [InlineData("--defender", Id, "fr", "List")]
    [InlineData("--defender", @"..\otro", "es", "List")]
    [InlineData("--firewall", Id, "es", "List")]
    public void Command_RejectsAnythingElse(params string[] arguments) => Assert.Null(DefenderCommand.Parse(arguments));

    [Fact]
    public void Exclusion_SurvivesTheTrip()
    {
        // Un valor raro tiene que volver exacto, o no se podría quitar.
        Exclusion item = new(ExclusionKind.Process, "a\tb\n\u202Eñ.exe");
        Assert.Equal(item, Exclusion.Parse(item.ToString()));
        Assert.DoesNotContain('\n', item.ToString());
        Assert.DoesNotContain('\n', DefenderReport.ToRow(item, _ => true).Value);
        Assert.All(["", ".", "0", "0\t", "9\tYQA=", "0\tYQ==", "0\t***", "0\tYQA=\tx"], line => Assert.Null(Exclusion.Parse(line)));
    }

    [Theory]
    [InlineData(ExclusionKind.Path, Game, "", false)]
    [InlineData(ExclusionKind.Path, @"C:\Juegos\Viejo", "No se encuentra", false)]
    [InlineData(ExclusionKind.Path, @"C:\", "muy amplia", true)]
    [InlineData(ExclusionKind.Path, @"C:\Users\ana\Downloads\", "muy amplia", true)]
    [InlineData(ExclusionKind.Path, @"C:\Juegos\*", "comodines", true)]
    [InlineData(ExclusionKind.Path, @"%APPDATA%\x", "comodines", true)]
    [InlineData(ExclusionKind.Path, @"\\nas\juegos", "otro equipo", false)]
    [InlineData(ExclusionKind.Extension, ".exe", "cualquier carpeta", true)]
    [InlineData(ExclusionKind.Process, "a.exe", "abre ese programa", false)]
    [InlineData(ExclusionKind.Address, "192.0.2.1", "dirección", false)]
    public void Row_SaysWhatIsWorthKnowing(ExclusionKind kind, string value, string note, bool isWarning)
    {
        var row = DefenderReport.ToRow(new(kind, value), path =>
        {
            // Preguntar por otro equipo sería conectarse a él.
            Assert.DoesNotContain(@"\\", path);
            return path == Game;
        });
        Assert.Contains(note, row.Note);
        Assert.Equal((isWarning, note.Length == 0), (row.IsWarning, row.Note.Length == 0));
    }

    [Theory]
    [InlineData(true, "Normal", true, true, "vigila en tiempo real", true)]
    [InlineData(true, "Normal", true, false, "está apagada", true)]
    [InlineData(true, "Passive Mode", true, false, "no es el antivirus", false)]
    [InlineData(true, "SxS Passive Mode", true, false, "no es el antivirus", false)]
    [InlineData(true, "EDR Block Mode", true, false, "no es el antivirus", false)]
    [InlineData(true, "Not running", false, false, "no es el antivirus", false)]
    [InlineData(false, "", false, false, "no contesta", false)]
    public async Task Panel_OnlyWorksIfDefenderIsTheAntivirus(bool isFound, string mode, bool isOn, bool isRealTime, string text, bool works)
    {
        var helper = new FakeHelper();
        var panel = new DefenderPanel(new FakeReader(new(DateTime.Now, isFound, mode, isOn, isRealTime)), helper, _ => null, _ => true);
        Assert.False(panel.ListCommand.CanExecute(null));
        await panel.OpenAsync();
        Assert.Contains(text, panel.State);
        Assert.Equal(works, panel.ListCommand.CanExecute(null));
        await panel.ListAsync();
        Assert.Equal(works ? 1 : 0, helper.Received.Count);
    }

    [Fact]
    public async Task Panel_AddsAndRemoves()
    {
        var helper = new FakeHelper { Items = { new(ExclusionKind.Path, @"C:\Editor"), new(ExclusionKind.Extension, ".abc") } };
        var panel = await OpenAsync(helper);
        Assert.Contains("Pulsa Ver excepciones", panel.Empty);
        await panel.ListAsync();
        Assert.Equal([".abc", @"C:\Editor"], panel.Rows.Select(row => row.Value));
        Assert.Equal(("", ""), (panel.Message, panel.Empty));

        panel.PathText = $"\"{Game}\\\"";
        await panel.AddAsync();
        Assert.Contains("añadida", panel.Message);
        Assert.Equal("", panel.PathText);
        Assert.Contains(panel.Rows, row => row.Value == Game);

        // Si contesta que no, ni siquiera se pide el permiso.
        panel.SelectedRow = panel.Rows.First(row => row.Value == ".abc");
        var asked = helper.Received.Count;
        await panel.RemoveAsync();
        Assert.Equal(asked, helper.Received.Count);

        panel.Confirm = (_, text) => text.Contains(".abc", StringComparison.Ordinal);
        await panel.RemoveAsync();
        Assert.Contains("quitada", panel.Message);
        Assert.DoesNotContain(panel.Rows, row => row.Value == ".abc");
        Assert.False(panel.RemoveCommand.CanExecute(null));
        Assert.Contains(Game, panel.Text);
    }

    [Fact]
    public async Task Panel_SaysThatThereAreNone()
    {
        var panel = await OpenAsync(new FakeHelper());
        await panel.ListAsync();
        Assert.Contains("No hay ninguna", panel.Empty);
    }

    [Fact]
    public async Task Panel_KeepsTheListIfSomethingFails()
    {
        var helper = new FakeHelper { Items = { new(ExclusionKind.Path, @"C:\Editor") } };
        var panel = await OpenAsync(helper);
        await panel.ListAsync();
        foreach (var (code, text) in new (int?, string)[]
        {
            (null, "Sin el permiso"), (DefenderResult.Declined, "No se ha cambiado nada"), (DefenderResult.Hidden, "ha ocultado"),
            (DefenderResult.NotApplied, "no ha aplicado"), (-2147023174, "código -2147023174"),
        })
        {
            helper.Code = code;
            panel.PathText = Game;
            await panel.AddAsync();
            Assert.Contains(text, panel.Message);
            Assert.Equal(Game, panel.PathText);
            Assert.Single(panel.Rows);
            Assert.False(panel.IsBusy);
        }

        // Acaba bien, pero la lista ha llegado cortada: no se da por buena.
        helper.Code = DefenderResult.Done;
        helper.IsCut = true;
        await panel.ListAsync();
        Assert.Contains("no ha contestado", panel.Message);
        Assert.Single(panel.Rows);
    }

    [Fact]
    public async Task Panel_DoesNotAskForWhatItCannotDo()
    {
        var helper = new FakeHelper();
        var panel = await OpenAsync(helper);
        await panel.AddAsync();
        Assert.Contains("Elige", panel.Message);
        panel = new DefenderPanel(new FakeReader(Good), helper, _ => "esa no", _ => true) { PathText = @"C:\" };
        await panel.OpenAsync();
        await panel.AddAsync();
        Assert.Equal("esa no", panel.Message);
        Assert.Empty(helper.Received);
    }

    [Fact]
    public void Store_DoesNothingWithoutPermission() =>
        Assert.Equal(Environment.IsPrivilegedProcess ? DefenderResult.BadArguments : DefenderResult.NotElevated, DefenderStore.Run([DefenderCommand.Switch]));

    [Fact]
    [Trait("Category", "Integration")]
    public void Store_ReadsTheStatusWithoutPermission()
    {
        // Puede haber otro antivirus: solo se comprueba que contesta algo que se puede explicar.
        var status = new DefenderStore().Read();
        Assert.NotEmpty(DefenderReport.DescribeState(status));
        Assert.True(status.IsFound || !status.IsMain);
    }

    /// <summary>Todas las preguntas de la pestaña.</summary>
    internal static async Task AskEverythingAsync(Func<string, string, bool> answer)
    {
        var panel = await OpenAsync(new FakeHelper { Items = { new(ExclusionKind.Extension, ".abc") } });
        panel.Confirm = answer;
        await panel.ListAsync();
        panel.SelectedRow = panel.Rows[0];
        await panel.RemoveAsync();
    }

    private static DefenderStatus Good => new(DateTime.Now, true, "Normal", true, true);

    private static async Task<DefenderPanel> OpenAsync(FakeHelper helper)
    {
        var panel = new DefenderPanel(new FakeReader(Good), helper, _ => null, _ => true);
        await panel.OpenAsync();
        return panel;
    }

    private sealed class FakeReader(DefenderStatus status) : IDefenderReader
    {
        public DefenderStatus Read() => status;
    }

    /// <summary>Hace de copia elevada, con una lista inventada.</summary>
    private sealed class FakeHelper : IAdminTask
    {
        public List<Exclusion> Items { get; } = [];

        public List<DefenderCommand> Received { get; } = [];

        public int? Code { get; set; } = DefenderResult.Done;

        public bool IsCut { get; set; }

        public async Task<int?> RunAsync(IReadOnlyList<string> arguments)
        {
            await Task.Yield();
            var command = DefenderCommand.Parse(arguments)!;
            Received.Add(command);
            if (Code != DefenderResult.Done)
            {
                return Code;
            }

            _ = command.Action switch
            {
                DefenderAction.Add => Items.Remove(command.Item!) | AddItem(command.Item!),
                DefenderAction.Remove => Items.Remove(command.Item!),
                _ => true,
            };
            using var pipe = new NamedPipeClientStream(".", command.PipeName, PipeDirection.Out);
            await pipe.ConnectAsync(5000);
            using var writer = new StreamWriter(pipe);
            foreach (var item in Items)
            {
                await writer.WriteLineAsync(item.ToString());
            }

            if (!IsCut)
            {
                await writer.WriteLineAsync(DefenderCommand.End);
            }

            return Code;
        }

        private bool AddItem(Exclusion item)
        {
            Items.Add(item);
            return true;
        }
    }
}
