using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Barras horizontales de 0 a 100, con dos partes y una marca en el máximo, al estilo de nmon.
/// Se reparten en tantas columnas como quepan, y se leen de arriba abajo.
/// </summary>
public sealed class LoadBars : FrameworkElement
{
    private const double RowHeight = 18;
    private const double Thickness = 10;
    private const double Heading = 18;
    private const double Gap = 24;
    private const double TextSize = 12;

    // Con menos barras, otra columna solo las haría más cortas.
    private const int MinRows = 6;

    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(
        nameof(Bars), typeof(IReadOnlyList<LoadBar>), typeof(LoadBars),
        new FrameworkPropertyMetadata(Array.Empty<LoadBar>(), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LabelWidthProperty = Register(nameof(LabelWidth), 22d);
    public static readonly DependencyProperty ValueWidthProperty = Register(nameof(ValueWidth), 60d);
    public static readonly DependencyProperty MinColumnWidthProperty = Register(nameof(MinColumnWidth), 260d);
    public static readonly DependencyProperty ShowsScaleProperty = Register(nameof(ShowsScale), true);
    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush), Brushes.Black);
    public static readonly DependencyProperty TrackBrushProperty = Register<Brush>(nameof(TrackBrush), Brushes.LightGray);
    public static readonly DependencyProperty FirstBrushProperty = Register<Brush>(nameof(FirstBrush), Brushes.Blue);
    public static readonly DependencyProperty SecondBrushProperty = Register<Brush>(nameof(SecondBrush), Brushes.Orange);
    public static readonly DependencyProperty HeadingsProperty = Register(nameof(Headings), "");

    public IReadOnlyList<LoadBar> Bars
    {
        get => (IReadOnlyList<LoadBar>)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    public double LabelWidth
    {
        get => (double)GetValue(LabelWidthProperty);
        set => SetValue(LabelWidthProperty, value);
    }

    public double ValueWidth
    {
        get => (double)GetValue(ValueWidthProperty);
        set => SetValue(ValueWidthProperty, value);
    }

    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    /// <summary>Con la escala encima de las barras.</summary>
    public bool ShowsScale
    {
        get => (bool)GetValue(ShowsScaleProperty);
        set => SetValue(ShowsScaleProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush FirstBrush
    {
        get => (Brush)GetValue(FirstBrushProperty);
        set => SetValue(FirstBrushProperty, value);
    }

    public Brush SecondBrush
    {
        get => (Brush)GetValue(SecondBrushProperty);
        set => SetValue(SecondBrushProperty, value);
    }

    /// <summary>Qué es cada cifra, encima de ellas. Con títulos, el nombre y las cifras se alinean a la derecha.</summary>
    public string Headings
    {
        get => (string)GetValue(HeadingsProperty);
        set => SetValue(HeadingsProperty, value);
    }

    private double Top => ShowsScale ? Heading : 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinColumnWidth : availableSize.Width;
        return new(0, Bars.Count == 0 ? 0 : Top + (GetRows(width) * RowHeight));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext context)
    {
        if (Bars.Count == 0)
        {
            return;
        }

        var rows = GetRows(ActualWidth);
        var columns = (Bars.Count + rows - 1) / rows;
        var width = (ActualWidth - ((columns - 1) * Gap)) / columns;
        for (var column = 0; column < columns; column++)
        {
            var left = column * (width + Gap);
            var track = new Rect(left + LabelWidth + ValueWidth + 8, 0, Math.Max(1, width - LabelWidth - ValueWidth - 8), Thickness);
            var count = Math.Min(rows, Bars.Count - (column * rows));
            if (ShowsScale)
            {
                DrawScale(context, track, count);
            }

            for (var row = 0; row < count; row++)
            {
                DrawBar(context, Bars[(column * rows) + row], left, track with { Y = Top + (row * RowHeight) + ((RowHeight - Thickness) / 2) });
            }
        }
    }

    private int GetRows(double width)
    {
        var columns = Math.Max(1, (int)((width + Gap) / (MinColumnWidth + Gap)));
        return Math.Min(Bars.Count, Math.Max(MinRows, (Bars.Count + columns - 1) / columns));
    }

    private void DrawScale(DrawingContext context, Rect track, int count)
    {
        var titles = CreateText(Headings);
        context.DrawText(titles, new Point(track.Left - 8 - titles.Width, 0));
        var grid = new Pen(TrackBrush, 1);
        foreach (var mark in (int[])(track.Width < 150 ? [0, 50, 100] : [0, 25, 50, 75, 100]))
        {
            var x = Math.Round(track.Left + (track.Width * mark / 100)) + (mark == 100 ? -0.5 : 0.5);
            context.DrawLine(grid, new Point(x, Heading), new Point(x, Heading + (count * RowHeight)));
            var label = CreateText($"{mark}");
            context.DrawText(label, new Point(mark == 0 ? track.Left : mark == 100 ? track.Right - label.Width : x - (label.Width / 2), 0));
        }
    }

    private void DrawBar(DrawingContext context, LoadBar bar, double left, Rect track)
    {
        var middle = track.Top + (Thickness / 2);
        var label = CreateText(bar.Label);
        label.MaxTextWidth = Headings.Length > 0 ? LabelWidth : LabelWidth - 8;
        label.MaxLineCount = 1;
        label.Trimming = TextTrimming.CharacterEllipsis;
        context.DrawText(label, new Point(Headings.Length > 0 ? left + LabelWidth - label.Width : left, middle - (label.Height / 2)));
        var text = CreateText(bar.Text);
        context.DrawText(text, new Point(Headings.Length > 0 ? track.Left - 8 - text.Width : left + LabelWidth, middle - (text.Height / 2)));

        context.DrawRectangle(TrackBrush, null, track);
        var first = Math.Clamp(bar.First, 0, 1) * track.Width;
        var second = Math.Clamp(bar.Second, 0, 1 - Math.Clamp(bar.First, 0, 1)) * track.Width;
        context.DrawRectangle(FirstBrush, null, track with { Width = first });

        // Un hueco entre las dos partes, para distinguirlas también sin el color.
        var space = first >= 1 && second > 2 ? 1 : 0;
        context.DrawRectangle(SecondBrush, null, new Rect(track.Left + first + space, track.Top, second - space, Thickness));

        if (bar.Peak is { } peak)
        {
            var x = track.Left + (Math.Clamp(peak, 0, 1) * track.Width);
            var mark = new StreamGeometry();
            using (var path = mark.Open())
            {
                path.BeginFigure(new Point(x - 5, middle - 5), isFilled: true, isClosed: true);
                path.LineTo(new Point(x, middle), isStroked: true, isSmoothJoin: false);
                path.LineTo(new Point(x - 5, middle + 5), isStroked: true, isSmoothJoin: false);
            }

            mark.Freeze();
            context.DrawGeometry(TextBrush, null, mark);
        }
    }

    private FormattedText CreateText(string text) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)GetValue(System.Windows.Documents.TextElement.FontFamilyProperty), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextSize, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(LoadBars), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
}
