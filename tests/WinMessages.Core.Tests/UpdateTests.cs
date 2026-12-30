using WinMessages.App;

namespace WinMessages.Core.Tests;

public class UpdateTests
{
    private const string Security = "0FA1201D-4330-4FA8-8AE9-B877473B6441";
    private const string Definitions = "E0789628-CE08-4437-BE74-2495B842F43B";
    private const string Store = "855E8A7C-ECB4-4CA3-B045-1DFA50104289";
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0);

    [Fact]
    public void Pending_SaysHowStableEachOneIs()
    {
        var report = UpdateReport.Create(Take(
        [
            Update("Prueba") with { IsBeta = true, IsOptional = true, Categories = [Security] },
            Update("Vista previa") with { IsOptional = true, Categories = [Security] },
            Update("Mensual") with { Categories = [Security], Severity = "Critical" },
            Update("Antivirus") with { Categories = [Definitions] },
            Update("Corriente"),
        ]));
        Assert.Equal(
            [("Mensual", UpdateKind.Security, "Versión final"), ("Corriente", UpdateKind.Final, "Versión final"), ("Antivirus", UpdateKind.Antivirus, "Versión final"),
                ("Vista previa", UpdateKind.Optional, "Mejor esperar"), ("Prueba", UpdateKind.Beta, "No: es de prueba")],
            report.Pending.Select(row => (row.Title, row.Kind, row.Stability)));
        Assert.Equal([false, false, false, true, true], report.Pending.Select(row => row.IsUnstable));
        Assert.Equal(["Se instala sola", "Se instala sola", "Se instala sola", "No: es opcional", "No: es opcional"], report.Pending.Select(row => row.NeedText));
        Assert.Contains("Obligatorias: 0. Se instalan solas: 3. Opcionales: 2.", report.Summary);
        Assert.Contains("crítica", report.Pending[0].Detail);
        Assert.Contains("5 actualizaciones pendientes: 3 son versiones finales (1 de seguridad) y 2 son opcionales o de prueba", report.Summary);
        Assert.True(report.IsWarning);
    }

    [Fact]
    public void Need_SaysWhichOnesAreMandatory()
    {
        var report = UpdateReport.Create(Take(
            [Update("Agente") with { IsMandatory = true, IsOptional = true }],
            [
                new(Now, "Conocida (KB5000003)", 2, 0, "") { Need = UpdateNeed.Mandatory },
                new(Now.AddDays(-1), "Antigua (KB5000001)", 2, 0, ""),
                new(Now.AddDays(-2), "Definiciones - KB2267602 (Versión 1.1)", 2, 0, ""),
            ]));
        Assert.Equal(("Sí", UpdateNeed.Mandatory), (report.Pending[0].NeedText, report.Pending[0].Need));
        Assert.Contains("Microsoft la marca así", report.Pending[0].Detail);
        Assert.Equal(["Sí", "No consta", "Se instala sola"], report.History.Select(row => row.NeedText));
        Assert.Contains("¿Es obligatoria?", report.ToText(report.History));
    }

    [Fact]
    public void Summary_NeverPromisesMoreThanWindowsKnows()
    {
        var clean = UpdateReport.Create(Take([]));
        Assert.StartsWith("No hay actualizaciones pendientes. Es lo que Windows encontró en su última búsqueda, del 2026-12-28 09:00", clean.Summary);
        Assert.False(clean.IsWarning);

        var old = UpdateReport.Create(Take([]) with { LastSearch = Now.AddDays(-20) });
        Assert.Contains("Han pasado 20 días", old.Summary);
        Assert.True(old.IsWarning);

        Assert.Contains("No se sabe cuándo buscó", UpdateReport.Create(Take([]) with { LastSearch = null, NeedsRestart = null }).Summary);
        var restart = UpdateReport.Create(Take([]) with { NeedsRestart = true });
        Assert.StartsWith("Falta reiniciar", restart.Summary);
        Assert.True(restart.IsWarning);
        Assert.StartsWith("Hay 1 actualización pendiente: 1 es opcional", UpdateReport.Create(Take([Update("a") with { IsOptional = true }])).Summary);
    }

    [Fact]
    public void Page_IsAlwaysFromMicrosoftAndOnlyCarriesTheNumber()
    {
        Assert.Equal("https://support.microsoft.com/es-es/help/5044284", UpdateReport.PageOf("5044284")!.AbsoluteUri);
        foreach (var article in (string[])["", "123", "50442840000", "../../x", "50442é4", "5044284/"])
        {
            Assert.Null(UpdateReport.PageOf(article));
        }

        Assert.Equal("5044284", UpdateReport.Create(Take([Update("a") with { Articles = ["http://malo", "5044284"] }])).Pending[0].Article);
    }

    [Fact]
    public void History_ForgivesWhatWasInstalledLater()
    {
        var report = UpdateReport.Create(Take([], [
            new(Now.AddDays(-3), "Acumulativa (KB5000001)", 4, unchecked((int)0x80240034), ""),
            new(Now.AddDays(-2), "Acumulativa (KB5000001)", 2, 0, ""),
            new(Now.AddDays(-1), "Otra (KB5000002)", 4, unchecked((int)0x8ABCDEF0), ""),
            new(Now.AddDays(-4), "Otra (KB5000002)", 2, 0, "", IsRemoval: true),
        ]));
        Assert.Equal(["Falló", "Instalada", "Falló, pero se instaló después", "Desinstalada"], report.History.Select(row => row.State));
        Assert.Equal([true, false, false, false], report.History.Select(row => row.IsProblem));
        Assert.Contains("0x8ABCDEF0, sin explicación", report.History[0].Detail);
        Assert.Contains("0x80240034: No se pudo descargar", report.History[2].Detail);
    }

    [Fact]
    public void History_SaysWhenARemovalFails()
    {
        var row = Assert.Single(UpdateReport.Create(Take([], [new(Now, "Otra (KB5000002)", 4, 5, "", IsRemoval: true)])).History);
        Assert.Equal(("No se pudo desinstalar", true), (row.State, row.IsProblem));
        Assert.DoesNotContain("pendiente", row.Detail);
    }

    [Fact]
    public void History_TellsDefinitionsApart()
    {
        // Todas llevan el mismo artículo: que una se instale no arregla el fallo de otra.
        var report = UpdateReport.Create(Take([], [
            new(Now.AddDays(-2), "Definiciones - KB2267602 (Versión 1.1)", 4, 1, ""),
            new(Now.AddDays(-1), "Definiciones - KB2267602 (Versión 1.2)", 2, 0, ""),
            new(Now.AddDays(-1), "9NABCDEFGHIJ-Ejemplo", 2, 0, Store),
        ]));
        Assert.All(report.History, row => Assert.True(row.IsRoutine));
        Assert.Equal(1, report.History.Count(row => row.IsProblem));
    }

    [Fact]
    public void Texts_AreCleanBecauseTheyAreNotOurs()
    {
        var row = UpdateReport.Create(Take([Update("a\u001b[31m\nb") with { Description = "c\u0007\r\nd", Severity = "x\u001by" }])).Pending[0];
        Assert.DoesNotMatch(@"[\u001b\u0007]", row.Title + row.Detail);
        Assert.DoesNotContain('\n', row.Title);
    }

    [Fact]
    public async Task Panel_HidesRoutineButNotItsFailures()
    {
        var panel = new UpdatePanel(new FakeReader(Take([Update("Mensual") with { Articles = ["5000001"] }], [
            new(Now, "Definiciones - KB2267602 (Versión 1)", 2, 0, ""), new(Now, "9N-Ejemplo", 4, 1, Store), new(Now, "Normal (KB5000003)", 2, 0, "")])), new FakeBrowser(), isElevated: false);
        await panel.OpenAsync();
        Assert.Equal(["9N-Ejemplo", "Normal (KB5000003)"], panel.Installed.Select(row => row.Title).Order());
        panel.ShowsRoutine = true;
        Assert.Equal(3, panel.Installed.Count);
        Assert.Contains("¿Es estable?", panel.Text);
    }

    [Fact]
    public async Task Panel_KeepsOneSelectionAndOpensItsPage()
    {
        var browser = new FakeBrowser();
        var panel = new UpdatePanel(new FakeReader(Take([Update("Mensual") with { Articles = ["5000001"] }], [new(Now, "Sin artículo", 2, 0, "")])), browser, isElevated: false);
        await panel.OpenAsync();
        Assert.False(panel.OpenPageCommand.CanExecute(null));

        panel.SelectedPending = panel.Pending[0];
        panel.SelectedInstalled = null;
        Assert.Equal("Abrir la página de KB5000001", panel.PageLabel);
        panel.OpenPageCommand.Execute(null);
        panel.OpenHealthCommand.Execute(null);
        panel.OpenUpdatesCommand.Execute(null);
        Assert.Equal(["https://support.microsoft.com/es-es/help/5000001", UpdateReport.HealthPage.AbsoluteUri, "updates"], browser.Opened);

        await panel.RefreshAsync();
        Assert.Equal("Mensual", panel.SelectedPending?.Title);

        panel.SelectedInstalled = panel.Installed[0];
        Assert.Null(panel.SelectedPending);
        Assert.False(panel.OpenPageCommand.CanExecute(null));
        Assert.Contains("No indica ningún artículo", panel.Detail);
    }

    [Fact]
    public async Task Panel_OpensNothingAsAdministrator()
    {
        var panel = new UpdatePanel(new FakeReader(Take([Update("a") with { Articles = ["5000001"] }])), new FakeBrowser(), isElevated: true);
        await panel.OpenAsync();
        panel.SelectedPending = panel.Pending[0];
        Assert.False(panel.OpenPageCommand.CanExecute(null) || panel.OpenHealthCommand.CanExecute(null) || panel.OpenUpdatesCommand.CanExecute(null));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_AnswersWithoutConnecting()
    {
        UpdateSnapshot snapshot;
        try
        {
            snapshot = new SystemUpdateReader().Read();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Windows Update desactivado.
            return;
        }

        Assert.All(snapshot.History, item => Assert.True(item.Title.Length > 0 && item.Time <= DateTime.Now.AddDays(1)));
        Assert.All(snapshot.Pending, item => Assert.True(item.Title.Length > 0));
        Assert.NotEmpty(UpdateReport.Create(snapshot).Summary);
    }

    private static PendingUpdate Update(string title) => new(title, "", [], [], "", false, false, false, 0);

    private static UpdateSnapshot Take(IReadOnlyList<PendingUpdate> pending, params IReadOnlyList<InstalledUpdate> history) =>
        new(Now, "Windows de ejemplo", pending, history, Now.AddHours(-3), false);

    private sealed class FakeReader(UpdateSnapshot snapshot) : ISystemUpdateReader
    {
        public UpdateSnapshot Read() => snapshot;
    }

    private sealed class FakeBrowser : IBrowser
    {
        public List<string> Opened { get; } = [];

        public void Open(Uri address) => Opened.Add(address.AbsoluteUri);

        public void OpenUpdates() => Opened.Add("updates");

        public void ShowInExplorer(string path) => throw new NotSupportedException();
        

        public void OpenFolder(string path) => throw new NotSupportedException();
    }
}
