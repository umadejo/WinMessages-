using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ThemeTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Palettes_HaveSameColorsAndNamedStyles()
    {
        Assert.NotEmpty(Colors("Light"));
        Assert.Equal(Colors("Light").Keys.Order(), Colors("Dark").Keys.Order());
        Assert.Equal(Styles("Light"), Styles("Dark"));

        static IEnumerable<string> Styles(string theme) =>
            Palette(theme).Elements().Where(item => item.Name.LocalName == "Style").Select(item => (string?)item.Attribute(X + "Key")).OfType<string>().Order();
    }

    [Fact]
    public void Window_TakesItsColorsFromThePalettes()
    {
        var text = File.ReadAllText(Path.Combine(AppFolder, "MainWindow.xaml"));
        Assert.DoesNotMatch("\"(#[0-9A-Fa-f]{3,8}|White|Black)\"", text);

        var colors = Colors("Light").Keys.Concat(["DetailText", "ColumnHeader"]).ToHashSet();
        Assert.All(Regex.Matches(text, @"\{DynamicResource (\w+)\}"), match => Assert.Contains(match.Groups[1].Value, colors));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Palettes_AreReadable(string theme)
    {
        var colors = Colors(theme);
        (string Text, string Back)[] pairs =
        [
            ("WindowText", "WindowBack"),
            ("SecondaryText", "WindowBack"),
            ("SecondaryText", "ListBack"),
            ("NoticeText", "NoticeBack"),
            .. from text in colors.Keys.Where(key => key.StartsWith("Severity", StringComparison.Ordinal)).Append("ListText")
               from back in new[] { "ListBack", "ChildRow", "SelectedRow" }
               select (text, back),
        ];

        // 4,5 es el mínimo de WCAG para texto normal.
        Assert.All(pairs, pair => Assert.True(
            Contrast(colors[pair.Text], colors[pair.Back]) >= 4.5, $"{theme}: {pair.Text} sobre {pair.Back}"));
    }

    /// <summary>La barra cambia las filas de encima y de debajo. Si una es del alto de su contenido, deja un hueco y la lista no crece: pasó en Registros.</summary>
    [Fact]
    public void Splitters_ResizeTheirNeighbours()
    {
        var splitters = XDocument.Load(Path.Combine(AppFolder, "MainWindow.xaml")).Descendants().Where(e => e.Name.LocalName == "GridSplitter").ToList();

        Assert.NotEmpty(splitters);
        Assert.All(splitters, splitter =>
        {
            var rows = splitter.Parent!.Elements().First(e => e.Name.LocalName == "Grid.RowDefinitions").Elements().Select(e => (string)e.Attribute("Height")!).ToList();
            var row = (int)splitter.Attribute("Grid.Row")!;
            Assert.Equal("Auto", rows[row]);
            Assert.EndsWith("*", rows[row - 1]);
            Assert.EndsWith("*", rows[row + 1]);
        });
    }

    /// <summary>Si WPF enseña la cabecera oculta de una fila, la fila se desplaza 10 puntos: pasó en el equipo de otra persona.</summary>
    [Fact]
    public void Lists_HaveNoRoomForRowHeaders()
    {
        var lists = XDocument.Load(Path.Combine(AppFolder, "MainWindow.xaml")).Descendants().Where(e => e.Name.LocalName == "DataGrid").ToList();

        Assert.NotEmpty(lists);
        Assert.All(lists, list => Assert.Equal("0", list.Attribute("RowHeaderWidth")?.Value));
    }

    /// <summary>Un texto puesto en otra pestaña no da ningún error: solo se queda vacío.</summary>
    [Fact]
    public void FileMessage_IsInTheDiskTab()
    {
        var message = XDocument.Load(Path.Combine(AppFolder, "MainWindow.xaml")).Descendants().Single(e => e.Attribute("Text")?.Value == "{Binding Files.Message}");
        Assert.Contains(message.Parent!.Descendants(), e => e.Attribute("ItemsSource")?.Value == "{Binding Files.Items}");
    }

    [Fact]
    public void Window_ChangesThemeKeepingSelectionAndOrder() => RunInWindowThread(() =>
    {
        var source = new EmptySource();
        var model = new MainViewModel(source, source, new NoElevation(), new NoBrowser());
        model.RestoreFilters(["theme=Dark"]);
        var window = new MainWindow(model);
        var grid = (DataGrid)window.FindName("EventGrid");
        model.Events.Replace([Row(1), Row(2)]);
        model.SelectedRow = model.Events[1];
        grid.Items.SortDescriptions.Add(new SortDescription("Provider", ListSortDirection.Ascending));
        Assert.Equal(ThemeMode.Dark, window.ThemeMode);
        Settle();
        Assert.Same(model.Events[1], grid.SelectedItem);
        var dark = window.Background.ToString();

        foreach (var choice in new[] { ThemeChoice.Light, ThemeChoice.Dark, ThemeChoice.Light })
        {
            model.Theme = model.Themes.Single(theme => theme.Choice == choice);
            Settle();

            Assert.Equal(choice == ThemeChoice.Dark, window.ThemeMode == ThemeMode.Dark);
            Assert.Equal(choice == ThemeChoice.Dark, window.Background.ToString() == dark);
            Assert.Same(model.Events[1], grid.SelectedItem);
            Assert.Same(model.Events[1], model.SelectedRow);
            Assert.Single(grid.Items.SortDescriptions);
        }

        Assert.Equal(0, source.Reads);
        window.Close();
    });

    [Fact]
    public void Recordings_KeepWhatIsShownWhenChangingTabs() => RunInWindowThread(() =>
    {
        var source = new EmptySource();
        var model = new MainViewModel(source, source, new NoElevation(), new NoBrowser());
        var window = new MainWindow(model);
        var tabs = (TabControl)window.FindName("JournalTabs");
        var view = (DockPanel)window.FindName("JournalView");
        Assert.Equal(JournalPanel.SetupTab + 1, tabs.Items.Count);
        Assert.Equal(
            Enum.GetValues<JournalChartKind>().Select(JournalReport.NameOf),
            tabs.Items.Cast<TabItem>().Skip(1).SkipLast(1).Select(item => (string)item.Header));
        var history = (TabItem)window.FindName("DiskHistoryTab");

        // Al pasar por el registro y volver, las gráficas siguen siendo las mismas.
        foreach (var index in new[] { 2, 7, JournalPanel.DiskTab, JournalPanel.SetupTab, JournalPanel.DiskTab, 3, 0 })
        {
            model.Journal.Tab = index;
            Settle();
            Assert.Equal(index, tabs.SelectedIndex);
            Assert.NotNull(((TabItem)tabs.SelectedItem).Content);
            Assert.Equal(index != JournalPanel.SetupTab, ReferenceEquals((index == JournalPanel.DiskTab ? history : (TabItem)tabs.SelectedItem).Content, view));
            Assert.Same(model.Journal, view.DataContext);
        }

        var row = (RowDefinition)window.FindName("JournalProgramsRow");
        model.Journal.ShowsPrograms = false;
        Assert.True(row.Height.IsAuto && row.MinHeight == 0);
        model.Journal.ShowsPrograms = true;
        Assert.True(row.Height.IsStar && row.MinHeight > 0);
        window.Close();
    });

    // Deja que WPF atienda lo pendiente, como los enlaces de datos.
    internal static void Settle() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
        () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    private static EventRow Row(int id) => new(new EventEntry(new DateTime(2026, 12, 27), "System", id, "EQUIPO", "Prueba", id, 4, "texto"));

    private static string AppFolder
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "WinMessages.slnx")))
            {
                folder = folder.Parent!;
            }

            return Path.Combine(folder.FullName, "src", "WinMessages.App");
        }
    }

    private static XElement Palette(string theme) => XDocument.Load(Path.Combine(AppFolder, "Themes", $"{theme}.xaml")).Root!;

    private static Dictionary<string, System.Windows.Media.Color> Colors(string theme) => Palette(theme).Elements()
        .Where(item => item.Name.LocalName == "SolidColorBrush")
        .ToDictionary(
            item => (string)item.Attribute(X + "Key")!,
            item => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString((string)item.Attribute("Color")!));

    private static double Contrast(System.Windows.Media.Color left, System.Windows.Media.Color right)
    {
        double[] light = [Luminance(left), Luminance(right)];
        return (light.Max() + 0.05) / (light.Min() + 0.05);

        static double Luminance(System.Windows.Media.Color color) =>
            (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

        static double Linear(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }

    // WPF solo funciona en un hilo STA. La ventana no llega a mostrarse.
    internal static void RunInWindowThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    private sealed class EmptySource : IEventSource, IEventXmlSource
    {
        public int Reads { get; private set; }

        public IEnumerable<EventEntry> Read(string channel, EventFilter filter)
        {
            Reads++;
            return [];
        }

        public string? ReadXml(EventEntry entry) => null;
    }

    private sealed class NoElevation : IElevation
    {
        public bool IsElevated => false;

        public bool Restart(IEnumerable<string> arguments) => false;
    }

    private sealed class NoBrowser : IBrowser
    {
        public void ShowInExplorer(string path) => throw new NotSupportedException();
        

        public void OpenFolder(string path) => throw new NotSupportedException();

        public void OpenUpdates()
        {
        }

        public void Open(Uri address) => throw new InvalidOperationException();
    }
}
