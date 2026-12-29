using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Un rectángulo por cada elemento de la carpeta, con el área proporcional a lo que ocupa. Un clic lo elige y dos entran en la carpeta.
/// La lista de debajo da lo mismo en texto y con el teclado.
/// </summary>
public sealed class DiskMap : FrameworkElement
{
    private const double Space = 2;
    private const double TextSize = 12;
    private const double Margins = 6;

    // Más pequeños ni se distinguen ni se pueden pulsar.
    private const int MaxCells = 400;

    public static readonly DependencyProperty RowsProperty = Register<IReadOnlyList<DiskRow>>(nameof(Rows), [], (map, _) => ((DiskMap)map).hovered = -1);
    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush), Brushes.Black);
    public static readonly DependencyProperty FolderBrushProperty = Register<Brush>(nameof(FolderBrush), Brushes.LightBlue);
    public static readonly DependencyProperty FileBrushProperty = Register<Brush>(nameof(FileBrush), Brushes.LightGray);
    public static readonly DependencyProperty AccentBrushProperty = Register<Brush>(nameof(AccentBrush), Brushes.Blue);
    public static readonly DependencyProperty BackgroundProperty = Register<Brush>(nameof(Background), Brushes.White);
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(
        nameof(Selected), typeof(DiskRow), typeof(DiskMap),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private readonly ToolTip note = new();
    private IReadOnlyList<Cell> cells = [];
    private int hovered = -1;

    public DiskMap()
    {
        ClipToBounds = true;
        ToolTip = note;
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetShowDuration(this, 60_000);
    }

    /// <summary>Se ha hecho doble clic en una carpeta.</summary>
    public event Action<DiskFolder>? FolderOpened;

    /// <summary>De mayor a menor.</summary>
    public IReadOnlyList<DiskRow> Rows
    {
        get => (IReadOnlyList<DiskRow>)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public DiskRow? Selected
    {
        get => (DiskRow?)GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush FolderBrush
    {
        get => (Brush)GetValue(FolderBrushProperty);
        set => SetValue(FolderBrushProperty, value);
    }

    public Brush FileBrush
    {
        get => (Brush)GetValue(FileBrushProperty);
        set => SetValue(FileBrushProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        cells = Treemap.Create([.. Rows.Take(MaxCells).Select(row => row.Size)], ActualWidth, ActualHeight);
        for (var index = 0; index < cells.Count; index++)
        {
            var row = Rows[index];
            if (GetArea(cells[index]) is not { } area)
            {
                continue;
            }

            var border = row == Selected ? new Pen(AccentBrush, 2) : index == hovered ? new Pen(AccentBrush, 1) : null;
            context.DrawRoundedRectangle(row.Folder is null ? FileBrush : FolderBrush, border, area, 2, 2);
            DrawLabel(context, row, area);
        }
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
        if (FindAt(e.GetPosition(this)) is >= 0 and var index)
        {
            var row = Rows[index];
            if (e.ClickCount == 2 && row.Folder is not null)
            {
                FolderOpened?.Invoke(row.Folder);
            }
            else
            {
                SetCurrentValue(SelectedProperty, row);
            }
        }

        e.Handled = true;
    }

    private static DependencyProperty Register<T>(string name, T value, PropertyChangedCallback? changed = null) => DependencyProperty.Register(
        name, typeof(T), typeof(DiskMap), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    // El hueco separa los elementos sin necesidad de bordes.
    private static Rect? GetArea(Cell cell) => cell.Width <= Space || cell.Height <= Space ? null
        : new Rect(cell.X + (Space / 2), cell.Y + (Space / 2), cell.Width - Space, cell.Height - Space);

    private void DrawLabel(DrawingContext context, DiskRow row, Rect area)
    {
        if (area.Width < 48 || area.Height < 22)
        {
            return;
        }

        var family = (FontFamily)GetValue(TextElement.FontFamilyProperty);
        FormattedText Create(string text, FontWeight weight) => new(
            text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), TextSize, TextBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = area.Width - (2 * Margins),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        context.DrawText(Create(row.Name, FontWeights.SemiBold), new Point(area.X + Margins, area.Y + 3));
        if (area.Height >= 40)
        {
            context.DrawText(Create($"{row.SizeText} · {row.ShareText}", FontWeights.Normal), new Point(area.X + Margins, area.Y + 19));
        }
    }

    private int FindAt(Point point)
    {
        // Las celdas son del último dibujo: los elementos pueden haber cambiado después.
        for (var index = 0; index < Math.Min(cells.Count, Rows.Count); index++)
        {
            if (GetArea(cells[index])?.Contains(point) == true)
            {
                return index;
            }
        }

        return -1;
    }

    private void Hover(int index)
    {
        if (index == hovered)
        {
            return;
        }

        hovered = index;
        note.IsOpen = false;
        note.Content = index < 0 ? null : Describe(Rows[index]);
        note.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    private static string Describe(DiskRow row) =>
        $"{row.Name}\n{row.SizeText} · {row.ShareText}{(row.FileCount is { } count ? $" · {DiskReport.Count(count)}" : "")}{(row.Folder is null ? "" : Tr("\nDoble clic para entrar"))}";
}
