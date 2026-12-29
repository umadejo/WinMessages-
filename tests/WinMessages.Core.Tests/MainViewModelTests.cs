using WinMessages.App;

namespace WinMessages.Core.Tests;

public class MainViewModelTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Local));

    private readonly FakeSource source = new();
    private readonly FakeElevation elevation = new();
    private readonly FakeBrowser browser = new();
    private readonly FakeForums forums = new();

    [Fact]
    public async Task Refresh_ShowsNewestFirstAndSummary()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, 0), Entry(2, 5)] : [];
        var model = Create();

        await model.RefreshAsync();

        Assert.Equal([2, 1], model.Events.Select(row => row.EventId));
        Assert.Equal("2 eventos · Toma de las 12:00:00", model.Status);
        Assert.Equal("", model.Notice);
        Assert.False(model.IsLoading);
    }

    [Fact]
    public async Task Refresh_ReadsLast24HoursOfDefaultChannels()
    {
        await Create().RefreshAsync();

        Assert.Equal(["Application", "System"], source.Channels.Order());
        Assert.Equal(Now.DateTime.AddHours(-24), source.Filter!.Since);
        Assert.Null(source.Filter.Until);
        Assert.Empty(source.Filter.Levels);
    }

    [Fact]
    public async Task Refresh_AppliesEveryFilter()
    {
        var model = Create();
        model.Range = model.Ranges[^1];
        model.SinceText = "2026-12-20";
        model.UntilText = "2026-12-21 10:00";
        model.ChannelText = "Setup";
        model.ProviderText = "Disk, Ntfs";
        model.IdText = "7,153";
        model.SearchText = "disco";
        foreach (var level in model.Levels)
        {
            level.IsSelected = level.Severity is Severity.Error or Severity.Warn;
        }

        await model.RefreshAsync();

        var filter = source.Filter!;
        Assert.Null(model.Range.Duration);
        Assert.Equal(["Setup"], source.Channels);
        Assert.Equal(new DateTime(2026, 12, 20), filter.Since);
        Assert.Equal(new DateTime(2026, 12, 21, 10, 0, 0), filter.Until);
        Assert.Equal([Severity.Error, Severity.Warn], filter.Levels);
        Assert.Equal(["Disk", "Ntfs"], filter.Providers);
        Assert.Equal([7, 153], filter.Ids);
        Assert.Equal("disco", filter.Search);
    }

    [Fact]
    public async Task Dates_SwitchTheRangeByThemselves()
    {
        var model = Create();
        model.SinceText = "2026-12-20";
        Assert.Null(model.Range.Duration);

        // Hasta un día, sin hora, incluye ese día entero.
        model.UntilText = " 2026-12-20 ";
        await model.RefreshAsync();
        Assert.Equal(new DateTime(2026, 12, 20), source.Filter!.Since);
        Assert.Equal(new DateTime(2026, 12, 21).AddTicks(-1), source.Filter.Until);

        // Al volver a un rango fijo, las fechas se quitan y no cuentan.
        model.Range = model.Ranges[2];
        Assert.Equal(("", ""), (model.SinceText, model.UntilText));
        await model.RefreshAsync();
        Assert.Null(source.Filter.Until);

        // Vaciar un campo no cambia el rango.
        model.SinceText = "";
        Assert.Equal("7d", model.Range.Duration);
    }

    [Theory]
    [InlineData("", "2026-12-05")]
    [InlineData("2026-12-20", "2026-12-05")]
    [InlineData("2026-12-20 10:15", "2026-12-05 10:15")]
    [InlineData("12h", "2026-12-05")]
    [InlineData("ayer tarde", "2026-12-05")]
    public void Calendar_ChangesTheDayAndKeepsTheTime(string text, string expected) =>
        Assert.Equal(expected, MainViewModel.WithDay(text, new DateTime(2026, 12, 5)));

    [Fact]
    public async Task Refresh_ExplainsInvalidFiltersWithoutReading()
    {
        Action<MainViewModel>[] mistakes =
        [
            model => model.IdText = "abc",
            model => model.Range = model.Ranges[^1],
            model => (model.Range, model.SinceText, model.UntilText) = (model.Ranges[^1], "1d", "2d"),
            model => model.Levels.ToList().ForEach(level => level.IsSelected = false),
        ];

        foreach (var mistake in mistakes)
        {
            var model = Create();
            mistake(model);

            await model.RefreshAsync();

            Assert.NotEqual("", model.Notice);
        }

        Assert.Empty(source.Channels);
    }

    [Fact]
    public async Task Refresh_ShowsChannelsWithoutPermission()
    {
        source.Read = (channel, _) => channel == "Security" ? throw new UnauthorizedAccessException() : [Entry(1, 0)];
        var model = Create();
        model.ChannelText = "System,Security";

        await model.RefreshAsync();

        Assert.Single(model.Events);
        Assert.Equal("Security: sin permiso", model.Notice);
    }

    [Fact]
    public async Task Cancel_KeepsPreviousEvents()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, 0)] : [];
        var model = Create();
        await model.RefreshAsync();

        using var release = new ManualResetEventSlim();
        source.Read = (_, _) =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return [Entry(9, 0)];
        };
        var refresh = model.RefreshAsync();
        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));

        model.CancelCommand.Execute(null);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.Equal(1, Assert.Single(model.Events).EventId);
        Assert.False(model.IsLoading);
        Assert.Contains("cancelada", model.Notice);
    }

    [Fact]
    public async Task Refresh_ShowsUnexpectedErrorAndCanRetry()
    {
        source.Read = (_, _) => throw new InvalidOperationException("fallo");
        var model = Create();

        await model.RefreshAsync();

        Assert.Equal("Error inesperado (InvalidOperationException): fallo", model.Notice);
        Assert.True(model.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void Load_StopsWhenCancelled()
    {
        using var stop = new CancellationTokenSource();
        IEnumerable<EventEntry> Endless()
        {
            for (var i = 0; ; i++)
            {
                if (i == 100)
                {
                    stop.Cancel();
                }

                yield return Entry(1, 0);
            }
        }

        source.Read = (_, _) => Endless();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Timeline.Load(source, ["System"], new EventFilter(Now.DateTime), stop.Token));
    }

    [Fact]
    public void EventRow_CleansAndShortensText()
    {
        var row = new EventRow(Entry(1, 0) with { Provider = "a\u001b[31m\r\nb", Message = new string('x', 5000), Level = 0 });

        Assert.Equal("a b", row.Provider);
        Assert.Equal("INFO", row.SeverityLabel);
        Assert.Equal(501, row.Message.Length);
    }

    [Fact]
    public async Task Group_JoinsAndExpandsWithoutReadingAgain()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, 0), Entry(2, 1), Entry(1, 2), Entry(1, 3)] : [];
        var model = Create();
        await model.RefreshAsync();
        var reads = source.Channels.Count;

        model.IsGrouped = true;

        Assert.Equal(["3", "1"], model.Events.Select(row => row.CountLabel));
        Assert.Equal([true, false], model.Events.Select(row => row.CanExpand));
        Assert.Equal(("2026-12-27 12:00:00", "2026-12-27 12:03:00"), (model.Events[0].FirstTime, model.Events[0].Time));

        var group = model.Events[0];
        model.Toggle(model.Events[1]);
        model.Toggle(group);
        Assert.Equal(["12:03:00", "12:03:00", "12:02:00", "12:00:00", "12:01:00"], model.Events.Select(row => row.Time[11..]));
        Assert.Equal([false, true, true, true, false], model.Events.Select(row => row.IsChild));

        model.SelectedRow = model.Events[2];
        model.Toggle(group);
        Assert.Equal(2, model.Events.Count);
        Assert.Same(group, model.SelectedRow);

        model.IsGrouped = false;
        Assert.Equal(4, model.Events.Count);
        Assert.Equal(reads, source.Channels.Count);
    }

    [Fact]
    public async Task Detail_ShowsFullCleanMessageAndData()
    {
        var detail = new EventDetail(source);
        Assert.False(detail.HasEvent);

        await detail.ShowAsync(Entry(1, 0) with { Message = "uno\n\tdos\u001b[31m\u202E" + new string('x', 900), Properties = ["a", "b"] });

        Assert.StartsWith($"uno{Environment.NewLine}\tdosxxx", detail.Message);
        Assert.EndsWith(new string('x', 900), detail.Message);
        Assert.Equal($"1: a{Environment.NewLine}2: b", detail.Data);

        await detail.ShowAsync(Entry(1, 0) with { Message = null });
        Assert.Contains("no puede generar", detail.Message);
        Assert.Contains("no tiene datos", detail.Data);
    }

    [Fact]
    public async Task Detail_ExplainsOnlyKnownEvents()
    {
        var detail = new EventDetail(source) { Tab = 1 };
        await detail.ShowAsync(Entry(7, 0) with { Provider = "disk" });
        Assert.Contains("bloque defectuoso", detail.Explanation);
        Assert.Equal(detail.Explanation, detail.VisibleText);

        await detail.ShowAsync(Entry(7, 0));
        Assert.StartsWith("No hay explicación", detail.Explanation);
    }

    [Fact]
    public async Task Detail_ReadsXmlOnlyWhenItsTabIsOpen()
    {
        var reads = 0;
        source.Xml = _ => { reads++; return "<Event><System>1</System></Event>"; };
        var detail = new EventDetail(source);
        await detail.ShowAsync(Entry(1, 0));
        Assert.Equal(0, reads);

        detail.Tab = EventDetail.XmlTab;
        await detail.ShowAsync(Entry(2, 0));
        Assert.Equal($"<Event>{Environment.NewLine}  <System>1</System>{Environment.NewLine}</Event>", detail.Xml);
        Assert.Equal(detail.Xml, detail.VisibleText);

        reads = 0;
        await detail.ShowAsync(Entry(5, 0) with { Channel = "CBS", EventId = null });
        Assert.Contains("archivo de texto", detail.Xml);
        Assert.StartsWith("Prueba · INFO", detail.Title);
        Assert.Equal(0, reads);

        source.Xml = _ => null;
        await detail.ShowAsync(Entry(3, 0));
        Assert.Contains("ya no está", detail.Xml);

        source.Xml = _ => throw new UnauthorizedAccessException();
        await detail.ShowAsync(Entry(4, 0));
        Assert.Contains("sin permiso", detail.Xml);
    }

    [Fact]
    public async Task Detail_IgnoresLateXmlOfAnotherEvent()
    {
        using var release = new ManualResetEventSlim();
        source.Xml = entry =>
        {
            if (entry.EventId == 1)
            {
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return $"<E>{entry.EventId}</E>";
        };
        var detail = new EventDetail(source) { Tab = EventDetail.XmlTab };

        var late = detail.ShowAsync(Entry(1, 0));
        await detail.ShowAsync(Entry(2, 0));
        release.Set();
        await late;

        Assert.Equal("<E>2</E>", detail.Xml);
    }

    [Fact]
    public async Task Export_WritesSnapshotAndRejectsProtectedFiles()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, 0), Entry(1, 1)] : [];
        var model = Create();
        Assert.False(model.CanExport);
        await model.RefreshAsync();
        Assert.True(model.CanExport);

        var folder = Directory.CreateTempSubdirectory("winmessages-tests-").FullName;
        try
        {
            var text = Path.Combine(folder, "a.txt");
            await model.ExportAsync(text);
            Assert.Equal(2, File.ReadAllLines(text).Length);

            model.IsGrouped = true;
            var csv = Path.Combine(folder, "a.csv");
            await model.ExportAsync(csv);
            var lines = File.ReadAllLines(csv);
            Assert.StartsWith("Veces", lines[0]);
            Assert.StartsWith("2", lines[1]);
            Assert.Equal("", model.Notice);
            Assert.Contains("2 eventos, agrupados", model.Status);

            await model.ExportAsync(Path.Combine(folder, "a.evtx"));
            Assert.Contains("No se puede guardar", model.Notice);
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void IncludesSecurity_EditsChannels()
    {
        var model = Create();
        Assert.False(model.IncludesSecurity);

        model.IncludesSecurity = true;
        Assert.Equal("System, Application, Security", model.ChannelText);

        model.ChannelText = "security,Setup";
        Assert.True(model.IncludesSecurity);
        model.IncludesSecurity = false;
        Assert.Equal("Setup", model.ChannelText);

        model.IncludesCbs = true;
        model.IncludesDism = true;
        Assert.Equal("Setup, CBS, DISM", model.ChannelText);
        model.IncludesCbs = false;
        Assert.Equal("Setup, DISM", model.ChannelText);
    }

    [Fact]
    public async Task Elevate_IsOfferedOnlyWhenSecurityIsDenied()
    {
        source.Read = (channel, _) => channel is "Security" or "Otro" ? throw new UnauthorizedAccessException() : [Entry(1, 0)];
        var model = Create();
        await model.RefreshAsync();
        Assert.False(model.CanElevate);

        model.ChannelText = "System,Otro";
        await model.RefreshAsync();
        Assert.False(model.CanElevate);

        model.IncludesSecurity = true;
        await model.RefreshAsync();
        Assert.True(model.CanElevate);
        Assert.Single(model.Events);

        elevation.IsElevated = true;
        await model.RefreshAsync();
        Assert.False(model.CanElevate);
        Assert.Contains("Administrador", model.Title);
    }

    [Fact]
    public void Elevate_ClosesOnlyIfAccepted()
    {
        var closed = 0;
        var model = Create();
        model.CloseRequested += () => closed++;

        elevation.OnRestart = () => false;
        model.ElevateCommand.Execute(null);
        Assert.Equal(0, closed);
        Assert.Contains("No se ha abierto", model.Notice);

        elevation.OnRestart = () => throw new InvalidOperationException("fallo");
        model.ElevateCommand.Execute(null);
        Assert.Equal(0, closed);
        Assert.Contains("fallo", model.Notice);

        elevation.OnRestart = () => true;
        model.ElevateCommand.Execute(null);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Elevate_KeepsFilters()
    {
        var model = Create();
        model.Range = model.Ranges[^1];
        model.SinceText = "2026-12-26 10:15";
        model.UntilText = "2h";
        model.ChannelText = "System, CBS";
        model.ProviderText = "uno, \"dos\"";
        model.IdText = "1,2";
        model.HideText = "Disk[153], 7036";
        model.SearchText = @"a=b ""c d\"" --x\";
        model.IsGrouped = true;
        model.Theme = model.Themes[2];
        model.Levels[3].IsSelected = false;
        elevation.OnRestart = () => true;
        model.ElevateCommand.Execute(null);

        var copy = Create();
        copy.RestoreFilters(elevation.Arguments);

        Assert.Null(copy.Range.Duration);
        Assert.Equal((model.SinceText, model.UntilText), (copy.SinceText, copy.UntilText));
        Assert.Equal("System, CBS, Security", copy.ChannelText);
        Assert.Equal((model.ProviderText, model.IdText, model.SearchText), (copy.ProviderText, copy.IdText, copy.SearchText));
        Assert.Equal(model.HideText, copy.HideText);
        Assert.True(copy.IsGrouped);
        Assert.Equal(ThemeChoice.Dark, copy.Theme.Choice);
        Assert.Equal([true, true, true, false, true], copy.Levels.Select(level => level.IsSelected));
    }

    [Fact]
    public void Elevate_FromDumpsReturnsToThemWithoutAddingSecurity()
    {
        var model = new MainViewModel(source, source, elevation, browser, forums, new FixedClock(), dumps: new NoDumps());
        model.ChannelText = "System";
        model.View = 3;
        Assert.True(SpinWait.SpinUntil(() => model.Dumps.Status.Contains("0 volcados"), 5000));
        elevation.OnRestart = () => false;
        model.ElevateCommand.Execute(null);
        Assert.Contains("No se ha abierto", model.Dumps.Notice);
        Assert.Empty(model.Notice);

        var copy = new MainViewModel(source, source, elevation, browser, forums, new FixedClock(), dumps: new NoDumps());
        copy.RestoreFilters(elevation.Arguments);
        Assert.Equal((3, "System"), (copy.View, copy.ChannelText));
        copy.RestoreFilters(["view=99"]);
        Assert.Equal(3, copy.View);
    }

    [Fact]
    public async Task Hide_AddsToFilterAndReads()
    {
        source.Read = (_, _) => [Entry(7, 0)];
        var model = Create();
        await model.RefreshAsync();
        Assert.DoesNotContain("ocultos", model.Status);

        await model.HideAsync(model.Events[0], wholeProvider: false);
        Assert.Equal("Prueba[7]", model.HideText);
        Assert.Equal([new HiddenEvent("Prueba", 7)], source.Filter!.Hidden);
        Assert.Contains("eventos ocultos", model.Status);

        await model.HideAsync(model.Events[0], wholeProvider: true);
        Assert.Equal("Prueba[7], Prueba", model.HideText);

        model.HideText = "";
        await model.RefreshAsync();
        Assert.DoesNotContain("ocultos", model.Status);
    }

    [Theory]
    [InlineData("a,b")]
    [InlineData("a[1]")]
    [InlineData("123")]
    [InlineData("")]
    public async Task Hide_RejectsNamesThatWouldHideSomethingElse(string provider)
    {
        var model = Create();
        await model.HideAsync(new EventRow(Entry(7, 0) with { Provider = provider }), wholeProvider: true);

        Assert.Equal("", model.HideText);
        Assert.Contains("no se puede ocultar", model.Notice);
        Assert.Empty(source.Channels);
    }

    [Fact]
    public void RestoreFilters_IgnoresUnknownArguments()
    {
        var model = Create();
        model.RestoreFilters(["", "otro", "range=99x", "nada=1", "theme=9"]);

        Assert.Equal("24h", model.Range.Duration);
        Assert.Equal(ThemeChoice.System, model.Theme.Choice);
        Assert.Equal("System, Application", model.ChannelText);
        Assert.All(model.Levels, level => Assert.True(level.IsSelected));
    }

    [Fact]
    public async Task Export_WarnsAboutSecurityEvents()
    {
        source.Read = (_, _) => [Entry(1, 0) with { Channel = "Security" }];
        var model = Create();
        model.ChannelText = "Security";
        await model.RefreshAsync();
        var folder = Directory.CreateTempSubdirectory("winmessages-tests-").FullName;
        try
        {
            await model.ExportAsync(Path.Combine(folder, "a.csv"));
            Assert.Equal(SecurityLog.ExportWarning, model.Notice);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("", "channels=System, Application, Security")]
    [InlineData(" , ", "channels=System, Application, Security")]
    [InlineData("System,", "channels=System, Security")]
    [InlineData("CBS, security", "channels=CBS, security")]
    public void Elevate_AlwaysPassesValidChannels(string text, string expected)
    {
        elevation.OnRestart = () => false;
        var model = Create();
        model.ChannelText = text;

        model.ElevateCommand.Execute(null);

        Assert.Contains(expected, elevation.Arguments);
    }

    [Fact]
    public async Task Empty_SaysNothingWasFoundAndWhichFiltersWereActive()
    {
        var model = Create();
        await model.RefreshAsync();
        Assert.Equal(("No se han encontrado eventos.", "Prueba con un rango más amplio."), (model.EmptyTitle, model.EmptyHint));

        model.Levels[4].IsSelected = false;
        model.ProviderText = "Disk";
        model.IdText = "153";
        model.HideText = "10016";
        model.SearchText = "x";
        await model.RefreshAsync();
        Assert.EndsWith("Filtros activos: Severidad, Proveedor, ID, Ocultar, Texto del mensaje", model.EmptyHint);

        // Cambiar un campo sin actualizar no cambia lo que se dice de la toma.
        model.IdText = "";
        Assert.Contains("ID", model.EmptyHint);
    }

    [Fact]
    public async Task Empty_DisappearsWithEvents()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, 0)] : [];
        var model = Create();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        await model.RefreshAsync();

        Assert.Equal(("", ""), (model.EmptyTitle, model.EmptyHint));
        Assert.Equal(nameof(model.EmptyHint), changed.Last(name => name!.StartsWith("Empty")));
    }

    [Fact]
    public async Task Empty_DistinguishesFailuresFromNoResults()
    {
        source.Read = (_, _) => throw new UnauthorizedAccessException();
        var model = Create();
        await model.RefreshAsync();
        Assert.Equal("No se ha podido leer ningún registro.", model.EmptyTitle);
        Assert.StartsWith("No se ha podido leer", model.Status);

        source.Read = (channel, _) => channel == "System" ? throw new UnauthorizedAccessException() : [];
        await model.RefreshAsync();
        Assert.Equal("No se han encontrado eventos.", model.EmptyTitle);
        Assert.Contains("Algún registro no se ha podido leer", model.EmptyHint);
    }

    [Fact]
    public async Task Empty_ShowsReadingAndSurvivesCancellingTheFirstTake()
    {
        using var release = new ManualResetEventSlim();
        source.Read = (_, _) =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return [];
        };
        var model = Create();
        var refresh = model.RefreshAsync();
        Assert.Equal(("Leyendo…", ""), (model.EmptyTitle, model.EmptyHint));

        model.CancelCommand.Execute(null);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.StartsWith("Todavía no se ha leído", model.EmptyTitle);
        Assert.Equal("Toma cancelada.", model.Notice);
    }

    [Fact]
    public async Task Search_OpensOnlyWhenAskedAndOnlyForUnknownEvents()
    {
        var model = Create();
        model.OpenSearch();
        await model.Detail.ShowAsync(Entry(7, 0) with { Provider = "disk" });
        Assert.False(model.Detail.HasSearch);
        model.OpenSearch();

        await model.Detail.ShowAsync(Entry(1, 0));
        Assert.True(model.Detail.HasSearch);
        Assert.Empty(browser.Opened);

        model.OpenSearch();
        Assert.Equal(model.Detail.Search, Assert.Single(browser.Opened));
        Assert.StartsWith("Buscar", model.SearchLabel);

        browser.Error = new InvalidOperationException("fallo");
        model.OpenSearch();
        Assert.Equal("No se puede abrir el navegador: fallo", model.Notice);
    }

    [Fact]
    public async Task Search_NeverOpensAsAdministrator()
    {
        elevation.IsElevated = true;
        var model = Create();
        await model.Detail.ShowAsync(Entry(1, 0));

        model.OpenSearch();

        Assert.Empty(browser.Opened);
        Assert.StartsWith("Copiar", model.SearchLabel);
    }

    [Theory]
    [InlineData("http://www.google.com/search?q=x")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("https://usuario:clave@example.com/")]
    [InlineData("ms-settings:windowsupdate")]
    [InlineData("javascript:alert(1)")]
    public void Browser_OpensOnlyWebPages(string address) =>
        Assert.Throws<ArgumentException>(() => new Browser().Open(new Uri(address)));

    private static readonly ForumAnswer Answer = new(
        ForumSearch.Forums[0], "¿Qué es?", "Es esto.", 4, true, "Ana", "CC BY-SA 4.0", new Uri("https://superuser.com/a/12"));

    [Fact]
    public async Task Ask_ConnectsOnlyWhenAskedAndShowsTheAnswer()
    {
        forums.Answer = _ => Task.FromResult<ForumAnswer?>(Answer);
        var model = Create();
        var detail = model.Detail;
        await detail.AskAsync();
        await detail.ShowAsync(Entry(7, 0) with { Provider = "disk" });
        Assert.False(detail.CanAsk);
        await detail.AskAsync();
        await detail.ShowAsync(Entry(1, 0));
        Assert.True(detail.CanAsk);
        Assert.Empty(forums.Asked);

        await detail.AskAsync();

        Assert.Equal((true, false, ""), (detail.HasAnswer, detail.CanAsk, detail.ForumStatus));
        Assert.Equal("Super User · 4 votos · aceptada por quien preguntó · de Ana · CC BY-SA 4.0", detail.AnswerSource);
        model.OpenAnswer();
        Assert.Equal(Answer.Address, Assert.Single(browser.Opened));

        await detail.ShowAsync(Entry(2, 0));
        Assert.Equal((false, true, ""), (detail.HasAnswer, detail.CanAsk, detail.AnswerText));
        Assert.Single(forums.Asked);
    }

    [Fact]
    public async Task Ask_ExplainsMissingAnswersAndErrorsAndCanRetry()
    {
        var detail = Create().Detail;
        await detail.ShowAsync(Entry(1, 0));
        await detail.AskAsync();
        Assert.StartsWith("No se ha encontrado una respuesta clara", detail.ForumStatus);

        forums.Answer = _ => throw new IOException("no hay conexión con el servicio.");
        await detail.AskAsync();
        Assert.Equal("No se puede consultar: no hay conexión con el servicio.", detail.ForumStatus);
        Assert.True(detail.CanAsk);
    }

    [Fact]
    public async Task Ask_IgnoresTheAnswerForAnotherEvent()
    {
        var late = new TaskCompletionSource<ForumAnswer?>();
        CancellationToken token = default;
        forums.Answer = cancellation => { token = cancellation; return late.Task; };
        var detail = Create().Detail;
        await detail.ShowAsync(Entry(1, 0));
        var ask = detail.AskAsync();
        Assert.Equal(("Consultando…", false), (detail.ForumStatus, detail.CanAsk));

        await detail.ShowAsync(Entry(2, 0));
        Assert.True(token.IsCancellationRequested);
        late.SetResult(Answer);
        await ask;

        Assert.Equal((false, true, ""), (detail.HasAnswer, detail.CanAsk, detail.ForumStatus));
    }

    [Fact]
    public async Task Ask_IsNotAvailableAsAdministrator()
    {
        elevation.IsElevated = true;
        var detail = Create().Detail;
        await detail.ShowAsync(Entry(1, 0));

        await detail.AskAsync();

        Assert.False(detail.CanAsk);
        Assert.Empty(forums.Asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_KeepsTheSelectedEvent(bool grouped)
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, -30), Entry(2, -20)] : [];
        var model = new MainViewModel(source, source, elevation, browser, forums, new FixedClock()) { IsGrouped = grouped };
        await model.RefreshAsync();
        model.SelectedRow = model.Events.Single(row => row.EventId == 1);
        var changes = new List<string?>();
        model.Detail.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        source.Read = (channel, _) => channel == "System" ? [Entry(1, -30), Entry(2, -20), Entry(3, -10)] : [];
        await model.RefreshAsync();
        Assert.Same(model.Events.Single(row => row.EventId == 1), model.SelectedRow);
        Assert.Empty(changes);

        source.Read = (channel, _) => channel == "System" ? [Entry(3, -10)] : [];
        await model.RefreshAsync();
        Assert.Null(model.SelectedRow);
        Assert.False(model.Detail.HasEvent);
    }

    [Fact]
    public async Task Grouping_KeepsTheSelectedEvent()
    {
        source.Read = (channel, _) => channel == "System" ? [Entry(1, -30), Entry(2, -20), Entry(1, -10)] : [];
        var model = Create();
        var list = model.Events;
        await model.RefreshAsync();
        model.SelectedRow = model.Events.Last();

        model.IsGrouped = true;
        Assert.Equal((1, 2), (model.SelectedRow!.EventId, model.SelectedRow.Group!.Count));
        model.IsGrouped = false;
        Assert.Equal(1, model.SelectedRow!.EventId);
        Assert.Contains(model.SelectedRow, model.Events);
        Assert.Same(list, model.Events);
    }

    [Fact]
    public async Task VisibleText_AddsTheSearchToUnknownEvents()
    {
        var detail = new EventDetail(source) { Tab = EventDetail.ExplanationTab };
        await detail.ShowAsync(Entry(1, 0));
        Assert.EndsWith($"Búsqueda en Google: {detail.Search!.AbsoluteUri}", detail.VisibleText);

        await detail.ShowAsync(Entry(153, 0) with { Provider = "disk" });
        Assert.Equal(detail.Explanation, detail.VisibleText);
    }

    [Fact]
    public void Language_IsOnlyRequested()
    {
        var model = Create();
        Language? asked = null;
        model.LanguageRequested += language => asked = language;
        model.Language = Languages.Spanish;
        Assert.Null(asked);
        model.Language = Languages.English;
        Assert.Same(Languages.English, asked);
        Assert.Same(Languages.Spanish, model.Language);
        model.ElevateCommand.Execute(null);
        Assert.Contains("language=es", elevation.Arguments);
    }

    [Fact]
    public void Continue_KeepsWhatWasWritten()
    {
        var model = Create();
        model.ChannelText = "Setup";
        model.IdText = "7";
        model.IsGrouped = true;
        model.Theme = model.Themes[2];
        model.Probe.Host = "192.0.2.1";
        model.Latency.GameText = "juego.example";
        model.Usage.SpeedText = "600";
        Assert.False(model.IsChanging || model.HasMeasure);

        var next = Languages.With(Languages.English, Create);
        next.Continue(model);
        Assert.Equal(("Setup", "7", true, ThemeChoice.Dark), (next.ChannelText, next.IdText, next.IsGrouped, next.Theme.Choice));
        Assert.Equal(("192.0.2.1", "juego.example", "600"), (next.Probe.Host, next.Latency.GameText, next.Usage.SpeedText));
        Assert.Equal("Dark", next.Theme.Label);
    }

    [Fact]
    public async Task BadLanguageFile_IsToldAfterReading()
    {
        var model = new MainViewModel(source, source, elevation, browser, forums, new FixedClock()) { StartNotices = [() => "fr.json: roto"] };
        await model.RefreshAsync();
        Assert.Contains("fr.json: roto", model.Notice);
    }

    private MainViewModel Create() => new(source, source, elevation, browser, forums, new FixedClock());

    private static EventEntry Entry(int id, int minutes) =>
        new(Now.DateTime.AddMinutes(minutes), "System", id, "EQUIPO", "Prueba", id, 4, "mensaje");

    private sealed class NoDumps : IDumpReader
    {
        public DumpSnapshot Read() => new(DateTime.Now, [], []);

        public DumpFile Open(string path) => throw new NotSupportedException();
    }

    private sealed class FakeForums : IForumClient
    {
        public List<EventEntry> Asked { get; } = [];

        public Func<CancellationToken, Task<ForumAnswer?>> Answer { get; set; } = _ => Task.FromResult<ForumAnswer?>(null);

        public Task<ForumAnswer?> AskAsync(EventEntry entry, CancellationToken cancellation)
        {
            Asked.Add(entry);
            return Answer(cancellation);
        }
    }

    private sealed class FakeBrowser : IBrowser
    {
        public void ShowInExplorer(string path) => throw new NotSupportedException();
        

        public void OpenFolder(string path) => throw new NotSupportedException();

        public void OpenUpdates()
        {
        }

        public List<Uri> Opened { get; } = [];

        public Exception? Error { get; set; }

        public void Open(Uri address)
        {
            Opened.Add(address);
            if (Error is not null)
            {
                throw Error;
            }
        }
    }

    private sealed class FakeElevation : IElevation
    {
        public bool IsElevated { get; set; }

        public Func<bool> OnRestart { get; set; } = () => throw new InvalidOperationException("No se debe pedir solo.");

        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public bool Restart(IEnumerable<string> arguments)
        {
            Arguments = [.. arguments];
            return OnRestart();
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }

    private sealed class FakeSource : IEventSource, IEventXmlSource
    {
        public Func<EventEntry, string?> Xml { get; set; } = _ => null;

        public string? ReadXml(EventEntry entry) => Xml(entry);

        public Func<string, EventFilter, IEnumerable<EventEntry>> Read { get; set; } = (_, _) => [];

        public System.Collections.Concurrent.ConcurrentBag<string> Channels { get; } = [];

        public EventFilter? Filter { get; private set; }

        IEnumerable<EventEntry> IEventSource.Read(string channel, EventFilter filter)
        {
            Channels.Add(channel);
            Filter = filter;
            return Read(channel, filter);
        }
    }
}
