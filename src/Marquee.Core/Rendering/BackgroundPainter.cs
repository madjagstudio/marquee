using Marquee.Core.Themes;
using SkiaSharp;

namespace Marquee.Core.Rendering;

static class BackgroundPainter
{
    static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear);

    public static void Paint(RenderContext ctx, IReadOnlyList<BackgroundLayer> layers, SKRect area)
    {
        foreach (var layer in layers)
            Paint(ctx, layer, area);
    }

    public static void Paint(RenderContext ctx, BackgroundLayer layer, SKRect area)
    {
        if (layer.Hidden) return;
        var box = layer.ResolveBounds(area);
        ctx.Canvas.Save();
        try
        {
            ctx.Canvas.RotateDegrees(layer.Rotate, box.MidX, box.MidY);
            ctx.Canvas.ClipRect(box);

            using var paint = new SKPaint { IsAntialias = true, BlendMode = layer.Blend };
            switch (layer)
            {
                case FillLayer fill:
                    Paints.Apply(paint, fill.Paint, box, layer.Opacity);
                    ctx.Canvas.DrawRect(box, paint);
                    break;
                case ImageLayer image when ctx.Assets.Image(image.Path) is { } picture:
                    paint.Color = SKColors.White.WithAlpha(Paints.Alpha(layer.Opacity));
                    var (source, destination) = ImageFitting.Fit(image.Fit, picture.Width, picture.Height, box);
                    ctx.Canvas.DrawImage(picture, source, destination, Sampling, paint);
                    break;
                case ShaderLayer shader when ctx.Assets.Shader((ShaderLayer)ctx.Original(shader)) is { } effect:
                    ShaderPainter.Paint(ctx, shader, effect, box);
                    break;
                case VideoLayer video when ctx.Assets.Video((VideoLayer)ctx.Original(video), video.Fit,
                    video.HasPlacement ? box : ctx.Assets.VideoCanvas) is { } player && player.FrameAt(ctx.Time) is { } frame:
                    // Implicit layers retain their legacy design-canvas video fit, even in cropped previews.
                    // The player already fitted the frame; applying ImageFitting here would scale it twice.
                    paint.Color = SKColors.White.WithAlpha(Paints.Alpha(layer.Opacity));
                    player.Draw(ctx.Canvas, frame, Sampling, paint);
                    break;
            }
        }
        finally { ctx.Canvas.Restore(); }
    }
}
