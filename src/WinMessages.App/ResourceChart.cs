using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Dos gráficas, de CPU y de memoria, con el mismo tiempo debajo. En gris, todo el equipo; en azul, el programa elegido.
/// Con el ratón o con las flechas se elige un momento.
/// </summary>
public sealed class ResourceChart : TimeChart
{
    private const double Gap = 10;

    public static readonly DependencyProperty SamplesProperty = Register<IReadOnlyList<ResourceSample>>(nameof(Samples), []);
    public static readonly DependencyProperty ProgramProperty = Register<string?>(nameof(Program), null);
    public static readonly DependencyProperty TotalBrushProperty = Register<Brush>(nameof(TotalBrush), Brushes.Gray);
    public static readonly DependencyProperty ProgramBrushProperty = Register<Brush>(nameof(ProgramBrush), Brushes.Blue);

    public static readonly DependencyProperty MomentProperty = DependencyProperty.Register(
        nameof(Moment), typeof(ResourceSample), typeof(ResourceChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (chart, _) => ((ResourceChart)chart).DrawPointer()));

    private int hovered = -1;

    public IReadOnlyList<ResourceSample> Samples
    {
        get => (IReadOnlyList<ResourceSample>)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public string? Program
    {
        get => (string?)GetValue(ProgramProperty);
        set => SetValue(ProgramProperty, value);
    }

    public ResourceSample? Moment
    {
        get => (ResourceSample?)GetValue(MomentProperty);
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

    // En una ventana muy baja solo cabe una.
    private bool ShowsMemory => ActualHeight >= 150;

    private double PlotHeight => Math.Max(1, ShowsMemory ? (ActualHeight - Bottom - Gap - (2 * Heading)) / 2 : ActualHeight - Bottom - Heading);

    private Rect CpuArea => new(Left, Heading, PlotWidth, PlotHeight);

    private Rect[] Areas => ShowsMemory ? [CpuArea, MemoryArea] : [CpuArea];

    private Rect MemoryArea => new(Left, (2 * Heading) + Gap + PlotHeight, PlotWidth, PlotHeight);

    // La memoria no cambia entre muestras, salvo que se amplíe el equipo.
    private double TotalMemory => Samples.Count == 0 ? 1 : Samples.Max(sample => sample.TotalMemory);

    protected override void OnRender(DrawingContext context)
    {
        // El fondo recoge el ratón en todo el hueco.
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        if (Samples.Count > 0 && End > Start)
        {
            DrawTimes(context, Areas);
            DrawChart(context, CpuArea, Tr("Procesador (CPU)"), 100, value => $"{value:0} %", sample => sample.Cpu, use => use.Cpu);
            if (ShowsMemory)
            {
                DrawChart(context, MemoryArea, Tr("Memoria RAM"), TotalMemory, ResourceReport.Size, sample => sample.UsedMemory, use => use.Memory);
            }
        }

        DrawPointer();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Hover(FindAt(e.GetPosition(this)));
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        Hover(-1);
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (FindAt(e.GetPosition(this)) is >= 0 and var index)
        {
            SetCurrentValue(MomentProperty, Samples[index]);
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var last = Samples.Count - 1;
        var current = Moment is null ? -1 : ResourceSeries.FindNearest(Samples, Moment.Time);
        int? next = e.Key switch
        {
            Key.Left => current < 0 ? last : Math.Max(0, current - 1),
            Key.Right => current < 0 ? last : Math.Min(last, current + 1),
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (next is { } index && last >= 0)
        {
            SetCurrentValue(MomentProperty, Samples[index]);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(ResourceChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private void DrawChart(
        DrawingContext context, Rect area, string title, double max, Func<double, string> format, Func<ResourceSample, double> getTotal, Func<ProcessUse, double> getUse)
    {
        var heading = CreateText(title, FontWeights.SemiBold);
        context.DrawText(heading, new Point(area.Left, area.Top - Heading));
        DrawLegend(context, area.Left + heading.Width + 16, area.Top - Heading);

        DrawScale(context, area, 0, max, format);
        var step = PointStep;
        Point Place(SeriesPoint point) => new(GetX(point.Time), area.Bottom - (Math.Clamp(point.Value / max, 0, 1) * area.Height));

        foreach (var part in ResourceSeries.Create(Samples, sample => getTotal(sample), step))
        {
            var points = part.Select(Place).ToList();
            var fill = Trace([new(points[0].X, area.Bottom), .. points, new(points[^1].X, area.Bottom)], isFilled: true);
            context.PushOpacity(0.16);
            context.DrawGeometry(TotalBrush, null, fill);
            context.Pop();
            DrawLine(context, points, TotalBrush, Program is null ? 1.5 : 1);
        }

        if (Program is not null)
        {
            foreach (var part in ResourceSeries.Create(Samples, sample => ResourceSeries.Find(sample, Program) is { } use ? getUse(use) : null, step))
            {
                DrawLine(context, [.. part.Select(Place)], ProgramBrush, 2);
            }
        }
    }

    private void DrawLegend(DrawingContext context, double x, double y)
    {
        x = DrawLegend(context, x, y, Tr("Todo el equipo"), TotalBrush);
        if (Program is not null)
        {
            DrawLegend(context, x, y, Program, ProgramBrush);
        }
    }

    protected override void DrawPointer(DrawingContext context)
    {
        if (Moment is { } chosen)
        {
            DrawMarker(context, chosen, 2);
        }

        if (hovered >= 0 && hovered < Samples.Count)
        {
            DrawMarker(context, Samples[hovered], 1);
            DrawNote(context, Samples[hovered]);
        }
    }

    private void DrawMarker(DrawingContext context, ResourceSample sample, double width)
    {
        var x = Math.Round(GetX(sample.Time)) + 0.5;
        var line = CreatePen(TextBrush, width);
        var use = ResourceSeries.Find(sample, Program);
        foreach (var (area, total, own) in ((Rect, double, double?)[])
        [
            (CpuArea, sample.Cpu / 100, use?.Cpu / 100),
            (MemoryArea, sample.UsedMemory / TotalMemory, use?.Memory / TotalMemory),
        ])
        {
            if (!Areas.Contains(area))
            {
                continue;
            }

            context.DrawLine(line, new Point(x, area.Top), new Point(x, area.Bottom));
            context.DrawEllipse(TotalBrush, CreatePen(Background, 2), new Point(x, area.Bottom - (total * area.Height)), 4, 4);
            if (own is { } share)
            {
                context.DrawEllipse(ProgramBrush, CreatePen(Background, 2), new Point(x, area.Bottom - (share * area.Height)), 4, 4);
            }
        }
    }

    private void DrawNote(DrawingContext context, ResourceSample sample)
    {
        var lines = Tr($"{ResourceReport.Time(sample.Time.ToLocalTime())}\nCPU {ResourceReport.Percent(sample.Cpu)}\nMemoria RAM {ResourceReport.Size(sample.UsedMemory)}");
        if (Program is not null)
        {
            lines += ResourceSeries.Find(sample, Program) is { } use
                ? $"\n{Program}: {ResourceReport.Percent(use.Cpu)}, {ResourceReport.Size(use.Memory)}"
                : Tr($"\n{Program}: fuera de los que más usaban");
        }

        DrawNote(context, sample.Time, lines + Tr("\nPulsa para ver los programas"), TotalBrush);
    }

    private void Hover(int index)
    {
        if (index != hovered)
        {
            hovered = index;
            DrawPointer();
        }
    }

    private int FindAt(Point point) => GetTime(point) is { } time ? ResourceSeries.FindNearest(Samples, time) : -1;
}
