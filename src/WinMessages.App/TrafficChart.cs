using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Dos gráficas de barras, de descarga y de subida o de escritura y lectura, con el mismo tiempo debajo. En gris, todo; en azul, el programa elegido.
/// Con el ratón o con las flechas se elige un tramo.
/// </summary>
public sealed class TrafficChart : TimeChart
{
    private const double Gap = 10;

    public static readonly DependencyProperty SlicesProperty = Register<IReadOnlyList<TrafficSlice>>(nameof(Slices), []);
    public static readonly DependencyProperty DetailsProperty = Register<IReadOnlyList<TrafficSlice>>(nameof(Details), []);
    public static readonly DependencyProperty ProgramProperty = Register<string?>(nameof(Program), null);
    public static readonly DependencyProperty ShowsRateProperty = Register(nameof(ShowsRate), false);
    public static readonly DependencyProperty IsDiskProperty = Register(nameof(IsDisk), false);
    public static readonly DependencyProperty TotalBrushProperty = Register<Brush>(nameof(TotalBrush), Brushes.Gray);
    public static readonly DependencyProperty ProgramBrushProperty = Register<Brush>(nameof(ProgramBrush), Brushes.Blue);

    public static readonly DependencyProperty MomentProperty = DependencyProperty.Register(
        nameof(Moment), typeof(TrafficSlice), typeof(TrafficChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (chart, _) => ((TrafficChart)chart).DrawPointer()));

    // El momento, y no su posición: en vivo los tramos cambian cada poco.
    private DateTime? hovered;

