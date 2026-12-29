using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace WinMessages.App;

/// <summary>Comprueba el programa, un ZIP o una carpeta. La lógica está en <see cref="IntegrityPanel"/>.</summary>
public sealed class IntegrityWindow : Window
{
    private readonly IntegrityPanel panel;
    private readonly TextBlock verdict = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Border notice = new() { Padding = new(12, 9, 12, 9), CornerRadius = new(4), BorderThickness = new(1) };
    private readonly TextBox detail = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), Padding = new(8),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 10, 0, 10),
    };

    private readonly List<Button> actions = [];

    /// <param name="copy">Lleva un texto al portapapeles.</param>
    public IntegrityWindow(IntegrityPanel panel, Func<ThemeChoice> choice, Action<string> copy)
    {
        this.panel = panel;
        Title = Tr("Comprobar WinMessages");
        (Width, Height, MinWidth, MinHeight) = (800, 520, 520, 360);
        (FontFamily, FontSize, UseLayoutRounding, ShowInTaskbar) = (new FontFamily("Segoe UI"), 13, true, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBack");
        SetResourceReference(ForegroundProperty, "WindowText");
        detail.SetResourceReference(StyleProperty, "DetailText");
        AutomationProperties.SetName(detail, Tr("Resultado de la comprobación"));
        AutomationProperties.SetLiveSetting(verdict, AutomationLiveSetting.Polite);

        var buttons = new WrapPanel();
        Add(Tr("Comprobar _este programa"), () => _ = panel.CheckAsync());
        Add(Tr("Comprobar un _ZIP…"), ChooseZip);
        Add(Tr("Comprobar una _carpeta…"), ChooseFolder);
        Add(Tr("C_opiar"), () => copy($"{verdict.Text}{Environment.NewLine}{Environment.NewLine}{detail.Text}"));
        var close = new Button { Content = Tr("Ce_rrar"), IsCancel = true };
        buttons.Children.Add(close);

        notice.Child = verdict;
        var layout = new DockPanel { Margin = new(14) };
        DockPanel.SetDock(notice, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(notice);
        layout.Children.Add(buttons);
        layout.Children.Add(detail);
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

        void Add(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            actions.Add(button);
            buttons.Children.Add(button);
        }
    }

    private void ShowResult()
    {
        (verdict.Text, detail.Text) = (panel.Title, panel.Text);
        notice.SetResourceReference(Border.BackgroundProperty, panel.IsWarning ? "NoticeBack" : "ListBack");
        notice.SetResourceReference(Border.BorderBrushProperty, panel.IsWarning ? "NoticeBorder" : "ListBorder");
        verdict.SetResourceReference(TextBlock.ForegroundProperty, panel.IsWarning ? "NoticeText" : "ListText");
        actions.ForEach(button => button.IsEnabled = !panel.IsBusy);
        Cursor = panel.IsBusy ? Cursors.AppStarting : null;
    }

    private void ChooseZip()
    {
        var dialog = new OpenFileDialog { Title = Tr("Elegir el ZIP de WinMessages"), Filter = Core.Languages.Official(() => Tr("Archivos ZIP (*.zip)|*.zip")), CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            _ = panel.CheckAsync(dialog.FileName);
        }
    }

    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = Tr("Elegir la carpeta donde está la otra copia") };
        if (dialog.ShowDialog(this) == true)
        {
            _ = panel.CheckAsync(dialog.FolderName);
        }
    }
}
