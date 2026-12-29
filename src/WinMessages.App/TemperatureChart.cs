using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Temperatura de un componente a lo largo del tiempo, con el límite de su fabricante si entra en la escala.</summary>
public sealed class TemperatureChart : TimeChart
{
    public static readonly DependencyProperty PointsProperty = Register<IReadOnlyList<SeriesPoint>>(nameof(Points), []);
    public static readonly DependencyProperty LimitProperty = Register<double?>(nameof(Limit), null);
    public static readonly DependencyProperty MaxGapProperty = Register(nameof(MaxGap), ResourceSample.MaxGap);
    public static readonly DependencyProperty LineBrushProperty = Register<Brush>(nameof(LineBrush), Brushes.Blue);
    public static readonly DependencyProperty LimitBrushProperty = Register<Brush>(nameof(LimitBrush), Brushes.Red);

    // El momento, y no su posición: los puntos cambian con cada lectura.
    private DateTime? shown;
    private (double Min, double Max) scale = (0, 100);

    public IReadOnlyList<SeriesPoint> Points
    {
        get => (IReadOnlyList<SeriesPoint>)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double? Limit
    {
        get => (double?)GetValue(LimitProperty);
        set => SetValue(LimitProperty, value);
    }

    /// <summary>Más separadas, dos lecturas no se unen: no se sabe qué pasó entre medias.</summary>
    public TimeSpan MaxGap
    {
        get => (TimeSpan)GetValue(MaxGapProperty);
        set => SetValue(MaxGapProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush LimitBrush
    {
        get => (Brush)GetValue(LimitBrushProperty);
        set => SetValue(LimitBrushProperty, value);
    }

    private Rect Area => new(Left, Heading, PlotWidth, Math.Max(1, ActualHeight - Heading - Bottom));

    protected override void OnRender(DrawingContext context)
    {
        // El fondo recoge el ratón en todo el hueco.
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        if (Points.Count > 0 && End > Start)
        {
            var (min, max) = scale = TemperatureReport.GetScale(Points);
            DrawTimes(context, [Area]);
            DrawScale(context, Area, min, max, value => $"{value:0} °C");
            var x = DrawLegend(context, Left, 0, Tr("Temperatura"), LineBrush);
            if (Limit is { } limit && limit >= min && limit <= max)
            {
                DrawLegend(context, x, 0, Tr("Límite del fabricante"), LimitBrush);
                var y = GetY(limit);
                context.DrawLine(CreatePen(LimitBrush, 1.5), new Point(Area.Left, y), new Point(Area.Right, y));
            }

            foreach (var part in ResourceSeries.Create(Points, MaxGap, PointStep))
            {
                DrawLine(context, [.. part.Select(point => new Point(GetX(point.Time), GetY(point.Value)))], LineBrush, 2);
            }
        }

        DrawPointer();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Show(GetTime(e.GetPosition(this)) is { } time && ResourceSeries.FindNearest(Points, time) is >= 0 and var index ? Points[index].Time : null);
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        Show(null);
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var last = Points.Count - 1;
        var current = shown is { } time ? ResourceSeries.FindNearest(Points, time) : -1;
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
            Show(Points[index].Time);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        shown = null;
        base.OnLostKeyboardFocus(e);
    }

    protected override void DrawPointer(DrawingContext context)
    {
        if (shown is not { } time || ResourceSeries.FindNearest(Points, time) is not (>= 0 and var index))
        {
            return;
        }

        var point = Points[index];
        var x = Math.Round(GetX(point.Time)) + 0.5;
        context.DrawLine(CreatePen(TextBrush, 1), new Point(x, Area.Top), new Point(x, Area.Bottom));
        context.DrawEllipse(LineBrush, CreatePen(Background, 2), new Point(x, GetY(point.Value)), 4, 4);
        DrawNote(context, point.Time, $"{TemperatureReport.Degrees(point.Value)}\n{point.Time.ToLocalTime():ddd d, HH:mm:ss}", TextBrush);
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(TemperatureChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private double GetY(double value) => Area.Bottom - (Math.Clamp((value - scale.Min) / (scale.Max - scale.Min), 0, 1) * Area.Height);

    private void Show(DateTime? time)
    {
        if (time != shown)
        {
            shown = time;
            DrawPointer();
        }
    }
}
