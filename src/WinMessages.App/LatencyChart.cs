using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Arriba, lo que tarda en contestar cada equipo, con los tirones marcados; abajo, el tráfico de este PC en los mismos momentos.</summary>
public sealed class LatencyChart : TimeChart
{
    private const double Gap = 10;

    // Más alto, un solo pico aplastaría todo lo demás. El valor de verdad sale al pasar el ratón.
    private const double MaxScale = 300;
    private static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(3);

    public static readonly DependencyProperty SamplesProperty = Register<IReadOnlyList<LatencySample>>(nameof(Samples), []);
    public static readonly DependencyProperty IncidentsProperty = Register<IReadOnlyList<LatencyIncident>>(nameof(Incidents), []);
    public static readonly DependencyProperty SelectedProperty = Register<LatencyIncident?>(nameof(Selected), null);
    public static readonly DependencyProperty RouterBrushProperty = Register<Brush>(nameof(RouterBrush), Brushes.Gray);
    public static readonly DependencyProperty InternetBrushProperty = Register<Brush>(nameof(InternetBrush), Brushes.Blue);
    public static readonly DependencyProperty GameBrushProperty = Register<Brush>(nameof(GameBrush), Brushes.Orange);
    public static readonly DependencyProperty IncidentBrushProperty = Register<Brush>(nameof(IncidentBrush), Brushes.Red);

    // El momento, y no su posición: hay medidas nuevas cada segundo.
    private DateTime? shown;
    private double scale = 50;

