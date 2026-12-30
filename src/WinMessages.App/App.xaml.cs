using System.Globalization;
using System.Windows;
using WinMessages.Core;

namespace WinMessages.App;

public partial class App : Application
{
    private IReadOnlyList<Func<string>> problems = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Antes que nada: los textos se escriben al crear cada cosa.
        problems = Languages.Load();
        var asked = e.Args.LastOrDefault(text => text.StartsWith(MainViewModel.LanguageArgument, StringComparison.Ordinal));
        Use((asked is null ? null : Languages.Find(asked[MainViewModel.LanguageArgument.Length..])) ?? Languages.Choose(CultureInfo.CurrentUICulture));
        var model = CreateModel();
        model.RestoreFilters(e.Args);
        new MainWindow(model).Show();
    }

    /// <summary>Abre otra ventana igual en ese idioma y cierra la anterior.</summary>
    public void Reopen(MainWindow previous, MainViewModel model, Language language)
    {
        Use(language);
        var next = CreateModel();
        next.Continue(model);
        var window = new MainWindow(next) { WindowStartupLocation = WindowStartupLocation.Manual };
        window.TakePlaceOf(previous);
        window.Show();
        previous.Close();
    }

    private MainViewModel CreateModel()
    {
        var source = new LocalSource();
        var service = new ServiceClient();
        return new(source, source, new Elevation(), new Browser(), new ForumClient(service), releases: service) { StartNotices = [.. problems, .. FindMismatch(Environment.Is64BitProcess, Environment.Is64BitOperatingSystem)] };
    }

    /// <summary>Aviso para quien usa la versión de 32 bits en un Windows de 64. Funciona, pero la otra hace más.</summary>
    public static IReadOnlyList<Func<string>> FindMismatch(bool isProgram64, bool isWindows64) => isProgram64 || !isWindows64 ? []
        : [() => Tr("Esta es la versión de 32 bits y tu Windows es de 64 bits. Funciona, pero te conviene la de 64: puede usar más memoria y decir quién ocupa la caché.")];

    // CurrentCulture no se toca: de ella depende el idioma de los mensajes de los eventos.
    private static void Use(Language language)
    {
        Languages.Use(language);
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = language.Culture;
    }
}
