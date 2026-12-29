using System.Windows;
using Microsoft.Win32;

namespace WinMessages.App;

/// <summary>Aplica a una ventana los colores claros u oscuros. La lógica de cuál se ha elegido está en <see cref="MainViewModel"/>.</summary>
public sealed class Theme : IDisposable
{
    private readonly Window window;
    private readonly Func<ThemeChoice> choice;
    private readonly Action<bool> changed;
    private ResourceDictionary? colors;

    /// <param name="changed">Recibe <c>true</c> si los colores nuevos son los oscuros.</param>
    public Theme(Window window, Func<ThemeChoice> choice, Action<bool> changed)
    {
        this.window = window;
        this.choice = choice;
        this.changed = changed;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Apply();
    }

    public bool IsDark { get; private set; }

    public void Apply()
    {
        // En contraste alto manda Windows: sus colores no se sustituyen por los oscuros de aquí.
        var dark = !SystemParameters.HighContrast
            && (choice() == ThemeChoice.Dark || (choice() == ThemeChoice.System && IsWindowsDark()));
        if (colors is not null && dark == IsDark)
        {
            return;
        }

        IsDark = dark;
        var next = Load(dark);
        var dictionaries = window.Resources.MergedDictionaries;

        // El nuevo antes de quitar el anterior, para que ningún color falte ni un momento.
        dictionaries.Add(next);
        if (colors is not null)
        {
            dictionaries.Remove(colors);
        }

        colors = next;

        // Oscurece también la barra de título. En claro, la ventana conserva el aspecto de siempre.
        window.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.None;
        changed(dark);
    }

    public static ResourceDictionary Load(bool dark) => new()
    {
        Source = new Uri($"pack://application:,,,/WinMessages.App;component/Themes/{(dark ? "Dark" : "Light")}.xaml"),
    };

    // Es un aviso estático: sin esto, la ventana cerrada seguiría en memoria.
    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => window.Dispatcher.BeginInvoke(Apply);

    // WPF no publica el tema de Windows, pero carga unos colores u otros en una ventana que lo siga. Esta no llega a mostrarse.
    private static bool IsWindowsDark()
    {
        var probe = new Window { ThemeMode = ThemeMode.System };
        try
        {
            return probe.Resources.MergedDictionaries
                .SelectMany(theme => theme.MergedDictionaries)
                .Any(theme => theme.Source?.OriginalString.EndsWith("/Dark.xaml", StringComparison.OrdinalIgnoreCase) == true);
        }
        finally
        {
            probe.Close();
        }
    }
}