    public IReadOnlyList<LatencySample> Samples
    {
        get => (IReadOnlyList<LatencySample>)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public IReadOnlyList<LatencyIncident> Incidents
    {
        get => (IReadOnlyList<LatencyIncident>)GetValue(IncidentsProperty);
        set => SetValue(IncidentsProperty, value);
    }

    public LatencyIncident? Selected
    {
        get => (LatencyIncident?)GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    public Brush RouterBrush
    {
        get => (Brush)GetValue(RouterBrushProperty);
        set => SetValue(RouterBrushProperty, value);
    }

    public Brush InternetBrush
    {
        get => (Brush)GetValue(InternetBrushProperty);
        set => SetValue(InternetBrushProperty, value);
    }

    public Brush GameBrush
    {
        get => (Brush)GetValue(GameBrushProperty);
        set => SetValue(GameBrushProperty, value);
    }

    public Brush IncidentBrush
    {
        get => (Brush)GetValue(IncidentBrushProperty);
        set => SetValue(IncidentBrushProperty, value);
    }

    private bool ShowsTraffic => ActualHeight >= 170;

    private double PlotsHeight => Math.Max(2, ActualHeight - Bottom - Heading - (ShowsTraffic ? Gap + Heading : 0));

    private Rect TimeArea => new(Left, Heading, PlotWidth, ShowsTraffic ? PlotsHeight * 0.65 : PlotsHeight);

    private Rect TrafficArea => new(Left, TimeArea.Bottom + Gap + Heading, PlotWidth, PlotsHeight * 0.35);

    protected override void OnRender(DrawingContext context)
    {
        // El fondo recoge el ratón en todo el hueco.
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        if (Samples.Count > 0 && End > Start)
        {
            DrawTimes(context, ShowsTraffic ? [TimeArea, TrafficArea] : [TimeArea]);
            DrawLatency(context);
            if (ShowsTraffic)
            {
                DrawTraffic(context);
            }
        }

        DrawPointer();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Show(GetTime(e.GetPosition(this)) is { } time && FindNearest(time) is >= 0 and var index ? Samples[index].Time : null);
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
        var last = Samples.Count - 1;
        var current = shown is { } time ? FindNearest(time) : -1;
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
            Show(Samples[index].Time);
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
        if (shown is not { } time || FindNearest(time) is not (>= 0 and var index))
        {
            return;
        }

        var sample = Samples[index];
        var x = Math.Round(GetX(sample.Time)) + 0.5;
        var line = CreatePen(TextBrush, 1);
        context.DrawLine(line, new Point(x, TimeArea.Top), new Point(x, TimeArea.Bottom));
        if (ShowsTraffic)
        {
            context.DrawLine(line, new Point(x, TrafficArea.Top), new Point(x, TrafficArea.Bottom));
        }

        var lines = $"{sample.Time.ToLocalTime():HH:mm:ss}";
        foreach (var role in Roles())
        {
            lines += $"\n{LatencyReport.NameOf(role)}: {(sample.Get(role) is { } value ? LatencyReport.Milliseconds(value) : Tr("sin respuesta"))}";
        }

        DrawNote(context, sample.Time, Tr($"{lines}\nDescarga {TrafficReport.Rate(sample.Received)}, subida {TrafficReport.Rate(sample.Sent)}"), TextBrush);
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(LatencyChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    // Solo los que han contestado alguna vez.
    private IEnumerable<LatencyRole> Roles() => Enum.GetValues<LatencyRole>().Where(role => Samples.Any(sample => sample.Get(role) is not null));

    private void DrawLatency(DrawingContext context)
    {
        var area = TimeArea;
        var highest = Samples.Max(sample => Math.Max(sample.Router ?? 0, Math.Max(sample.Internet ?? 0, sample.Game ?? 0)));
        scale = Math.Clamp(TrafficReport.RoundUp(highest), 50, MaxScale);
        DrawScale(context, area, 0, scale, value => $"{value:0} ms");

        // Una banda de color por tirón, con un ancho mínimo para que se vea en una medida larga.
        foreach (var incident in Incidents)
        {
            var left = GetX(incident.Start);
            var width = Math.Max(3, GetX(incident.End.AddSeconds(1)) - left);
            context.PushOpacity(incident == Selected ? 0.6 : 0.25);
            context.DrawRectangle(IncidentBrush, null, new Rect(left, area.Top, Math.Min(width, area.Right - left), area.Height));
            context.Pop();
        }

        var x = area.Left;
        foreach (var role in Roles())
        {
            var brush = role switch { LatencyRole.Router => RouterBrush, LatencyRole.Internet => InternetBrush, _ => GameBrush };
            x = DrawLegend(context, x, 0, role == LatencyRole.Game ? Tr("Servidor del juego (a trazos)") : LatencyReport.NameOf(role), brush);
            DrawParts(context, sample => sample.Get(role), scale, area, brush, role == LatencyRole.Router ? 1 : 2, isDashed: role == LatencyRole.Game);
        }

        if (Incidents.Count > 0)
        {
            DrawLegend(context, x, 0, Tr("Tirón"), IncidentBrush);
        }
    }

    private void DrawTraffic(DrawingContext context)
    {
        var area = TrafficArea;
        const double megabit = 1_000_000 / 8.0;
        var max = TrafficReport.RoundUp(Math.Max(1, Samples.Max(sample => Math.Max(sample.Received, sample.Sent)) / megabit)) * megabit;
        DrawScale(context, area, 0, max, value => value == 0 ? "0" : TrafficReport.Rate(value).Replace("/s", "", StringComparison.Ordinal));
        var title = CreateText(Tr("Tráfico de este PC"), FontWeights.SemiBold);
        context.DrawText(title, new Point(area.Left, area.Top - Heading));
        var x = DrawLegend(context, area.Left + title.Width + 16, area.Top - Heading, Tr("Descarga"), InternetBrush);
        DrawLegend(context, x, area.Top - Heading, Tr("Subida (a trazos)"), GameBrush);
        DrawParts(context, sample => sample.Received, max, area, InternetBrush, 1.5, isDashed: false);
        DrawParts(context, sample => sample.Sent, max, area, GameBrush, 1.5, isDashed: true);
    }

    /// <summary>
    /// En cada píxel, el valor más alto: la media borraría los tirones de un segundo, que son lo que se busca.
    /// La línea se corta donde no hubo respuesta.
    /// </summary>
    private void DrawParts(DrawingContext context, Func<LatencySample, double?> get, double max, Rect area, Brush brush, double width, bool isDashed)
    {
        var step = Math.Max(1, PointStep.Ticks);
        var part = new List<Point>();
        var (bucket, before) = (-1L, DateTime.MinValue);
        foreach (var sample in Samples)
        {
            if (get(sample) is not { } value || (part.Count > 0 && sample.Time - before > MaxPause))
            {
                Flush();
                if (get(sample) is null)
                {
                    continue;
                }

                value = get(sample)!.Value;
            }

            before = sample.Time;
            var y = area.Bottom - (Math.Clamp(value / max, 0, 1) * area.Height);
            var next = (sample.Time - Start).Ticks / step;
            if (part.Count > 0 && next == bucket)
            {
                part[^1] = part[^1] with { Y = Math.Min(part[^1].Y, y) };
            }
            else
            {
                part.Add(new(GetX(sample.Time), y));
            }

            bucket = next;
        }

        Flush();

        void Flush()
        {
            if (part.Count == 1)
            {
                DrawLine(context, part, brush, width);
            }
            else if (part.Count > 1)
            {
                var pen = CreatePen(brush, width);
                if (isDashed)
                {
                    pen.DashStyle = new DashStyle([3, 2], 0);
                    pen.DashCap = PenLineCap.Flat;
                }

                context.DrawGeometry(null, pen, Trace(part, isFilled: false));
            }

            part = [];
        }
    }

    private int FindNearest(DateTime time) => ResourceSeries.FindNearest(Samples, sample => sample.Time, time);

    private void Show(DateTime? time)
    {
        if (time != shown)
        {
            shown = time;
            DrawPointer();
        }
    }
}
