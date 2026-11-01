using System.Windows;
using SkiaSharp;

namespace Marquee.Editor.Canvas;

/// How the canvas view maps theme pixels to its own coordinates and back: one scale for zoom and DPI together, so a
/// position is never rounded on the way, at any zoom on any screen.
/// - Zoom is screen pixels per theme pixel: at 1 (100%) each theme pixel is one pixel of the screen.
/// - DpiScale is screen pixels per WPF unit: 1.5 on a screen set to 150%.
/// - The view's coordinates are WPF units from the canvas's top-left corner: theme pixels times Scale.
public readonly record struct CanvasTransform(double Zoom, double DpiScale)
{
    /// The zoom limits shared by Fit and numeric zoom.
    public const double MinZoom = 0.05;
    public const double MaxZoom = 8;
    public const double ZoomStep = 1.2;

    public static CanvasTransform Identity { get; } = new(1, 1);

    /// WPF units per theme pixel.
    public double Scale => Zoom / DpiScale;

    /// A point in the view as theme pixels.
    public SKPoint ToTheme(Point view) => new((float)(view.X / Scale), (float)(view.Y / Scale));

    /// A point in theme pixels in the view.
    public Point ToView(SKPoint theme) => new(theme.X * Scale, theme.Y * Scale);

    /// The canvas's size in the view.
    public Size ViewSize(SKSizeI canvas) => new(canvas.Width * Scale, canvas.Height * Scale);

    /// Bounds a finite numeric zoom; invalid numbers never become view state.
    public static double ClampZoom(double zoom)
    {
        if (!double.IsFinite(zoom)) throw new ArgumentOutOfRangeException(nameof(zoom));
        return Math.Clamp(zoom, MinZoom, MaxZoom);
    }

    /// Multiplies zoom by ZoomStep for each step, without overflowing at extreme finite step counts.
    public static double StepZoom(double zoom, double steps)
    {
        zoom = ClampZoom(zoom);
        if (!double.IsFinite(steps)) throw new ArgumentOutOfRangeException(nameof(steps));
        var exponent = Math.Clamp(Math.Log(zoom) + steps * Math.Log(ZoomStep),
            Math.Log(MinZoom), Math.Log(MaxZoom));
        return Math.Clamp(Math.Exp(exponent), MinZoom, MaxZoom);
    }

    /// Null means Fit: as large as the canvas can fit in a viewport measured in WPF units.
    /// A numeric zoom stays fixed in screen pixels per theme pixel, independent of viewport and DPI.
    public static double ZoomFor(double? zoom, Size viewport, SKSizeI canvas, double dpiScale)
    {
        if (zoom is { } explicitZoom) return ClampZoom(explicitZoom);
        if (canvas.Width <= 0 || canvas.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0) return 1;
        return ClampZoom(Math.Min(viewport.Width * dpiScale / canvas.Width,
            viewport.Height * dpiScale / canvas.Height));
    }
}
