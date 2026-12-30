using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinMessages.Core;
using Parts = System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<WinMessages.Core.JournalPoint>>;

namespace WinMessages.App;

/// <summary>
/// Gráficas de un registro, una debajo de otra y con el mismo tiempo. La zona rellena es la media de cada píxel, y la línea fina, el máximo:
/// así un pico de un segundo se ve también con el día entero. Arrastrando se amplía un tramo.
/// </summary>
public sealed class JournalChart : TimeChart
{
    private const double MinPlot = 62;
    private const double Extra = Heading + Bottom + 4;
    private const double DragWidth = 6;

    // Con una pestaña entera para dos gráficas, cada una puede ser más alta.
    private const double MinDetailedPlot = 110;

    // En el resumen, cada núcleo tiene que verse: con 28 en 62 píxeles no se distinguían.
    private const double CoreRow = 6;
    private const double MaxCores = 260;

    // Gráfica pequeña de un núcleo.
    private const double MinCellWidth = 150;
    private const double MinCellHeight = 62;
    private const double CellGap = 10;

    // Con esta separación, cada muestra se marca con un punto.
    private const double DotGap = 6;

    public static readonly DependencyProperty DayProperty = Register<JournalDay?>(nameof(Day), null);
    public static readonly DependencyProperty KindsProperty = Register<IReadOnlyList<JournalChartKind>>(nameof(Kinds), []);
    public static readonly DependencyProperty ProgramProperty = Register<string?>(nameof(Program), null);
    public static readonly DependencyProperty IsDetailedProperty = Register(nameof(IsDetailed), false);
    public static readonly DependencyProperty CoreProperty = Register(nameof(Core), JournalPanel.AllCores);
    public static readonly DependencyProperty TotalBrushProperty = Register<Brush>(nameof(TotalBrush), Brushes.Gray);
    public static readonly DependencyProperty ProgramBrushProperty = Register<Brush>(nameof(ProgramBrush), Brushes.Blue);
    public static readonly DependencyProperty FirstBrushProperty = Register<Brush>(nameof(FirstBrush), Brushes.Blue);
    public static readonly DependencyProperty SecondBrushProperty = Register<Brush>(nameof(SecondBrush), Brushes.Orange);

    public static readonly DependencyProperty MomentProperty = DependencyProperty.Register(
        nameof(Moment), typeof(DateTime?), typeof(JournalChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (chart, _) => ((JournalChart)chart).DrawPointer()));

    private List<Plot> plots = [];
    private List<Rect> areas = [];

    // Las gráficas pequeñas de los núcleos. Si hay, no hay otras.
    private List<Rect> cells = [];
    private Point? pressed;
    private Point? hovered;

    /// <summary>El usuario ha marcado un tramo: principio y final, en UTC.</summary>
    public event Action<DateTime, DateTime>? RangeSelected;

    /// <summary>Ha pulsado la gráfica pequeña de un núcleo.</summary>
    public event Action<int>? CoreSelected;

    /// <summary>Girar la rueda con Ctrl: el momento bajo el ratón y si se acerca.</summary>
    public event Action<DateTime, bool>? ZoomRequested;

    private sealed record Series(string Label, Brush Brush, Parts Parts, bool IsFilled = false);

    /// <param name="ReadNote">Lo que dice la nota al pasar el ratón por una muestra.</param>
    private sealed record Plot(string Title, double Min, double Max, Func<double, string> Format, IReadOnlyList<Series> Series, Func<int, string> ReadNote, bool IsCores = false)
    {
        public JournalChartKind Kind { get; init; }
    }

    public JournalDay? Day
    {
        get => (JournalDay?)GetValue(DayProperty);
        set => SetValue(DayProperty, value);
    }

    public IReadOnlyList<JournalChartKind> Kinds
    {
        get => (IReadOnlyList<JournalChartKind>)GetValue(KindsProperty);
        set => SetValue(KindsProperty, value);
    }

    public string? Program
    {
        get => (string?)GetValue(ProgramProperty);
        set => SetValue(ProgramProperty, value);
    }

