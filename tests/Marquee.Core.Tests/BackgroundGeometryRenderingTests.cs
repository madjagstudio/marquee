using Marquee.Core.Rendering;
using Marquee.Core.Tests.TestSupport;
using Marquee.Core.Themes;
using SkiaSharp;

namespace Marquee.Core.Tests;

public class BackgroundGeometryRenderingTests
{
    [Theory]
    [InlineData(45, 122, 92, 105, 120)]
    [InlineData(180, 105, 120, 150, 80)]
    public void Rotation_edges_clip_each_layer_kind_without_leaking(float rotation, int insideX, int insideY, int outsideX, int outsideY)
    {
        foreach (var layer in new[] { "fill: '#FF0000'", "image: red.png", "video: red.gif", "shader: red.sksl" })
        {
            using var folder = new TempTheme($$"""
                canvas: { orientation: landscape }
                background:
                  - fill: '#0000FF'
                  - { {{layer}}, at: [100, 100], size: [100, 40], rotate: {{rotation}} }
                """);
            folder.AddImage("red.png", SKColors.Red);
            folder.AddFile("red.gif", GifWriter.Write(16, 4, [SKColors.Red], GifFrame.Solid(SKRectI.Create(16, 4), 0, 10)));
            folder.AddFile("red.sksl", System.Text.Encoding.UTF8.GetBytes("half4 main(float2 p) { return half4(1, 0, 0, 1); }"));
            using var theme = folder.Load();
            Assert.Empty(theme.Warnings);
            using var image = Frames.Render(theme, TestSensors.Of());
            Pixels.AssertNear(SKColors.Red, Images.PixelAt(image, insideX, insideY), 0);
            Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, outsideX, outsideY), 0);
            Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, 201, 120), 0);
        }
    }

    [Theory]
    [InlineData("fill: { linear: ['#FF0000', '#0000FF'] }")]
    [InlineData("image: stripes.png, fit: stretch")]
    [InlineData("video: stripes.gif, fit: stretch")]
    [InlineData("shader: gradient.sksl")]
    public void Full_turn_equals_zero_and_half_turn_reverses_content(string layer)
    {
        using var folder = new TempTheme($$"""
            canvas: { orientation: landscape }
            background: [{ {{layer}}, at: [100, 100], size: [160, 40] }]
            """);
        AddStripes(folder);
        folder.AddFile("gradient.sksl", System.Text.Encoding.UTF8.GetBytes(
            "uniform float2 resolution; half4 main(float2 p) { return half4(1 - p.x / resolution.x, 0, p.x / resolution.x, 1); }"));
        using var theme = folder.Load();
        Assert.Empty(theme.Warnings);
        using var renderer = new ThemeRenderer(theme);
        var original = theme.Spec.Background[0];
        using var zero = renderer.Render(TestSensors.Of(), TimeSpan.Zero);
        SKImage Turn(float degrees)
        {
            var turned = original with { Rotate = degrees };
            return renderer.Render(TestSensors.Of(), TimeSpan.Zero, [], RenderContext.NoStandIns, [turned],
                new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance) { [turned] = original });
        }
        using var full = Turn(360);
        using var zeroPixels = SKBitmap.FromImage(zero);
        using var fullPixels = SKBitmap.FromImage(full);
        Assert.Equal(zeroPixels.Pixels, fullPixels.Pixels);
        using var half = Turn(180);
        Pixels.AssertNear(Images.PixelAt(zero, 110, 120), Images.PixelAt(half, 249, 119), 1);
        Pixels.AssertNear(Images.PixelAt(zero, 249, 119), Images.PixelAt(half, 110, 120), 1);
        Assert.NotEqual(Images.PixelAt(zero, 110, 120), Images.PixelAt(half, 110, 120));
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(half, 99, 120), 0);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(half, 260, 120), 0);
    }

    [Fact]
    public void Rotation_is_about_the_layer_center_and_leaves_other_pixels_alone()
    {
        using var image = Frames.Render("""
            canvas: { orientation: landscape }
            background:
              - fill: "#0000FF"
              - { fill: "#FF0000", at: [100, 100], size: [100, 40], rotate: 90 }
            """, TestSensors.Of());
        Pixels.AssertNear(SKColors.Red, Images.PixelAt(image, 150, 80), 0);
        Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, 105, 120), 0);
    }

    [Fact]
    public void Gradients_start_at_the_box_and_a_negative_box_is_clipped_by_the_canvas()
    {
        using var image = Frames.Render("""
            canvas: { orientation: landscape }
            background:
              - { fill: { linear: ["#FF0000", "#0000FF"] }, at: [100, 100], size: [200, 40] }
              - { fill: "#00FF00", at: [-30, -10], size: [50, 30] }
            """, TestSensors.Of());
        Pixels.AssertNear(SKColors.Red, Images.PixelAt(image, 100, 120), 2);
        Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, 299, 120), 2);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(image, 99, 120), 0);
        Pixels.AssertNear(SKColors.Lime, Images.PixelAt(image, 0, 0), 0);
        Pixels.AssertNear(SKColors.Lime, Images.PixelAt(image, 19, 19), 0);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(image, 20, 20), 0);
    }

    [Fact]
    public void Transforms_do_not_escape_to_later_layers_or_widgets_and_hidden_layers_are_skipped()
    {
        using var image = Frames.Render("""
            canvas: { orientation: landscape }
            background:
              - { fill: "#FF0000", at: [100, 100], size: [100, 40], rotate: 90 }
              - fill: "#0000FF"
              - { fill: "#00FF00", at: [300, 100], size: [40, 40] }
              - { fill: "#FFFFFF", hidden: true, at: [-100, -100], rotate: 45 }
            widgets:
              - { type: shape, shape: rect, at: [310, 110], size: [10, 10], style: { fill: "#FF0000" } }
            """, TestSensors.Of());
        Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, 150, 80), 0);
        Pixels.AssertNear(SKColors.Blue, Images.PixelAt(image, 1919, 479), 0);
        Pixels.AssertNear(SKColors.Lime, Images.PixelAt(image, 305, 105), 0);
        Pixels.AssertNear(SKColors.Red, Images.PixelAt(image, 315, 115), 0);
    }

    [Theory]
    [InlineData(false, "cover")]
    [InlineData(false, "contain")]
    [InlineData(false, "stretch")]
    [InlineData(false, "none")]
    [InlineData(true, "cover")]
    [InlineData(true, "contain")]
    [InlineData(true, "stretch")]
    [InlineData(true, "none")]
    public void Image_and_video_fitting_use_the_box_and_clip_natural_size_overflow(bool video, string fit)
    {
        using var folder = new TempTheme($$"""
            canvas: { orientation: landscape }
            background:
              - { {{(video ? "video: stripes.gif" : "image: stripes.png")}}, fit: {{fit}}, at: [100, 100], size: [100, 100] }
            """);
        AddStripes(folder);
        using var theme = folder.Load();
        Assert.Empty(theme.Warnings);
        using var image = Frames.Render(theme, TestSensors.Of());
        Pixels.AssertNear(fit == "cover" ? SKColors.Lime : SKColors.Red, Images.PixelAt(image, 105, 150), 1);
        Pixels.AssertNear(fit == "cover" ? SKColors.Lime : SKColors.Blue, Images.PixelAt(image, 195, 150), 1);
        Pixels.AssertNear(SKColors.Lime, Images.PixelAt(image, 150, 150), 0);
        Pixels.AssertNear(fit is "contain" or "none" ? SKColors.Black : SKColors.Lime, Images.PixelAt(image, 150, 105), 0);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(image, 95, 150), 0);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(image, 205, 150), 0);
        // Contain is 25 pixels tall; none keeps the source's natural height of 40.
        Pixels.AssertNear(fit == "contain" ? SKColors.Black : SKColors.Lime, Images.PixelAt(image, 150, 132), 0);
    }

    [Theory]
    [InlineData("fill: '#FF0000'")]
    [InlineData("image: red.png")]
    [InlineData("video: red.gif")]
    [InlineData("shader: red.sksl")]
    public void Every_kind_rotates_and_applies_opacity_and_blend_once(string layer)
    {
        using var folder = new TempTheme($$"""
            canvas: { orientation: landscape }
            background:
              - fill: "#8080FF"
              - { {{layer}}, at: [100, 100], size: [100, 40], rotate: 90, opacity: 0.5, blend: multiply }
            """);
        folder.AddImage("red.png", SKColors.Red);
        folder.AddFile("red.gif", GifWriter.Write(16, 4, [SKColors.Red], GifFrame.Solid(SKRectI.Create(16, 4), 0, 10)));
        folder.AddFile("red.sksl", System.Text.Encoding.UTF8.GetBytes("half4 main(float2 p) { return half4(1, 0, 0, 1); }"));
        using var theme = folder.Load();
        Assert.Empty(theme.Warnings);
        using var image = Frames.Render(theme, TestSensors.Of());
        Pixels.AssertNear(new SKColor(128, 64, 127), Images.PixelAt(image, 150, 80), 2);
        Pixels.AssertNear(new SKColor(128, 128, 255), Images.PixelAt(image, 105, 120), 0);
    }

    [Theory]
    [InlineData("landscape", "fill: { linear: ['#FF0000', '#0000FF'] }")]
    [InlineData("portrait", "fill: { linear: ['#FF0000', '#0000FF'] }")]
    [InlineData("landscape", "image: stripes.png, fit: contain")]
    [InlineData("portrait", "image: stripes.png, fit: contain")]
    [InlineData("landscape", "video: stripes.gif, fit: contain")]
    [InlineData("portrait", "video: stripes.gif, fit: contain")]
    [InlineData("landscape", "shader: gradient.sksl, scale: 0.5")]
    [InlineData("portrait", "shader: gradient.sksl, scale: 0.5")]
    public void Omitted_geometry_matches_an_explicit_full_design_canvas(string orientation, string layer)
    {
        var layout = $"canvas: {{ orientation: {orientation} }}\nbackground:\n  - {{ {layer} }}\n";
        using var folder = new TempTheme(layout);
        AddStripes(folder);
        folder.AddFile("gradient.sksl", System.Text.Encoding.UTF8.GetBytes(
            "uniform float2 resolution; half4 main(float2 p) { return half4(p / resolution, 0, 1); }"));
        using var theme = folder.Load();
        Assert.Empty(theme.Warnings);
        using var renderer = new ThemeRenderer(theme);
        var original = theme.Spec.Background[0];
        var placed = original with { At = SKPoint.Empty, Size = theme.Spec.Canvas.Size };
        using var implicitImage = renderer.Render(TestSensors.Of(), TimeSpan.Zero);
        using var explicitImage = renderer.Render(TestSensors.Of(), TimeSpan.Zero, [], RenderContext.NoStandIns,
            [placed], new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance) { [placed] = original });
        using var implicitPixels = SKBitmap.FromImage(implicitImage);
        using var explicitPixels = SKBitmap.FromImage(explicitImage);
        Assert.True(implicitPixels.Pixels.SequenceEqual(explicitPixels.Pixels));
    }

    [Fact]
    public void A_painter_failure_restores_the_canvas_transform_and_clip()
    {
        using var folder = new TempTheme("canvas: { orientation: landscape }");
        using var theme = folder.Load();
        using var surface = SKSurface.Create(new SKImageInfo(200, 200));
        var ctx = new RenderContext(surface.Canvas, TestSensors.Of(), TimeSpan.Zero, theme.Assets, [], []);
        var broken = new FillLayer(new LinearGradientPaint([SKColors.Red, SKColors.Blue], 0) { Stops = [0] }, 1, SKBlendMode.SrcOver)
            { At = new(50, 50), Size = new(20, 40), Rotate = 45 };
        var matrix = surface.Canvas.TotalMatrix;
        var clip = surface.Canvas.DeviceClipBounds;
        var saves = surface.Canvas.SaveCount;
        Assert.Throws<ArgumentException>(() => BackgroundPainter.Paint(ctx, [broken], SKRect.Create(200, 200)));
        Assert.Equal(matrix, surface.Canvas.TotalMatrix);
        Assert.Equal(clip, surface.Canvas.DeviceClipBounds);
        Assert.Equal(saves, surface.Canvas.SaveCount);
    }

    static void AddStripes(TempTheme folder)
    {
        SKColor[] palette = [SKColors.Red, SKColors.Lime, SKColors.Blue];
        var indices = Enumerable.Range(0, 160 * 40).Select(i => (byte)(i % 160 < 40 ? 0 : i % 160 < 120 ? 1 : 2)).ToArray();
        folder.AddFile("stripes.gif", GifWriter.Write(160, 40, palette, new GifFrame(SKRectI.Create(160, 40), indices, 10)));
        using var bitmap = new SKBitmap(160, 40);
        bitmap.Pixels = indices.Select(i => palette[i]).ToArray();
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        folder.AddFile("stripes.png", png.ToArray());
    }
}
