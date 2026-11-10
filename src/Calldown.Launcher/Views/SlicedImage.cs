using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Calldown.Launcher.Views;

/// <summary>
/// Draws an image at any width by keeping its left and right ends and repeating a slice from the middle, so a pattern
/// like the progress bar's segments doesn't get stretched.
/// </summary>
public sealed class SlicedImage : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<SlicedImage, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<double> LeftProperty =
        AvaloniaProperty.Register<SlicedImage, double>(nameof(Left));

    public static readonly StyledProperty<double> RightProperty =
        AvaloniaProperty.Register<SlicedImage, double>(nameof(Right));

    /// <summary>
    /// Width of the repeated slice, a multiple of the pattern's period or the seams show.
    /// </summary>
    public static readonly StyledProperty<double> TileProperty =
        AvaloniaProperty.Register<SlicedImage, double>(nameof(Tile), 1);

    static SlicedImage()
    {
        AffectsRender<SlicedImage>(SourceProperty, LeftProperty, RightProperty, TileProperty);
        AffectsMeasure<SlicedImage>(SourceProperty);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double Left
    {
        get => GetValue(LeftProperty);
        set => SetValue(LeftProperty, value);
    }

    public double Right
    {
        get => GetValue(RightProperty);
        set => SetValue(RightProperty, value);
    }

    public double Tile
    {
        get => GetValue(TileProperty);
        set => SetValue(TileProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        Source is { } source ? new Size(0, source.Size.Height) : default;

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source)
        {
            return;
        }

        var (w, h) = (Bounds.Width, Bounds.Height);
        var sw = source.Size.Width;
        var sh = source.Size.Height;
        var left = Math.Min(Left, w / 2);
        var right = Math.Min(Right, w - left);

        context.DrawImage(source, new Rect(0, 0, left, sh), new Rect(0, 0, left, h));

        // The slice comes from the middle, where the pattern is the same everywhere
        var tileX = Math.Floor((sw / 2 - Left) / Tile) * Tile + Left;
        for (var x = left; x < w - right; x += Tile)
        {
            var width = Math.Min(Tile, w - right - x);
            context.DrawImage(source, new Rect(tileX, 0, width, sh), new Rect(x, 0, width, h));
        }

        context.DrawImage(source, new Rect(sw - right, 0, right, sh), new Rect(w - right, 0, right, h));
    }
}