    /// <summary>Lo que se dibuja, por orden.</summary>
    public IReadOnlyList<TrafficSlice> Slices
    {
        get => (IReadOnlyList<TrafficSlice>)GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    /// <summary>Los tramos con el reparto por programas, que son los que se eligen.</summary>
    public IReadOnlyList<TrafficSlice> Details
    {
        get => (IReadOnlyList<TrafficSlice>)GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }

    public string? Program
    {
        get => (string?)GetValue(ProgramProperty);
        set => SetValue(ProgramProperty, value);
    }

    /// <summary>La altura es la velocidad, y no la cantidad.</summary>
    public bool ShowsRate
    {
        get => (bool)GetValue(ShowsRateProperty);
        set => SetValue(ShowsRateProperty, value);
    }

    /// <summary>Es el uso del disco: arriba lo escrito, que son los bytes enviados, y debajo lo leído.</summary>
    public bool IsDisk
    {
        get => (bool)GetValue(IsDiskProperty);
        set => SetValue(IsDiskProperty, value);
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

    public TrafficSlice? Moment
    {
        get => (TrafficSlice?)GetValue(MomentProperty);
        set => SetValue(MomentProperty, value);
    }

    // En una ventana muy baja solo cabe una.
    private bool ShowsSecond => ActualHeight >= 150;

    private double PlotHeight => Math.Max(1, ShowsSecond ? (ActualHeight - Bottom - Gap - (2 * Heading)) / 2 : ActualHeight - Bottom - Heading);

    private Rect FirstArea => new(Left, Heading, PlotWidth, PlotHeight);

    private Rect SecondArea => new(Left, (2 * Heading) + Gap + PlotHeight, PlotWidth, PlotHeight);

    private Rect[] Areas => ShowsSecond ? [FirstArea, SecondArea] : [FirstArea];

    protected override void OnRender(DrawingContext context)
    {
        // El fondo recoge el ratón en todo el hueco.
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        if (Slices.Count > 0 && End > Start)
        {
            DrawTimes(context, Areas);
            DrawChart(context, FirstArea, isSent: IsDisk);
            if (ShowsSecond)
            {
                DrawChart(context, SecondArea, isSent: !IsDisk);
            }
        }

        DrawPointer();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Hover(GetTime(e.GetPosition(this)));
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        Hover(null);
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Find(Details, GetTime(e.GetPosition(this))) is { } slice)
        {
            SetCurrentValue(MomentProperty, slice);
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var last = Details.Count - 1;
        var current = -1;
        for (var index = 0; index <= last; index++)
        {
            current = Details[index].Start == Moment?.Start ? index : current;
        }

        int? next = e.Key switch
        {
            Key.Left => current < 0 ? last : Math.Max(0, current - 1),
            Key.Right => current < 0 ? last : Math.Min(last, current + 1),
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (next is { } chosen && last >= 0)
        {
            SetCurrentValue(MomentProperty, Details[chosen]);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void DrawPointer(DrawingContext context)
    {
        if (Moment is { } chosen)
        {
            DrawFrame(context, chosen, 2);
        }

        if (Find(Slices, hovered) is not { } slice)
        {
            return;
        }

        DrawFrame(context, slice, 1);
        if (IsDisk)
        {
            DrawNote(context, slice.Start, DescribeDisk(slice), TotalBrush);
            return;
        }

        var seconds = ShowsRate && slice.Seconds < 60;
        var (start, end) = (slice.Start.ToLocalTime(), slice.End.ToLocalTime());
        var lines = Tr($"{ResourceReport.Day(start)}, {(seconds ? $"{end:HH:mm:ss}" : $"{start:HH:mm} a {end:HH:mm}")}\nDescarga {Describe(slice.Received, slice)}\nSubida {Describe(slice.Sent, slice)}");
        var detail = ShowsRate ? Find(Details, hovered) : slice;
        if (Program is not null && detail is not null)
        {
            var use = Find(detail, Program);
            lines += Tr($"\n{Program}: {Describe(use?.Received ?? 0, detail)} y {Describe(use?.Sent ?? 0, detail)}{(ShowsRate && detail.Seconds > 10 ? Tr(" de media ese minuto") : "")}");
        }

        DrawNote(context, slice.Start, detail is null ? lines : lines + Tr("\nPulsa para ver los programas"), TotalBrush);
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(TrafficChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static TrafficSlice? Find(IReadOnlyList<TrafficSlice> slices, DateTime? time) =>
        time is null ? null : slices.FirstOrDefault(slice => slice.Start <= time && slice.End > time);

    private static ProgramTraffic? Find(TrafficSlice slice, string? program) =>
        slice.Programs.FirstOrDefault(item => item.Name.Equals(program, StringComparison.OrdinalIgnoreCase));

    private string Describe(double bytes, TrafficSlice slice) => IsDisk ? DiskActivityReport.Rate(bytes / slice.Seconds) : ShowsRate ? TrafficReport.Rate(bytes / slice.Seconds) : TrafficReport.Size(bytes);

    private string DescribeDisk(TrafficSlice slice)
    {
        var time = slice.End.ToLocalTime();
        var use = Program is null ? null : Find(slice, Program) ?? new(Program, 0, 0);
        return Tr($"{ResourceReport.Day(time)}, {time:HH:mm:ss}\nEl disco escribe {Describe(slice.Sent, slice)}\nEl disco lee {Describe(slice.Received, slice)}")
            + (use is null ? "" : Tr($"\n{use.Name} pide escribir {Describe(use.Sent, slice)} y leer {Describe(use.Received, slice)}"))
            + Tr("\nPulsa para ver los programas");
    }

    private double GetHeight(double bytes, TrafficSlice slice) => ShowsRate ? bytes / slice.Seconds : bytes;

    private void DrawChart(DrawingContext context, Rect area, bool isSent)
    {
        var title = (IsDisk, isSent) switch
        {
            (true, true) => Tr("Escritura"),
            (true, false) => Tr("Lectura"),
            (false, true) => Tr("Subida"),
            (false, false) => Tr("Descarga"),
        };
        double GetTotal(TrafficSlice slice) => isSent ? slice.Sent : slice.Received;
        double GetUse(TrafficSlice slice) => Find(slice, Program) is { } use ? isSent ? use.Sent : use.Received : 0;

        var heading = CreateText(title, FontWeights.SemiBold);
        context.DrawText(heading, new Point(area.Left, area.Top - Heading));
        var x = DrawLegend(context, area.Left + heading.Width + 16, area.Top - Heading, IsDisk ? Tr("Lo que mueve el disco") : Tr("Todo el equipo"), TotalBrush);
        if (Program is not null)
        {
            DrawLegend(context, x, area.Top - Heading, IsDisk ? Tr($"{Program} (lo que pide)") : Program, ProgramBrush);
        }

        // El tope se redondea en la unidad que se lee: megabits, o MB y GB.
        // Un programa puede pedir más de lo que el disco escribe en ese momento.
        var highest = Slices.Max(slice => GetHeight(IsDisk ? Math.Max(GetTotal(slice), GetUse(slice)) : GetTotal(slice), slice));
        var unit = ShowsRate && !IsDisk ? 1_000_000 / 8.0 : highest >= 1 << 30 ? 1 << 30 : 1 << 20;
        var max = TrafficReport.RoundUp(Math.Max(1, highest / unit)) * unit;
        DrawScale(context, area, 0, max, value => value == 0 ? "0" : ShowsRate && !IsDisk ? TrafficReport.Rate(value).Replace("/s", "", StringComparison.Ordinal) : TrafficReport.Size(value));

        DrawBars(context, area, max, Slices.Select(slice => (slice, GetTotal(slice))), TotalBrush, 0.55);
        if (Program is not null)
        {
            DrawBars(context, area, max, Details.Select(slice => (slice, GetUse(slice))), ProgramBrush, 1);
        }
    }

    // Todas en una sola figura: en vivo hay miles.
    private void DrawBars(DrawingContext context, Rect area, double max, IEnumerable<(TrafficSlice Slice, double Bytes)> bars, Brush brush, double opacity)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var path = geometry.Open())
        {
            foreach (var (slice, bytes) in bars)
            {
                var (left, right) = (Math.Max(area.Left, GetX(slice.Start)), GetX(slice.End));
                right -= right - left > 6 ? 2 : 0;
                var height = Math.Clamp(GetHeight(bytes, slice) / max, 0, 1) * area.Height;
                if (bytes > 0 && right > left)
                {
                    // Lo poco también se tiene que ver.
                    height = Math.Max(1, height);
                    path.BeginFigure(new Point(left, area.Bottom), isFilled: true, isClosed: true);
                    path.PolyLineTo([new(left, area.Bottom - height), new(right, area.Bottom - height), new(right, area.Bottom)], isStroked: false, isSmoothJoin: false);
                }
            }
        }

        geometry.Freeze();
        context.PushOpacity(opacity);
        context.DrawGeometry(brush, null, geometry);
        context.Pop();
    }

    private void DrawFrame(DrawingContext context, TrafficSlice slice, double width)
    {
        var (left, right) = (Math.Max(Left, GetX(slice.Start)), GetX(slice.End));
        if (right < Left)
        {
            return;
        }

        foreach (var area in Areas)
        {
            context.DrawRectangle(null, CreatePen(TextBrush, width), new Rect(left, area.Top, Math.Max(1, right - left), area.Height));
        }
    }

    private void Hover(DateTime? time)
    {
        var before = Find(Slices, hovered);
        hovered = time;
        if (!ReferenceEquals(before, Find(Slices, hovered)))
        {
            DrawPointer();
        }
    }
}
