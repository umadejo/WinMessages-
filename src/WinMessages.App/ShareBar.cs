using System.Windows;
using System.Windows.Media;

namespace WinMessages.App;

/// <summary>Barra de una celda, que ocupa una parte del ancho.</summary>
public sealed class ShareBar : FrameworkElement
{
    private const double Thickness = 8;

    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(
        nameof(Share), typeof(double), typeof(ShareBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ShareBar), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>De 0 a 1.</summary>
    public double Share
    {
        get => (double)GetValue(ShareProperty);
        set => SetValue(ShareProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override void OnRender(DrawingContext context) =>
        context.DrawRoundedRectangle(Fill, null, new Rect(0, Math.Max(0, (ActualHeight - Thickness) / 2), Math.Clamp(Share, 0, 1) * ActualWidth, Thickness), 2, 2);
}