    /// <summary>Un solo elemento a la vista: sus medidas van en gráficas separadas y más altas.</summary>
    public bool IsDetailed
    {
        get => (bool)GetValue(IsDetailedProperty);
        set => SetValue(IsDetailedProperty, value);
    }

    /// <summary>Núcleo que se ve en grande, o <see cref="JournalPanel.AllCores"/>.</summary>
    public int Core
    {
        get => (int)GetValue(CoreProperty);
        set => SetValue(CoreProperty, value);
    }

    public DateTime? Moment
    {
        get => (DateTime?)GetValue(MomentProperty);
        set => SetValue(MomentProperty, value);
    }

    public Brush TotalBrush
    {
        get => (Brush)GetValue(TotalBrushProperty);
        set => SetValue(TotalBrushProperty, value);
    }

    public Brush ProgramBrush
    {
        get => (Brush)GetValue(ProgramBrushProperty);
        set => SetValue(ProgramBrushProperty, value);
    }

    /// <summary>Lo que entra: leer del disco y descargar. También, los núcleos.</summary>
    public Brush FirstBrush
    {
        get => (Brush)GetValue(FirstBrushProperty);
        set => SetValue(FirstBrushProperty, value);
    }

    /// <summary>Lo que sale: escribir y subir.</summary>
    public Brush SecondBrush
    {
        get => (Brush)GetValue(SecondBrushProperty);
        set => SetValue(SecondBrushProperty, value);
    }

    // Hasta de 2 en 2 segundos, porque hay una muestra por segundo.
    protected override IReadOnlyList<double> Steps { get; } = [2 / 60d, 5 / 60d, 10 / 60d, 0.5, 1, 5, 15, 30, 60, 120, 180, 360];

