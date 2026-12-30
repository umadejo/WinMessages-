using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WinMessages.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel model;
    private readonly Theme theme;

    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        this.model = model;

        // El calendario y los números con formato siguen el idioma de la ventana.
        Language = XmlLanguage.GetLanguage(Core.Languages.Current.Culture.Name);

        // En pantallas pequeñas o con mucha escala, el tamaño por defecto no cabe.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        theme = new Theme(this, () => model.Theme.Choice, OnThemeApplied);
        DataContext = model;
        model.PropertyChanged += OnModelChanged;
        model.Power.PropertyChanged += (_, _) => ShowPlanColumns();
        model.Firewall.Confirm = model.Resources.Confirm = model.Temperatures.Confirm = model.Disk.Confirm = model.Journal.Setup.Confirm = model.Defender.Confirm = model.Power.Confirm = model.Adapters.Confirm = model.Quotas.Confirm = (title, text) =>
            MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        model.Resources.PropertyChanged += (_, _) => ShowPeriodColumns();
        model.CloseRequested += Close;
        model.LanguageRequested += language => Dispatcher.BeginInvoke(() => ChangeLanguage(language));
        StateChanged += (_, _) => model.IsMinimized = WindowState == WindowState.Minimized;
        model.Detail.PropertyChanged += OnDetailChanged;
        DiskView.FolderOpened += model.Disk.Open;
        JournalView.DataContext = model.Journal;
        JournalGraph.CoreSelected += core => model.Journal.Core = core;
        ShowJournalPrograms();
        ShowJournalColumns();

        // Con la ventana muy baja, la lista importa más que su explicación.
        JournalView.SizeChanged += (_, args) => JournalNote.Visibility = args.NewSize.Height < 430 ? Visibility.Collapsed : Visibility.Visible;
        model.Journal.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(JournalPanel.ShowsPrograms))
            {
                ShowJournalPrograms();
            }
            else if (args.PropertyName is nameof(JournalPanel.Columns))
            {
                ShowJournalColumns();
            }
        };
        JournalGraph.RangeSelected += model.Journal.Show;
        JournalGraph.ZoomRequested += (time, isCloser) => model.Journal.Zoom(time, isCloser ? 0.7 : 1 / 0.7);
        DiskActivityGrid.MouseEnter += (_, _) => model.DiskActivity.Items.HoldsOrder = true;
        DiskActivityGrid.MouseLeave += (_, _) => model.DiskActivity.Items.HoldsOrder = false;
        FileWriteGrid.MouseEnter += (_, _) => model.DiskActivity.Files.Items.HoldsOrder = true;
        FileWriteGrid.MouseLeave += (_, _) => model.DiskActivity.Files.Items.HoldsOrder = false;
        UsageGrid.MouseEnter += (_, _) => model.Usage.Items.HoldsOrder = true;
        UsageGrid.MouseLeave += (_, _) => model.Usage.Items.HoldsOrder = false;
        ShowPeriodColumns();
        ShowGroupColumns();
        Loaded += async (_, _) => await model.RefreshAsync();
        Closed += (_, _) =>
        {
            model.CancelCommand.Execute(null);
            model.Network.CancelCommand.Execute(null);
            model.Connections.CancelCommand.Execute(null);
            model.Lan.CancelCommand.Execute(null);
            model.Firewall.CancelCommand.Execute(null);
            model.Probe.CancelCommand.Execute(null);
            model.Usage.CancelCommand.Execute(null);
            model.Usage.Watch(false);
            model.Usage.Processes.StopCommand.Execute(null);
            model.Latency.Close();
            model.Devices.CancelCommand.Execute(null);
            model.Drivers.CancelCommand.Execute(null);
            model.Dumps.CancelCommand.Execute(null);
            model.Resources.CancelCommand.Execute(null);
            model.Temperatures.CancelCommand.Execute(null);
            model.Resources.Watch(false);
            model.Temperatures.Watch(false);
            model.Disk.CancelCommand.Execute(null);
            model.DiskActivity.Watch(false);
            model.DiskActivity.Files.StopCommand.Execute(null);
            model.Updates.CancelCommand.Execute(null);
            model.Processes.CancelCommand.Execute(null);
            model.Journal.CancelCommand.Execute(null);
            model.Journal.Setup.CancelCommand.Execute(null);
            model.Defender.CancelCommand.Execute(null);
            model.Power.CancelCommand.Execute(null);
            model.Adapters.CancelCommand.Execute(null);
            model.Quotas.Close();
            theme.Dispose();
        };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.IsGrouped))
        {
            ShowGroupColumns();
        }
        else if (args.PropertyName == nameof(MainViewModel.Theme))
        {
            theme.Apply();
        }
    }

    // Fuera del propio cambio de la lista: si dice que no, hay que volver a poner el idioma anterior.
    private void ChangeLanguage(Core.Language language)
    {
        if (model.IsChanging)
        {
            model.Report(Tr("Espera a que termine lo que se está haciendo y vuelve a elegir el idioma."));
        }
        else if (!model.HasMeasure || AskToLoseMeasure())
        {
            ((App)Application.Current).Reopen(this, model, language);
            return;
        }

        // SelectedItem ya vuelve a valer el anterior, porque el modelo no ha cambiado, pero la lista sigue enseñando el rechazado.
        LanguageBox.SetCurrentValue(Selector.SelectedIndexProperty, LanguageBox.Items.IndexOf(model.Language));
    }

    private bool AskToLoseMeasure()
    {
        var (title, text) = Core.Languages.Official(() => (Tr("Cambiar de idioma"),
            Tr("La ventana se vuelve a abrir y se pierde lo que se ha medido, porque no se guarda: Latencia, los procesos de la red en directo y los archivos en los que se escribe.\n\n¿Cambio el idioma?")));
        return MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    /// <summary>Se coloca donde estaba la ventana a la que sustituye y con su tamaño.</summary>
    public void TakePlaceOf(MainWindow previous)
    {
        var place = previous.RestoreBounds;
        (Left, Top, Width, Height) = (place.Left, place.Top, place.Width, place.Height);
        WindowState = previous.WindowState == WindowState.Minimized ? WindowState.Normal : previous.WindowState;
        Loaded += (_, _) => LanguageBox.Focus();
    }

    private void OnThemeApplied(bool isDark)
    {
        // La barra de desplazamiento cambia de ancho con el tema y la última columna no se reajusta sola.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Refit(MessageColumn);
            Refit(PortProgramColumn);
            Refit(ResourceProgramColumn);
            Refit(TemperatureNameColumn);
            Refit(DiskNameColumn);
            Refit(DiskActivityNameColumn);
            Refit(FileFolderColumn);
            Refit(JournalProgramColumn);
        });
    }

    // Al encoger la ventana, la columna del programa taparía las siguientes.
    private void OnPortsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Refit(PortProgramColumn));
        }
    }

    /// <summary>Vuelve a repartir el ancho sobrante, que WPF no siempre recalcula.</summary>
    private static void Refit(DataGridColumn column)
    {
        if (column.Width is { IsStar: true } width)
        {
            column.Width = new DataGridLength(column.MinWidth);
            column.Width = width;
        }
    }

    // La respuesta de un foro no cabe en el panel inicial. Se agranda una sola vez, para no pelearse con el usuario.
    private void OnDetailChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EventDetail.HasAnswer) && model.Detail.HasAnswer)
        {
            model.Detail.PropertyChanged -= OnDetailChanged;
            if (DetailRow.ActualHeight < ListRow.ActualHeight * 2)
            {
                ListRow.Height = new GridLength(1, GridUnitType.Star);
                DetailRow.Height = new GridLength(2, GridUnitType.Star);
            }
        }
    }

    // Las columnas no están en el árbol visual y no pueden enlazarse a la ventana.
    private void ShowGroupColumns()
    {
        var visibility = model.IsGrouped ? Visibility.Visible : Visibility.Collapsed;
        CountColumn.Visibility = visibility;
        FirstColumn.Visibility = visibility;
        TimeColumn.Header = model.IsGrouped ? Tr("Última") : Tr("Fecha");

        // Ordenar por columnas separaría los eventos de su grupo.
        EventGrid.CanUserSortColumns = !model.IsGrouped;
        if (model.IsGrouped)
        {
            var order = EventGrid.Items.SortDescriptions;
            while (order.Count > 0)
            {
                order.RemoveAt(order.Count - 1);
            }

            foreach (var column in EventGrid.Columns)
            {
                column.SortDirection = null;
            }
        }
    }

    private void ShowPeriodColumns()
    {
        PagingColumn.Visibility = model.Resources.ShowsLive ? Visibility.Visible : Visibility.Collapsed;
        var visibility = model.Resources.ShowsPeriod ? Visibility.Visible : Visibility.Collapsed;
        if (MaxCpuColumn.Visibility != visibility)
        {
            MaxCpuColumn.Visibility = MaxMemoryColumn.Visibility = visibility;
            (CpuColumn.Header, MemoryColumn.Header) = model.Resources.ShowsPeriod ? (Tr("CPU media"), Tr("Memoria RAM media")) : (Tr("Procesador (CPU)"), Tr("Memoria RAM"));
        }
    }

    // Lo que se busca es quién usa más: el primer clic en un número ordena de mayor a menor.
    private void OnNumbersSorting(object sender, DataGridSortingEventArgs e)
    {
        if (e.Column.SortMemberPath is "Row.Percent" or "Row.Received" or "Row.Sent" or "Row.Total" or "Row.Written" or "Row.Read" or "Row.TotalWritten" or "Row.TotalRead" or "Cpu" or "Memory" or "MaxCpu" or "MaxMemory" or "Bytes" or "Paging.Value" or "Count" or "Size" or "FileCount" or "Received" or "Sent" or "Total" or "Worst" or "Seconds" or "First.Value" or "Second.Value" or "Third.Value" or "Fourth.Value" && e.Column.SortDirection is null)
        {
            e.Column.SortDirection = ListSortDirection.Ascending;
        }
    }

    private void OnExpanderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EventRow row })
        {
            model.Toggle(row);
        }
    }

    private async void OnHideEventClick(object sender, RoutedEventArgs e) => await HideAsync(sender, wholeProvider: false);

    private async void OnHideProviderClick(object sender, RoutedEventArgs e) => await HideAsync(sender, wholeProvider: true);

    private async Task HideAsync(object sender, bool wholeProvider)
    {
        if (sender is FrameworkElement { DataContext: EventRow row })
        {
            await model.HideAsync(row, wholeProvider);
        }
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Solo sobre una fila, y no en su botón, que ya responde a cada clic.
        for (var element = e.OriginalSource as DependencyObject; element is Visual; element = VisualTreeHelper.GetParent(element))
        {
            if (element is Button)
            {
                return;
            }

            if (element is DataGridRow { Item: EventRow row })
            {
                model.Toggle(row);
                return;
            }
        }
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        // Por defecto, Tab recorre las celdas una a una y con miles de filas no se saldría de la lista.
        if (e.Key == Key.Tab)
        {
            Control next = (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), DetailTabs.SelectedItem) switch
            {
                (true, _) => GroupBox,
                (false, TabItem tab) when DetailTabs.IsEnabled => tab,
                _ => RangeBox,
            };
            next.Focus();
            e.Handled = true;
            return;
        }

        if (model.SelectedRow is { CanExpand: true } row
            && ((e.Key == Key.Right && !row.IsExpanded) || (e.Key == Key.Left && row.IsExpanded)))
        {
            model.Toggle(row);
            e.Handled = true;
        }
    }

    private void OnDumpsKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, OpenDumpButton, (Control?)DumpTabs.SelectedItem ?? ThemeBox);

    private void OnDriversKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, MicrosoftBox, DriverPageButton);

    private void OnConnectionsKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, ConnectionSearchBox, ThemeBox);

    private void OnLanKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, LanNetworkBox, ThemeBox);

    private void OnDayClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var text = button == SinceDayButton ? model.SinceText : model.UntilText;
        var day = DateTime.TryParse(text, CultureInfo.InvariantCulture, out var written) ? written.Date : DateTime.Today;
        DayPopup.PlacementTarget = button;
        DayCalendar.DisplayMode = CalendarMode.Month;
        DayCalendar.SelectedDate = DayCalendar.DisplayDate = day;
        DayPopup.IsOpen = true;
        DayCalendar.Focus();
    }

    // Con el ratón, al pulsar un día; no al cambiar de mes.
    private void OnDayMouseUp(object sender, MouseButtonEventArgs e)
    {
        for (var element = e.OriginalSource as DependencyObject; element is Visual; element = VisualTreeHelper.GetParent(element))
        {
            if (element is CalendarDayButton { DataContext: DateTime day })
            {
                ChooseDay(day);
                return;
            }
        }
    }

    // Con el teclado, las flechas recorren los días e Intro elige.
    private void OnDayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DayCalendar is { DisplayMode: CalendarMode.Month, SelectedDate: { } day })
        {
            ChooseDay(day);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseDays();
            e.Handled = true;
        }
    }

    private void ChooseDay(DateTime day)
    {
        if (DayPopup.PlacementTarget == SinceDayButton)
        {
            model.SinceText = MainViewModel.WithDay(model.SinceText, day);
        }
        else
        {
            model.UntilText = MainViewModel.WithDay(model.UntilText, day);
        }

        CloseDays();
    }

    private void CloseDays()
    {
        // El calendario retiene el ratón y el siguiente clic se perdería.
        Mouse.Capture(null);
        DayPopup.IsOpen = false;
        DayPopup.PlacementTarget.Focus();
    }

    private void OnPortsKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, ThemeBox, FirewallPortsBox);

    private void OnFirewallKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, FirewallProgramBox, ThemeBox);

    private void OnUsageKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, model.Usage.ShowsChart ? UsageGraph : CopyUsageButton, ThemeBox);

    private void OnDiskActivityKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, model.DiskActivity.ShowsChart ? DiskActivityGraph : CopyDiskActivityButton, ThemeBox);

    private void OnLatencyKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, model.Latency.HasResult ? LatencyGraph : CopyLatencyButton, ThemeBox);

    private void OnResourcesKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, model.Resources.ShowsChart ? ResourceGraph : model.Resources.ShowsLive ? CacheButton : CopyResourcesButton, ThemeBox);

    private void OnCacheKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CloseCacheButton, ThemeBox);

    // En una ventana estrecha, la paginación no cabe al lado de la memoria y va con los núcleos, que se desplazan.
    private void OnLiveSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var isWide = e.NewSize.Width >= 1000;
        WidePaging.Visibility = isWide ? Visibility.Visible : Visibility.Collapsed;
        NarrowPaging.Visibility = isWide ? Visibility.Collapsed : Visibility.Visible;
        PagingWidth.Width = isWide ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
    }

    // Con pocos núcleos, el hueco que sobra es para la lista de programas.
    private void OnCoresScrollChanged(object sender, ScrollChangedEventArgs e) =>
        LiveRow.MaxHeight = Math.Max(100, LiveBox.ActualHeight + LiveBox.Margin.Bottom - e.ViewportHeight + e.ExtentHeight + 1);

    private void OnTemperaturesKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CopyTemperaturesButton, model.Temperatures.ShowsChart ? TemperatureGraph : ThemeBox);

    private static void LeaveGrid(KeyEventArgs e, UIElement previous, UIElement following)
    {
        // Como en la lista de eventos: que Tab salga de la lista en vez de recorrer las celdas.
        if (e.Key == Key.Tab)
        {
            (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? previous : following).Focus();
            e.Handled = true;
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        // El diálogo pide confirmación si el archivo existe. Una traducción añadida podría estropear el filtro o el nombre.
        var dialog = new SaveFileDialog
        {
            Title = Tr("Exportar eventos"),
            Filter = Core.Languages.Official(() => Tr("CSV para Excel (*.csv)|*.csv|Texto (*.txt)|*.txt")),
            FileName = Core.Languages.Official(() => Tr($"eventos-{DateTime.Now:yyyy-MM-dd-HHmm}")),
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            await model.ExportAsync(dialog.FileName);
        }
    }

    private void OnSearchClick(object sender, RoutedEventArgs e)
    {
        if (model.OpensBrowser)
        {
            model.OpenSearch();
        }
        else if (model.Detail.Search is { } search && Copy(search.AbsoluteUri))
        {
            model.Report(Tr("Enlace copiado. Pégalo en un navegador abierto sin permisos de administrador."));
        }
    }

    private async void OnAskClick(object sender, RoutedEventArgs e) => await model.Detail.AskAsync();

    private void OnAnswerClick(object sender, RoutedEventArgs e) => model.OpenAnswer();

    private void OnCopyNetworkClick(object sender, RoutedEventArgs e) => Copy(model.Network.Text);

    private void OnCopyConnectionsClick(object sender, RoutedEventArgs e) => Copy(model.Connections.Text);

    private void OnCopyLanClick(object sender, RoutedEventArgs e) => Copy(model.Lan.Text);

    private void OnChooseProgramClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("Elegir el programa de la regla"), Filter = Core.Languages.Official(() => Tr("Programas (*.exe)|*.exe")), CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            model.Firewall.Program = dialog.FileName;
        }
    }

    private void OnChooseExclusionFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("Elegir la carpeta que Defender no vigilará") };
        if (dialog.ShowDialog(this) == true)
        {
            model.Defender.PathText = dialog.FolderName;
        }
    }

    private void OnChooseExclusionFileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("Elegir el archivo que Defender no vigilará"), CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            model.Defender.PathText = dialog.FileName;
        }
    }

    private void OnCopyPowerClick(object sender, RoutedEventArgs e) => Copy(model.Power.Text);

    private void OnCopyAdaptersClick(object sender, RoutedEventArgs e) => Copy(model.Adapters.Text);

    private void OnCopyQuotasClick(object sender, RoutedEventArgs e) => Copy(model.Quotas.Text);

    private void OnQuotasKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, QuotaCpuBox, ThemeBox);

    private void OnCopyProcessesClick(object sender, RoutedEventArgs e) => Copy(model.Processes.Text);

    private void OnEndedKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CopyProcessesButton, StuckGrid);

    private void OnStuckKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, EndedGrid, ProcessDetailBox);

    private void OnAdaptersKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CopyAdaptersButton, ThemeBox);

    private void OnPowerKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CopyPowerButton, ThemeBox);

    private void OnPowerChangesKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, ProfileBox, ThemeBox);

    // Una columna por plan: cada equipo tiene los suyos.
    private void ShowPlanColumns()
    {
        if (ReferenceEquals(PowerGrid.Tag, model.Power.Plans))
        {
            return;
        }

        PowerGrid.Tag = model.Power.Plans;
        while (PowerGrid.Columns.Count > 1)
        {
            PowerGrid.Columns.RemoveAt(1);
        }

        for (var index = 0; index < model.Power.Plans.Count; index++)
        {
            var style = new Style(typeof(TextBlock), (Style)FindResource("Cell"));
            style.Triggers.Add(new DataTrigger
            {
                Binding = new Binding($"Values[{index}].Differs"),
                Value = true,
                Setters = { new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold) },
            });
            PowerGrid.Columns.Add(new DataGridTextColumn
            {
                // En un TextBlock, porque un guion bajo del nombre se tomaría por una tecla de acceso.
                Header = new TextBlock { Text = Core.PowerReport.Title(model.Power.Plans[index]) },
                Binding = new Binding($"Values[{index}].Text") { Mode = BindingMode.OneWay },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 120,
                ElementStyle = style,
            });
        }
    }

    private void OnCopyDefenderClick(object sender, RoutedEventArgs e) => Copy(model.Defender.Text);

    private void OnDefenderKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, CopyDefenderButton, ThemeBox);

    private void OnCopyProbeClick(object sender, RoutedEventArgs e) => Copy(model.Probe.Text);

    private void OnCopyUsageClick(object sender, RoutedEventArgs e) => Copy(model.Usage.Text);

    private void OnCopyLatencyClick(object sender, RoutedEventArgs e) => Copy(model.Latency.Text);

    private void OnCopyDumpClick(object sender, RoutedEventArgs e) => Copy(model.Dumps.Text);

    private async void OnOpenDumpClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Tr("Abrir un volcado"),
            Filter = Core.Languages.Official(() => Tr("Volcados de memoria (*.dmp;*.mdmp;*.hdmp)|*.dmp;*.mdmp;*.hdmp")),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            await model.Dumps.OpenFileAsync(dialog.FileName);
        }
    }

    private void OnCopyDiskActivityClick(object sender, RoutedEventArgs e) => Copy(model.DiskActivity.Text);

    private void OnCopyDiskClick(object sender, RoutedEventArgs e) => Copy(model.Disk.Text);

    private async void OnChooseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("Elegir la carpeta que se analiza") };
        if (dialog.ShowDialog(this) == true)
        {
            await model.Disk.ScanAsync(dialog.FolderName);
        }
    }

    private void OnDiskDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: Core.DiskRow { Folder: { } folder } })
        {
            model.Disk.Open(folder);
        }
    }

    private void OnDiskKeyDown(object sender, KeyEventArgs e)
    {
        // Por defecto, Intro baja a la fila siguiente.
        if (e.Key == Key.Enter)
        {
            model.Disk.EnterCommand.Execute(null);
            e.Handled = true;
            return;
        }

        LeaveGrid(e, UpButton, EnterButton);
    }

    private void OnCopyResourcesClick(object sender, RoutedEventArgs e) => Copy(model.Resources.Text);

    private void OnCopyTemperaturesClick(object sender, RoutedEventArgs e) => Copy(model.Temperatures.Text);

    // Una sola copia de las gráficas para todas las pestañas: así se conservan el día, el tramo y lo elegido.
    private void OnJournalTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Las listas de dentro avisan por el mismo sitio.
        if (!ReferenceEquals(e.OriginalSource, JournalTabs) || JournalTabs.SelectedItem is not TabItem opened || JournalTabs.SelectedIndex == JournalPanel.SetupTab)
        {
            return;
        }

        // En Disco van dentro de su propio historial.
        var next = ReferenceEquals(opened, JournalDiskTab) ? DiskHistoryTab : opened;
        if (!ReferenceEquals(JournalView.Parent, next))
        {
            if (JournalView.Parent is TabItem previous)
            {
                previous.Content = null;
            }

            next.Content = JournalView;
        }
    }

    // Cada pestaña enseña otros datos de los mismos programas.
    private void ShowJournalColumns()
    {
        DataGridColumn[] columns = [JournalFirstColumn, JournalSecondColumn, JournalThirdColumn, JournalFourthColumn, JournalTimeColumn];
        foreach (var (column, name) in columns.Zip(model.Journal.Columns.All))
        {
            column.Header = name;
            column.Visibility = name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        Refit(JournalProgramColumn);
    }

    // La barra cambia el alto de la fila, y al quitar la lista hay que cambiarlo aquí.
    private void ShowJournalPrograms()
    {
        if (model.Journal.ShowsPrograms)
        {
            (JournalProgramsRow.MinHeight, JournalProgramsRow.Height) = (130, new GridLength(2, GridUnitType.Star));
        }
        else
        {
            (JournalProgramsRow.MinHeight, JournalProgramsRow.Height) = (0, GridLength.Auto);
        }
    }

    private void OnJournalKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, JournalForgetButton, ThemeBox);

    private void OnCopyJournalClick(object sender, RoutedEventArgs e) => Copy(model.Journal.Text);

    private void OnCopyJournalSetupClick(object sender, RoutedEventArgs e) => Copy(model.Journal.Setup.Text);

    private async void OnOpenJournalClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("Abrir un registro"), Filter = Core.Languages.Official(() => Tr("Registros de WinMessages (*.tsv.gz;*.tsv)|*.tsv.gz;*.tsv")), CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            await model.Journal.OpenFileAsync(dialog.FileName);
        }
    }

    private void OnChooseJournalFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("Elegir dónde se copian los registros") };
        if (dialog.ShowDialog(this) == true)
        {
            model.Journal.Setup.FolderText = dialog.FolderName;
        }
    }

    private void OnCopyDevicesClick(object sender, RoutedEventArgs e) => Copy(model.Devices.Text);

    private void OnCopyUpdatesClick(object sender, RoutedEventArgs e) => Copy(model.Updates.Text);

    private void OnPendingKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, RoutineBox, InstalledGrid);

    private void OnInstalledKeyDown(object sender, KeyEventArgs e) => LeaveGrid(e, PendingGrid, UpdatePageButton);

    private void OnCopyDriversClick(object sender, RoutedEventArgs e) => Copy(model.Drivers.Text);

    private void OnCopyClick(object sender, RoutedEventArgs e) => Copy(model.Detail.VisibleText);

    private void OnReleaseClick(object sender, RoutedEventArgs e)
    {
        if (model.Release is { } release)
        {
            new ReleaseWindow(release, () => model.Theme.Choice) { Owner = this }.ShowDialog();
        }
    }

    private void OnIntegrityClick(object sender, RoutedEventArgs e) =>
        new IntegrityWindow(new IntegrityPanel(), () => model.Theme.Choice, text => Copy(text)) { Owner = this }.ShowDialog();

    private bool Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            model.Report(Tr("No se puede copiar: otro programa está usando el portapapeles. Vuelve a intentarlo."));
            return false;
        }
    }
}
