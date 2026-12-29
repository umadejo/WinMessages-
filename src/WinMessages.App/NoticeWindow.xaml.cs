using System.Windows;
using System.Windows.Threading;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>El aviso de tiempo de uso. Sale en una esquina, no quita el teclado al programa que está delante y se va solo.</summary>
public partial class NoticeWindow : Window
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);
    private const double Gap = 16;

    public NoticeWindow(string path, TimeSpan used, Action mute)
    {
        InitializeComponent();
        var theme = new Theme(this, () => ThemeChoice.System, _ => { });
        (Heading.Text, Body.Text) = QuotaReport.Notice(path, used);
        MuteButton.Click += (_, _) =>
        {
            mute();
            Close();
        };
        OkButton.Click += (_, _) => Close();
        SizeChanged += (_, _) => (Left, Top) = (SystemParameters.WorkArea.Right - ActualWidth - Gap, SystemParameters.WorkArea.Bottom - ActualHeight - Gap);

        // Con el ratón encima espera: se está leyendo.
        var timer = new DispatcherTimer { Interval = Duration };
        timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => timer.Stop();
        MouseLeave += (_, _) => timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            theme.Dispose();
        };
        timer.Start();
    }
}

/// <summary>Enseña los avisos de uno en uno. La copia en segundo plano no tiene ventanas: cada aviso lleva allí su propio hilo, que acaba con él.</summary>
public sealed class UsageNotifier : IUsageNotifier
{
    private NoticeWindow? open;

    public void Show(string path, TimeSpan used, Action mute)
    {
        Close();
        if (Application.Current is not null)
        {
            Open(path, used, mute).Show();
            return;
        }

        var thread = new Thread(() =>
        {
            try
            {
                var window = Open(path, used, mute);
                window.Closed += (_, _) => window.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                window.Show();
                Dispatcher.Run();
            }
            catch (Exception)
            {
                // Sin aviso, pero las cuotas siguen puestas.
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref open, null) is { } window && !window.Dispatcher.HasShutdownStarted)
        {
            window.Dispatcher.BeginInvoke(window.Close);
        }
    }

    private NoticeWindow Open(string path, TimeSpan used, Action mute)
    {
        var window = new NoticeWindow(path, used, mute);
        window.Closed += (_, _) => Interlocked.CompareExchange(ref open, null, window);
        open = window;
        return window;
    }
}