    private bool ShowsCells => IsDetailed && Core == JournalPanel.AllCores && Kinds is [JournalChartKind.Cores];

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        return new(width, Day is not { } day ? 0
            : ShowsCells ? Heading + (GetRows(day.Cores, GetColumns(day.Cores, width)) * (Heading + MinCellHeight + CellGap))
            : GetMinHeights(day).Sum(height => height + Extra));
    }

    protected override void OnRender(DrawingContext context)
    {
        // El fondo recoge el ratón en todo el hueco.
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        (plots, areas, cells) = ([], [], []);
        if (Day is { Times.Count: > 0 } day && End > Start)
        {
            if (ShowsCells)
            {
                DrawCells(context, day);
            }
            else
            {
                plots = [.. Kinds.SelectMany(kind => Create(day, kind).Select(plot => plot with { Kind = kind }))];
                areas = Arrange(GetMinHeights(day));
                for (var index = 0; index < plots.Count; index++)
                {
                    Draw(context, plots[index], areas[index]);
                }
            }
        }

        DrawPointer();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        hovered = e.GetPosition(this);
        DrawPointer();
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        hovered = null;
        DrawPointer();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        pressed = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var (start, end) = (pressed, e.GetPosition(this));
        pressed = null;
        ReleaseMouseCapture();
        if (start is { } point && Day is { Times.Count: > 0 } day)
        {
            var cell = FindCell(point);
            if (cells.Count > 0 && cell < 0)
            {
                // Entre dos gráficas pequeñas no hay ningún momento que elegir.
            }
            else if (Math.Abs(end.X - point.X) >= DragWidth)
            {
                var (first, last) = (Clamp(point, cell), Clamp(end, cell));
                RangeSelected?.Invoke(first < last ? first : last, first < last ? last : first);
            }
            else if (cell >= 0)
            {
                CoreSelected?.Invoke(cell);
            }
            else if (cells.Count == 0 && GetTime(end) is { } time)
            {
                SetCurrentValue(MomentProperty, day.Times[day.FindNearest(time)]);
            }
        }

        e.Handled = true;
        DrawPointer();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        pressed = null;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Sin Ctrl, la rueda desplaza las gráficas, como en cualquier lista.
        if (Keyboard.Modifiers == ModifierKeys.Control && FindTime(e.GetPosition(this)) is { } time)
        {
            ZoomRequested?.Invoke(time, e.Delta > 0);
            e.Handled = true;
        }

        base.OnMouseWheel(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Day is { Times.Count: > 0 } day && End > Start && e.Key is Key.Left or Key.Right or Key.Home or Key.End)
        {
            var (from, to) = day.Find(Start, End);
            var last = Math.Max(from, to - 1);

            // De píxel en píxel o, de cerca, de muestra en muestra.
            var step = Math.Max(1, (int)((to - from) / PlotWidth));
            var current = Moment is { } time ? day.FindNearest(time) : last;
            var next = e.Key switch
            {
                Key.Left => Moment is null ? last : current - step,
                Key.Right => Moment is null ? last : current + step,
                Key.Home => from,
                _ => last,
            };
            SetCurrentValue(MomentProperty, day.Times[Math.Clamp(next, from, last)]);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void DrawPointer(DrawingContext context)
    {
        if (Day is not { Times.Count: > 0 } day)
        {
            return;
        }

        if (cells.Count > 0)
        {
            DrawCellPointer(context, day);
            return;
        }

        if (plots.Count == 0)
        {
            return;
        }

        if (pressed is { } start && hovered is { } end && Math.Abs(end.X - start.X) >= DragWidth)
        {
            var (first, last) = (Clamp(start), Clamp(end));
            context.PushOpacity(0.2);
            context.DrawRectangle(ProgramBrush, null, new Rect(new Point(GetX(first), 0), new Point(GetX(last), ActualHeight)));
            context.Pop();
            DrawNote(context, last, $"{JournalReport.Range(first < last ? first : last, first < last ? last : first)}\n{JournalReport.Duration((last - first).Duration())}", TextBrush, end.Y);
            return;
        }

        if (Moment is { } moment && moment >= Start && moment <= End)
        {
            DrawMarker(context, moment, 2);
        }

        if (hovered is { } point && GetTime(point) is { } time && day.Times[day.FindNearest(time)] is var nearest && nearest >= Start && nearest <= End)
        {
            DrawMarker(context, nearest, 1);
            var plot = plots[Math.Max(0, areas.FindLastIndex(area => point.Y >= area.Top - Heading))];
            DrawNote(context, nearest, $"{nearest.ToLocalTime():HH:mm:ss}\n{plot.ReadNote(day.FindNearest(time))}{DescribeTop(day, plot.Kind, day.FindNearest(time))}", TextBrush, point.Y + 16);
        }
    }

    // Quién lo hacía en ese momento: los nombres los pone cada programa, y ya vienen limpios.
    private static string DescribeTop(JournalDay day, JournalChartKind kind, int index) =>
        kind is JournalChartKind.Temperatures or JournalChartKind.Cores || JournalRows.DescribeTop(day, kind, index, 3) is not { Length: > 0 } top ? ""
            : JournalRows.KindOf(day, kind) == kind ? $"\n—\n{top}" : "";

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(JournalChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private static IReadOnlyList<Series> One(Brush brush, Parts parts) => [new("", brush, parts, IsFilled: true)];

    private static double Highest(IEnumerable<Series> series) => series.SelectMany(item => item.Parts).SelectMany(part => part).Select(point => point.Max).DefaultIfEmpty().Max();

    // Cuántas salen no depende del tramo, para que no bailen al ampliar.
    private List<double> GetMinHeights(JournalDay day)
    {
        var height = IsDetailed ? MinDetailedPlot : MinPlot;
        return [.. Kinds.SelectMany(kind => kind switch
        {
            JournalChartKind.Cores when !IsDetailed => [Math.Clamp(day.Cores * CoreRow, MinPlot, MaxCores)],
            JournalChartKind.Paging => Enumerable.Repeat(height, (day.Header.PageTotal > 0 ? 1 : 0) + (!day.HasDetails ? 1 : IsDetailed ? 3 : 1)),
            JournalChartKind.Temperatures => Enumerable.Repeat(height, day.Sensors.Count),
            JournalChartKind.Cores => [height],
            _ => Enumerable.Repeat(height, IsDetailed ? 2 : 1),
        })];
    }

    /// <summary>Una debajo de otra. Lo que sobra se reparte a partes iguales.</summary>
    private List<Rect> Arrange(List<double> heights)
    {
        var spare = Math.Max(0, ActualHeight - heights.Sum(height => height + Extra)) / Math.Max(1, heights.Count);
        var top = 0.0;
        var result = new List<Rect>();
        foreach (var height in heights)
        {
            result.Add(new(Left, top + Heading, PlotWidth, height + spare));
            top += height + spare + Extra;
        }

        return result;
    }

    private static int GetColumns(int cores, double width) => Math.Clamp((int)((width - Right) / (MinCellWidth + CellGap)), 1, Math.Max(1, cores));

    private static int GetRows(int cores, int columns) => (cores + columns - 1) / columns;

    private int FindCell(Point point) => cells.FindIndex(cell => new Rect(cell.X, cell.Y - Heading, cell.Width, cell.Height + Heading).Contains(point));

    /// <summary>Momento que hay debajo de un punto, también en las gráficas pequeñas.</summary>
    private DateTime? FindTime(Point point) => cells.Count == 0 ? GetTime(point) : FindCell(point) is >= 0 and var cell ? Clamp(point, cell) : null;

    /// <param name="cell">Gráfica pequeña en la que se mide, o -1.</param>
    private DateTime Clamp(Point point, int cell = -1)
    {
        var (left, width) = cell < 0 ? (Left, PlotWidth) : (cells[cell].Left, cells[cell].Width);
        return Start + TimeSpan.FromTicks((long)((End - Start).Ticks * Math.Clamp((point.X - left) / width, 0, 1)));
    }

    // Todas con la misma escala, para comparar de un vistazo.
    private void DrawCells(DrawingContext context, JournalDay day)
    {
        var columns = GetColumns(day.Cores, ActualWidth);
        var rows = Math.Max(1, GetRows(day.Cores, columns));
        var (width, height) = (((ActualWidth - Right) / columns) - CellGap, Math.Max(MinCellHeight, ((ActualHeight - Heading) / rows) - Heading - CellGap));
        var title = CreateText(Tr("Cada gráfica va de 0 a 100 %. A la derecha, la media. Pulsa una para verla en grande."));
        title.MaxTextWidth = Math.Max(1, ActualWidth - Right - 6);
        title.MaxLineCount = 1;
        title.Trimming = TextTrimming.CharacterEllipsis;
        context.DrawText(title, new Point(6, 0));
        var grid = CreatePen(GridBrush, 1);
        for (var core = 0; core < day.Cores; core++)
        {
            var area = new Rect(6 + (core % columns * (width + CellGap)), Heading + (core / columns * (height + Heading + CellGap)) + Heading, Math.Max(1, width), height);
            cells.Add(area);
            var parts = day.ReduceCore(core, Start, End, Math.Max(1, (int)area.Width));
            context.DrawText(CreateText(JournalReport.CoreName(core), FontWeights.SemiBold), new Point(area.Left, area.Top - Heading + 2));
            var points = parts.SelectMany(part => part).ToList();
            var average = CreateText(points.Count == 0 ? "—" : ResourceReport.Percent(points.Average(point => point.Average)));
            context.DrawText(average, new Point(area.Right - average.Width, area.Top - Heading + 2));
            foreach (var share in (double[])[0, 0.5, 1])
            {
                var y = Math.Round(area.Bottom - (share * area.Height)) + 0.5;
                context.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
            }

            DrawParts(context, area, new("", FirstBrush, parts, IsFilled: true), 0, 100);
        }
    }

    private void DrawCellPointer(DrawingContext context, JournalDay day)
    {
        if (pressed is { } start && hovered is { } end && Math.Abs(end.X - start.X) >= DragWidth && FindCell(start) is >= 0 and var from)
        {
            var (first, last) = (Clamp(start, from), Clamp(end, from));
            context.PushOpacity(0.2);
            context.DrawRectangle(ProgramBrush, null, new Rect(new Point(GetX(first, cells[from]), cells[from].Top), new Point(GetX(last, cells[from]), cells[from].Bottom)));
            context.Pop();
            DrawNote(context, GetX(last, cells[from]), $"{JournalReport.Range(first < last ? first : last, first < last ? last : first)}\n{JournalReport.Duration((last - first).Duration())}", TextBrush, end.Y);
            return;
        }

        void Mark(DateTime time, double width)
        {
            foreach (var cell in cells)
            {
                var x = Math.Round(GetX(time, cell)) + 0.5;
                context.DrawLine(CreatePen(TextBrush, width), new Point(x, cell.Top), new Point(x, cell.Bottom));
            }
        }

        if (Moment is { } moment && moment >= Start && moment <= End)
        {
            Mark(moment, 2);
        }

        if (hovered is { } point && FindCell(point) is >= 0 and var core && day.FindNearest(Clamp(point, core)) is var index && day.Times[index] is var nearest && nearest >= Start && nearest <= End)
        {
            // En todos a la vez, para comparar el mismo momento.
            Mark(nearest, 1);
            DrawNote(context, GetX(nearest, cells[core]), $"{JournalReport.CoreName(core)}: {day.GetCore(core, index)} %\n{nearest.ToLocalTime():HH:mm:ss}", TextBrush, point.Y + 16);
        }
    }

    private double GetX(DateTime time, Rect area) => area.Left + ((time - Start) / (End - Start) * area.Width);

    private IEnumerable<Plot> Create(JournalDay day, JournalChartKind kind)
    {
        var points = Math.Max(1, (int)PlotWidth);
        Parts Get(JournalMetric metric) => day.Reduce(metric, Start, End, points);
        var showsDisk = Program is not null && IsDetailed && day.HasDetails && kind is JournalChartKind.Disk or JournalChartKind.Paging;
        var disk = !showsDisk ? default : day.ReduceDisk(Program!, Start, End, points);
        var program = Program is null || kind is not (JournalChartKind.Cpu or JournalChartKind.Memory) ? default : day.ReduceProgram(Program, Start, End, points);
        switch (kind)
        {
            case JournalChartKind.Cpu:
                yield return new(
                    Tr("Procesador (CPU)"), 0, 100, value => $"{value:0} %",
                    [new(Tr("Todo el equipo"), TotalBrush, day.ReduceCpu(Start, End, points), IsFilled: true), .. Program is null ? [] : new Series[] { new(Program, ProgramBrush, program.Cpu) }],
                    DescribeCpu);
                if (IsDetailed)
                {
                    yield return new(
                        Tr("Procesador (CPU) · Quién lo usa"), 0, 100, value => $"{value:0} %",
                        [new(Tr("Usuario: los programas"), FirstBrush, Get(JournalMetric.User)), new(Tr("Sistema: Windows y sus controladores"), SecondBrush, Get(JournalMetric.System))],
                        DescribeCpu);
                }

                string DescribeCpu(int index) => Tr($"CPU {ResourceReport.Percent(day.Get(JournalMetric.User, index) + day.Get(JournalMetric.System, index))}\nUsuario {ResourceReport.Percent(day.Get(JournalMetric.User, index))}\nSistema {ResourceReport.Percent(day.Get(JournalMetric.System, index))}");
                break;
            case JournalChartKind.Cores when IsDetailed && Core >= 0 && Core < day.Cores:
                var core = Core;
                yield return new(
                    Tr($"Procesador (CPU) · {JournalReport.CoreName(core)}"), 0, 100, value => $"{value:0} %", One(FirstBrush, day.ReduceCore(core, Start, End, points)),
                    index => $"{JournalReport.CoreName(core)}: {day.GetCore(core, index)} %");
                break;
            case JournalChartKind.Cores:
                yield return new(
                    Tr("Núcleos del procesador (CPU) · Una fila por núcleo: más color, más trabajo"), 0, day.Cores, _ => "", [],
                    index => Tr($"Núcleos por encima del 80 %: {Enumerable.Range(0, day.Cores).Count(core => day.GetCore(core, index) > 80)} de {day.Cores}\nEl que más: {(day.Cores == 0 ? 0 : Enumerable.Range(0, day.Cores).Max(core => day.GetCore(core, index)))} %"),
                    IsCores: true);
                break;
            case JournalChartKind.Memory:
                yield return new(
                    Tr("Memoria RAM en uso"), 0, Math.Max(1, day.Header.TotalMemory), ResourceReport.Size,
                    [new(Tr("Todo el equipo"), TotalBrush, Get(JournalMetric.MemoryUsed), IsFilled: true), .. Program is null ? [] : new Series[] { new(Program, ProgramBrush, program.Memory) }],
                    DescribeMemory);
                if (IsDetailed)
                {
                    var cache = One(FirstBrush, Get(JournalMetric.MemoryCache));
                    yield return new(Tr("Memoria RAM usada como caché · Windows la suelta si hace falta"), 0, Math.Max(1, day.Header.TotalMemory), ResourceReport.Size, cache, DescribeMemory);
                }

                string DescribeMemory(int index) => Tr($"Memoria RAM en uso {ResourceReport.Size(day.Get(JournalMetric.MemoryUsed, index))}\nCaché {ResourceReport.Size(day.Get(JournalMetric.MemoryCache, index))}");
                break;
            case JournalChartKind.Paging:
                if (day.HasDetails)
                {
                    // Bytes, separando lo que entra en la RAM de lo que sale.
                    Series[] pages = [new(Tr("Leído del disco a la RAM"), FirstBrush, Get(JournalMetric.PagedIn)), new(Tr("Escrito de la RAM al disco"), SecondBrush, Get(JournalMetric.PagedOut))];
                    foreach (var (title, series) in Split(Tr("Paginación"), pages))
                    {
                        yield return new(title, 0, GetDiskScale(series), FormatDisk, series, DescribePages);
                    }

                    string DescribePages(int index) => float.IsNaN(day.Get(JournalMetric.PagedIn, index)) ? Tr("Sin dato")
                        : Tr($"Leído {JournalReport.DiskRate(day.Get(JournalMetric.PagedIn, index))}\nEscrito {JournalReport.DiskRate(day.Get(JournalMetric.PagedOut, index))}");
                }

                if (IsDetailed || !day.HasDetails)
                {
                    Series[] reads = [.. Whole(Get(JournalMetric.PageReads), disk.PageReads, TotalBrush)];
                    yield return new(
                        Tr("Lecturas del disco de lo que no está en la RAM, por segundo"), 0, TrafficReport.RoundUp(Math.Max(10, Highest(reads))), value => value.ToString("N0", Languages.Current.Culture), reads,
                        index => Tr($"{day.Get(JournalMetric.PageReads, index):N0} lecturas por segundo\nAbrir un programa también cuenta"));
                }

                if (day.Header.PageTotal > 0)
                {
                    yield return new(
                        Tr("Memoria paginada en disco · Lo guardado"), 0, day.Header.PageTotal, ResourceReport.Size, One(TotalBrush, Get(JournalMetric.PageUsed)),
                        index => Tr($"Guardado en el archivo de paginación {ResourceReport.Size(day.Get(JournalMetric.PageUsed, index))}"));
                }

                break;
            case JournalChartKind.Disk:
                Series[] rates = [new(Tr("Lectura"), FirstBrush, Get(JournalMetric.DiskRead)), new(Tr("Escritura"), SecondBrush, Get(JournalMetric.DiskWritten))];
                foreach (var (title, series) in Split(Tr("Disco"), rates, disk.Read, disk.Written))
                {
                    yield return new(
                        title, 0, GetDiskScale(series), FormatDisk, series,
                        index => Tr($"Lectura {JournalReport.DiskRate(day.Get(JournalMetric.DiskRead, index))}\nEscritura {JournalReport.DiskRate(day.Get(JournalMetric.DiskWritten, index))}"));
                }

                break;
            case JournalChartKind.Network:
                const double Megabit = 125_000;
                Series[] network = [new(Tr("Descarga"), FirstBrush, Get(JournalMetric.Received)), new(Tr("Subida"), SecondBrush, Get(JournalMetric.Sent))];
                var (down, up) = Program is null || !IsDetailed || !day.HasNetwork ? default : day.ReduceNetwork(Program, Start, End, points);
                foreach (var (title, series) in Split(Tr("Red"), network, down, up))
                {
                    yield return new(
                        title, 0, TrafficReport.RoundUp(Math.Max(1, Highest(series) / Megabit)) * Megabit, TrafficReport.Rate, series,
                        index => Tr($"Descarga {TrafficReport.Rate(day.Get(JournalMetric.Received, index))}\nSubida {TrafficReport.Rate(day.Get(JournalMetric.Sent, index))}"));
                }

                break;
            default:
                foreach (var sensor in day.Sensors)
                {
                    Series[] values = [new("", TotalBrush, day.ReduceTemperature(sensor, Start, End, points))];
                    var (min, max) = TemperatureReport.GetScale([.. values[0].Parts.SelectMany(part => part).SelectMany(point => new SeriesPoint[] { new(point.Time, point.Average), new(point.Time, point.Max) })]);
                    yield return new(
                        Tr($"Temperatura · {sensor}"), min, max, value => $"{value:0} °C", values,
                        index => day.GetTemperature(sensor, index) is var value && float.IsNaN(value) ? Tr("Sin dato") : TemperatureReport.Degrees(value));
                }

                break;
        }
    }

    // En su pestaña, cada medida con su propia escala: junto a una descarga grande, la subida no se vería.
    private IEnumerable<(string Title, IReadOnlyList<Series> Series)> Split(string title, Series[] series, params Parts?[] program) =>
        IsDetailed ? series.Select((item, index) => ($"{title} · {item.Label}", (IReadOnlyList<Series>)[.. Whole(item.Parts, program.ElementAtOrDefault(index), item.Brush)])) : [(title, series)];

    // Con un programa elegido, el total pasa a gris, como en el procesador, para que destaque el suyo.
    private IEnumerable<Series> Whole(Parts total, Parts? program, Brush brush) =>
        program is null || Program is null ? One(brush, total)
            : [new(Tr("Todo el equipo"), TotalBrush, total, IsFilled: true), new(Program, ProgramBrush, program)];

    private static double GetDiskScale(IEnumerable<Series> series) => TrafficReport.RoundUp(Math.Max(1, Highest(series) / (1 << 20))) * (1 << 20);

    private static string FormatDisk(double value) => value < 1 << 20 && value > 0 ? $"{value / (1 << 20):0.0} MB/s" : $"{value / (1 << 20):0} MB/s";

    private void Draw(DrawingContext context, Plot plot, Rect area)
    {
        var title = CreateText(plot.Title, FontWeights.SemiBold);
        title.MaxTextWidth = Math.Max(1, ActualWidth - Left - Right);
        title.MaxLineCount = 1;
        title.Trimming = TextTrimming.CharacterEllipsis;
        context.DrawText(title, new Point(area.Left, area.Top - Heading));
        if (plot.IsCores)
        {
            DrawCores(context, area);
            DrawTimes(context, [area]);
            return;
        }

        DrawTimes(context, [area]);
        DrawScale(context, area, plot.Min, plot.Max, plot.Format);
        var x = area.Left + title.Width + 16;
        foreach (var series in plot.Series)
        {
            if (series.Label.Length > 0)
            {
                x = DrawLegend(context, x, area.Top - Heading, series.Label, series.Brush);
            }

            DrawParts(context, area, series, plot.Min, plot.Max);
        }
    }

    private void DrawParts(DrawingContext context, Rect area, Series series, double min, double max)
    {
        Point Place(DateTime time, double value) => new(GetX(time, area), area.Bottom - (Math.Clamp((value - min) / (max - min), 0, 1) * area.Height));
        var hasDots = Day is { } day && area.Width * (day.Header.Interval / (End - Start)) >= DotGap;
        context.PushClip(new RectangleGeometry(new Rect(area.Left, area.Top - 3, area.Width, area.Height + 6)));
        foreach (var part in series.Parts)
        {
            List<Point> averages = [.. part.Select(point => Place(point.Time, point.Average))];
            if (series.IsFilled)
            {
                context.PushOpacity(0.3);
                context.DrawGeometry(series.Brush, null, Trace([new(averages[0].X, area.Bottom), .. averages, new(averages[^1].X, area.Bottom)], isFilled: true));
                context.Pop();
            }

            // De cerca, la media y el máximo son lo mismo.
            if (part.Any(point => point.Max > point.Average))
            {
                context.PushOpacity(0.55);
                DrawLine(context, [.. part.Select(point => Place(point.Time, point.Max))], series.Brush, 1);
                context.Pop();
            }

            DrawLine(context, averages, series.Brush, 1.5);
            if (hasDots)
            {
                foreach (var point in averages)
                {
                    context.DrawEllipse(series.Brush, null, point, 2.5, 2.5);
                }
            }
        }

        context.Pop();
    }

    // Una imagen de un punto por celda, que Windows estira: dibujar miles de rectángulos sería lento.
    private void DrawCores(DrawingContext context, Rect area)
    {
        if (Day is not { Cores: > 0 } day)
        {
            return;
        }

        var width = Math.Max(1, (int)PlotWidth);
        var (sums, counts) = (new int[width * day.Cores], new int[width]);
        var (from, to) = day.Find(Start, End);
        var ticks = Math.Max(1, (End - Start).Ticks);
        for (var index = from; index < to; index++)
        {
            // Cada muestra vale hasta la siguiente: de cerca ocupa muchos píxeles.
            var first = (int)((day.Times[index] - Start).Ticks * (double)width / ticks);
            var next = index + 1 < day.Times.Count && day.Times[index + 1] - day.Times[index] <= day.MaxGap ? day.Times[index + 1] : day.Times[index] + day.Header.Interval;
            var last = Math.Max(first + 1, (int)((next - Start).Ticks * (double)width / ticks));
            for (var x = Math.Max(0, first); x < Math.Min(width, last); x++)
            {
                counts[x]++;
                for (var core = 0; core < day.Cores; core++)
                {
                    sums[(core * width) + x] += day.GetCore(core, index);
                }
            }
        }

        var (low, high, none) = (ToColor(GridBrush), ToColor(FirstBrush), ToColor(Background));
        var pixels = new int[width * day.Cores];
        for (var pixel = 0; pixel < pixels.Length; pixel++)
        {
            var count = counts[pixel % width];

            // Con la raíz, un núcleo al 10 % ya se distingue de uno parado.
            pixels[pixel] = count == 0 ? Pack(none, none, 0) : Pack(low, high, MathF.Sqrt(sums[pixel] / (100f * count)));
        }

        var image = BitmapSource.Create(width, day.Cores, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        group.Children.Add(new ImageDrawing(image, area));
        context.DrawDrawing(group);

        // Una línea entre núcleos y su número, los que quepan.
        var row = area.Height / day.Cores;
        var line = CreatePen(Background, 1);
        for (var core = 1; row >= 4 && core < day.Cores; core++)
        {
            var y = Math.Round(area.Top + (core * row)) + 0.5;
            context.DrawLine(line, new Point(area.Left, y), new Point(area.Right, y));
        }

        var step = Math.Max(1, (int)Math.Ceiling(16 / row));
        for (var core = 0; core < day.Cores; core += step)
        {
            var label = CreateText((core + 1).ToString(Languages.Current.Culture));
            context.DrawText(label, new Point(area.Left - label.Width - 6, area.Top + ((core + 0.5) * row) - (label.Height / 2)));
        }
    }

    private static Color ToColor(Brush brush) => (brush as SolidColorBrush)?.Color ?? Colors.Gray;

    private static int Pack(Color low, Color high, float share)
    {
        int Mix(byte first, byte second) => (int)(first + ((second - first) * Math.Clamp(share, 0, 1)));
        return (Mix(low.R, high.R) << 16) | (Mix(low.G, high.G) << 8) | Mix(low.B, high.B);
    }

    private void DrawMarker(DrawingContext context, DateTime time, double width)
    {
        var x = Math.Round(GetX(time)) + 0.5;
        var line = CreatePen(TextBrush, width);
        for (var index = 0; index < plots.Count; index++)
        {
            var area = areas[index];
            context.DrawLine(line, new Point(x, area.Top), new Point(x, area.Bottom));
        }
    }
}
