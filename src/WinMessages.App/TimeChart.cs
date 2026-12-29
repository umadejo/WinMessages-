using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lo común a las gráficas con el tiempo debajo.</summary>
public abstract class TimeChart : FrameworkElement
{
    protected const double Left = 56;
    protected const double Right = 12;
    protected const double Heading = 20;
    protected const double Bottom = 20;

    private const double TextSize = 12;
    private const double MarkWidth = 85;

    public static readonly DependencyProperty StartProperty = Register(nameof(Start), DateTime.UnixEpoch);
    public static readonly DependencyProperty EndProperty = Register(nameof(End), DateTime.UnixEpoch);
    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush), Brushes.Black);
    public static readonly DependencyProperty GridBrushProperty = Register<Brush>(nameof(GridBrush), Brushes.LightGray);
    public static readonly DependencyProperty BackgroundProperty = Register<Brush>(nameof(Background), Brushes.White);

    /// <summary>Minutos entre dos marcas. Todos dividen el día, para que caigan en horas en punto.</summary>
    protected virtual IReadOnlyList<double> Steps { get; } = [1, 5, 15, 30, 60, 180, 360];

    // Aparte de las líneas, para no volver a dibujarlas al mover el ratón.
    private readonly DrawingVisual pointer = new();

    protected TimeChart()
    {
        Focusable = true;
        ClipToBounds = true;
        AddVisualChild(pointer);
    }

    /// <summary>En UTC, como <see cref="End"/>.</summary>
    public DateTime Start
    {
        get => (DateTime)GetValue(StartProperty);
        set => SetValue(StartProperty, value);
    }

    public DateTime End
    {
        get => (DateTime)GetValue(EndProperty);
        set => SetValue(EndProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    protected override int VisualChildrenCount => 1;

    protected double PlotWidth => Math.Max(1, ActualWidth - Left - Right);

    /// <summary>Una muestra por cada píxel y medio, como mucho: más juntas, la línea sería una mancha.</summary>
    protected TimeSpan PointStep => TimeSpan.FromTicks((long)((End - Start).Ticks * 1.5 / PlotWidth));

    protected override Visual GetVisualChild(int index) => pointer;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        DrawPointer();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        DrawPointer();
    }

    /// <summary>Dibuja lo que sigue al ratón o al teclado.</summary>
    protected abstract void DrawPointer(DrawingContext context);

    protected void DrawPointer()
    {
        using var context = pointer.RenderOpen();
        if (IsKeyboardFocused)
        {
            var focus = CreatePen(TextBrush, 1);
            focus.DashStyle = DashStyles.Dash;
            context.DrawRectangle(null, focus, new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)));
        }

        if (End > Start)
        {
            DrawPointer(context);
        }
    }

    protected void DrawTimes(DrawingContext context, IReadOnlyList<Rect> areas)
    {
        // Se cuenta en hora local, para que las marcas caigan en horas en punto también con el cambio de hora.
        var length = End - Start;
        var minutes = Steps.FirstOrDefault(step => step / length.TotalMinutes * PlotWidth >= MarkWidth);
        var isLong = length > TimeSpan.FromDays(2) || minutes == 0;
        var jump = isLong ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(minutes);
        var grid = CreatePen(GridBrush, 1);
        var first = Start.ToLocalTime();
        for (var time = first.Date + (isLong ? default : TimeSpan.FromTicks(first.TimeOfDay.Ticks / jump.Ticks * jump.Ticks)); time <= End.ToLocalTime(); time += jump)
        {
            var x = Math.Round(GetX(DateTime.SpecifyKind(time, DateTimeKind.Local).ToUniversalTime())) + 0.5;
            if (x < Left)
            {
                continue;
            }

            foreach (var area in areas)
            {
                context.DrawLine(grid, area.TopLeft with { X = x }, area.BottomLeft with { X = x });
            }

            var label = CreateText(isLong || time.TimeOfDay == TimeSpan.Zero ? ResourceReport.Day(time) : time.ToString(minutes < 1 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture));
            if (x + (label.Width / 2) <= ActualWidth)
            {
                context.DrawText(label, new Point(x - (label.Width / 2), areas[^1].Bottom + 4));
            }
        }
    }

    /// <summary>Líneas horizontales con su valor.</summary>
    protected void DrawScale(DrawingContext context, Rect area, double min, double max, Func<double, string> format)
    {
        var grid = CreatePen(GridBrush, 1);
        foreach (var share in (double[])(area.Height < 2 * Heading ? [0, 1] : [0, 0.5, 1]))
        {
            var y = Math.Round(area.Bottom - (share * area.Height)) + 0.5;
            context.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
            var label = CreateText(format(min + (share * (max - min))));
            context.DrawText(label, new Point(area.Left - label.Width - 6, y - (label.Height / 2)));
        }
    }

    /// <returns>Dónde puede empezar lo siguiente.</returns>
    protected double DrawLegend(DrawingContext context, double x, double y, string text, Brush brush)
    {
        var label = CreateText(text);
        label.MaxTextWidth = Math.Max(1, ActualWidth - x - 20 - Right);
        label.MaxLineCount = 1;
        label.Trimming = TextTrimming.CharacterEllipsis;
        context.DrawLine(CreatePen(brush, 3), new Point(x, y + (label.Height / 2)), new Point(x + 14, y + (label.Height / 2)));
        context.DrawText(label, new Point(x + 20, y));
        return x + 20 + label.Width + 16;
    }

    /// <summary>Nota junto a un momento. La primera línea va en negrita.</summary>
    protected void DrawNote(DrawingContext context, DateTime time, string lines, Brush border, double top = Heading + 4) => DrawNote(context, GetX(time), lines, border, top);

    protected void DrawNote(DrawingContext context, double x, string lines, Brush border, double top)
    {
        var text = CreateText(lines);
        text.MaxTextWidth = Math.Max(1, Math.Min(320, ActualWidth - 20));
        text.SetFontWeight(FontWeights.SemiBold, 0, lines.IndexOf('\n'));
        var left = x + 12 + text.Width + 16 <= ActualWidth ? x + 12 : Math.Max(0, x - 12 - text.Width - 16);
        var box = new Rect(left, Math.Max(0, Math.Min(top, ActualHeight - text.Height - 10)), text.Width + 16, text.Height + 10);
        context.DrawRoundedRectangle(Background, CreatePen(border, 1), box, 4, 4);
        context.DrawText(text, new Point(box.Left + 8, box.Top + 5));
    }

    protected static void DrawLine(DrawingContext context, IReadOnlyList<Point> points, Brush brush, double width)
    {
        if (points.Count == 1)
        {
            // Una muestra suelta también se tiene que ver.
            context.DrawEllipse(brush, null, points[0], width, width);
            return;
        }

        context.DrawGeometry(null, CreatePen(brush, width), Trace(points, isFilled: false));
    }

    protected static StreamGeometry Trace(IReadOnlyList<Point> points, bool isFilled)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], isFilled, isClosed: isFilled);
            path.PolyLineTo([.. points.Skip(1)], isStroked: true, isSmoothJoin: true);
        }

        geometry.Freeze();
        return geometry;
    }

    protected double GetX(DateTime time) => Left + ((time - Start) / (End - Start) * PlotWidth);

    /// <summary>Momento que hay debajo de un punto, o <c>null</c> si está fuera de la gráfica.</summary>
    protected DateTime? GetTime(Point point) => point.X < Left - 8 || point.X > ActualWidth || End <= Start ? null
        : Start + TimeSpan.FromTicks((long)((End - Start).Ticks * Math.Clamp((point.X - Left) / PlotWidth, 0, 1)));

    protected static Pen CreatePen(Brush brush, double width) => new(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    protected FormattedText CreateText(string text, FontWeight? weight = null)
    {
        var family = (FontFamily)GetValue(System.Windows.Documents.TextElement.FontFamilyProperty);
        return new(
            text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            TextSize, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(TimeChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
