using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WinMessages.App;

/// <summary>Dice si hay una versión nueva. La lógica está en <see cref="ReleasePanel"/>.</summary>
public sealed class ReleaseWindow : Window
{
    private readonly ReleasePanel panel;
    private readonly TextBlock verdict = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Border notice = new() { Padding = new(12, 9, 12, 9), CornerRadius = new(4), BorderThickness = new(1) };
    private readonly TextBlock detail = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new(2, 12, 2, 12) };
    private readonly Button open = new() { Content = Tr("_Abrir la página de descarga") };
    private readonly Button again = new() { Content = Tr("_Volver a consultar") };

    public ReleaseWindow(ReleasePanel panel, Func<ThemeChoice> choice)
    {
        this.panel = panel;
        Title = Tr("Buscar versión nueva");
        (Width, Height, MinWidth, MinHeight) = (620, 330, 460, 300);
        (FontFamily, FontSize, UseLayoutRounding, ShowInTaskbar) = (new FontFamily("Segoe UI"), 13, true, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBack");
        SetResourceReference(ForegroundProperty, "WindowText");
        AutomationProperties.SetLiveSetting(verdict, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);

        var close = new Button { Content = Tr("Ce_rrar"), IsCancel = true };
        open.Click += (_, _) => panel.OpenPage();
        again.Click += (_, _) => _ = panel.CheckAsync();
        var buttons = new WrapPanel { Children = { open, again, close } };
        var privacy = new TextBlock
        {
            Text = Tr("Pregunta a GitHub solo al pulsar el botón. No envía datos tuyos ni descarga nada; GitHub ve tu dirección de internet, como cualquier página que visitas."),
            TextWrapping = TextWrapping.Wrap, Margin = new(2, 0, 2, 10),
        };
        privacy.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryText");

        notice.Child = verdict;
        var layout = new DockPanel { Margin = new(14) };
        DockPanel.SetDock(notice, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(privacy, Dock.Bottom);
        layout.Children.Add(notice);
        layout.Children.Add(buttons);
        layout.Children.Add(privacy);
        layout.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;

        var theme = new Theme(this, choice, _ => { });
        panel.Changed += ShowResult;
        Loaded += (_, _) =>
        {
            close.Focus();
            _ = panel.CheckAsync();
        };
        Closed += (_, _) =>
        {
            panel.Changed -= ShowResult;
            panel.Cancel();
            theme.Dispose();
        };
    }

    private void ShowResult()
    {
        (verdict.Text, detail.Text) = (panel.Title, panel.Text);
        notice.SetResourceReference(Border.BackgroundProperty, panel.IsWarning ? "NoticeBack" : "ListBack");
        notice.SetResourceReference(Border.BorderBrushProperty, panel.IsWarning ? "NoticeBorder" : "ListBorder");
        verdict.SetResourceReference(TextBlock.ForegroundProperty, panel.IsWarning ? "NoticeText" : "ListText");
        open.Visibility = panel.OffersPage ? Visibility.Visible : Visibility.Collapsed;
        again.IsEnabled = !panel.IsBusy;
        Cursor = panel.IsBusy ? Cursors.AppStarting : null;
    }
}
