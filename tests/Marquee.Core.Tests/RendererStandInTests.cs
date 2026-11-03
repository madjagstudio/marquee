using Marquee.Core.Rendering;
using Marquee.Core.Tests.TestSupport;
using Marquee.Core.Themes;
using SkiaSharp;

namespace Marquee.Core.Tests;

/// The theme editor's drag preview: a frame drawn with some of the theme's widgets moved, resized or turned in memory,
/// without loading the theme again. A widget standing in for one of the theme's keeps what its original was loaded
/// with: its clip, drawn in the new box, and its smoothing.
public class RendererStandInTests
{
    [Fact]
    public void Video_background_preview_copies_keep_the_player_and_playback_position_through_resize_and_cancel()
    {
        using var folder = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { video: rgb.gif, at: [100, 100], size: [320, 80] }
            """);
        folder.AddFile("rgb.gif", GifWriter.Write(16, 4, Rgb,
            GifFrame.Solid(SKRectI.Create(16, 4), 0, 10), GifFrame.Solid(SKRectI.Create(16, 4), 1, 10),
            GifFrame.Solid(SKRectI.Create(16, 4), 2, 10)));
        using var theme = folder.Load();
        using var renderer = new ThemeRenderer(theme);
        var original = (VideoLayer)theme.Spec.Background[0];
        var player = theme.Assets.Video(original)!;
        using (renderer.Render(TestSensors.Of(), TimeSpan.Zero)) { }
        var time = TimeSpan.FromMilliseconds(150);
        Assert.True(Wait.Until(() =>
        {
            using var frame = renderer.Render(TestSensors.Of(), time);
            return At(frame, 200, 140).Green == 255;
        }));
        for (var i = 0; i < 12; i++)
        {
            var copy = original with { At = new SKPoint(500 + i, 200), Size = new SKSize(160 + 4 * i, 40), Rotate = 90, Fit = ImageFit.Stretch };
            using var image = renderer.Render(TestSensors.Of(), time, [], RenderContext.NoStandIns, [copy],
                new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance) { [copy] = original });
            Pixels.AssertNear(SKColors.Lime, At(image, 580 + 3 * i, 220), 0);
            Pixels.AssertNear(SKColors.Black, At(image, 200, 140), 0);
            Assert.Equal(SKRectI.Create(500 + i, 200, 160 + 4 * i, 40), player.Destination);
        }
        using var restored = renderer.Render(TestSensors.Of(), time);
        Pixels.AssertNear(SKColors.Lime, At(restored, 200, 140), 0);
        Pixels.AssertNear(SKColors.Black, At(restored, 580, 220), 0);
        Assert.Equal(SKRectI.Create(100, 100, 320, 80), player.Destination);
        Assert.Same(player, theme.Assets.Video(original));
    }

    [Fact]
    public void Shader_preview_uses_the_original_effect_with_copy_geometry_scale_and_opacity()
    {
        using var folder = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { shader: s.sksl, at: [100, 100], size: [200, 100], scale: 0.5 }
            """);
        folder.AddFile("s.sksl", System.Text.Encoding.UTF8.GetBytes(
            "uniform float2 resolution; half4 main(float2 p) { return half4(p.x / resolution.x, 0, resolution.x / 200.0, 1); }"));
        using var theme = folder.Load();
        using var renderer = new ThemeRenderer(theme);
        var original = (ShaderLayer)theme.Spec.Background[0];
        for (var i = 0; i < 8; i++)
        {
            var copy = original with { At = new SKPoint(400 + i, 200), Size = new SKSize(100, 40), Rotate = 90, Scale = 1, Opacity = 0.5f };
            using var image = renderer.Render(TestSensors.Of(), TimeSpan.Zero, [], RenderContext.NoStandIns, [copy],
                new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance) { [copy] = original });
            Pixels.AssertNear(new SKColor(64, 0, 64), At(image, 450 + i, 220), 3);
            Pixels.AssertNear(SKColors.Black, At(image, 200, 150), 0);
        }
        using var restored = renderer.Render(TestSensors.Of(), TimeSpan.Zero);
        Pixels.AssertNear(new SKColor(128, 0, 128), At(restored, 200, 150), 3);
        Pixels.AssertNear(SKColors.Black, At(restored, 450, 220), 0);
    }

    [Fact]
    public void Shader_surfaces_belong_to_original_layers_and_resize_disposes_each_replaced_surface()
    {
        using var folder = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { shader: s.sksl, at: [100, 100], size: [200, 100], scale: 0.5 }
              - { shader: s.sksl, at: [100, 100], size: [200, 100], scale: 0.5 }
            """);
        folder.AddFile("s.sksl", System.Text.Encoding.UTF8.GetBytes("half4 main(float2 p) { return half4(1, 0, 0, 1); }"));
        using var theme = folder.Load();
        using var target = SKSurface.Create(new SKImageInfo(800, 400));
        var surfaces = new Dictionary<ShaderLayer, SKSurface>(ReferenceEqualityComparer.Instance);
        var originals = theme.Spec.Background.Cast<ShaderLayer>().ToArray();
        var map = new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance);
        var ctx = new RenderContext(target.Canvas, TestSensors.Of(), TimeSpan.Zero, theme.Assets, [], surfaces) { BackgroundStandIns = map };
        var canvas = SKRect.Create(1920, 480);
        try
        {
            BackgroundPainter.Paint(ctx, theme.Spec.Background, canvas);
            Assert.Equal(2, surfaces.Count);
            var firstSurface = surfaces[originals[0]];
            var secondSurface = surfaces[originals[1]];
            Assert.NotSame(firstSurface, secondSurface);
            for (var i = 0; i < 20; i++)
            {
                var copy = originals[0] with { At = new SKPoint(300 + i, 100), Rotate = i * 5 };
                map.Clear();
                map[copy] = originals[0];
                BackgroundPainter.Paint(ctx, [copy], canvas);
                Assert.Same(firstSurface, surfaces[originals[0]]);
                Assert.Equal(2, surfaces.Count);
            }
            for (var i = 1; i <= 10; i++)
            {
                var previous = surfaces[originals[0]];
                var copy = originals[0] with { Size = new SKSize(200 + i * 10, 100) };
                map.Clear();
                map[copy] = originals[0];
                BackgroundPainter.Paint(ctx, [copy], canvas);
                Assert.Equal(IntPtr.Zero, previous.Handle);
                Assert.Equal(100 + i * 5, surfaces[originals[0]].Canvas.DeviceClipBounds.Width);
                Assert.Equal(2, surfaces.Count);
                Assert.Same(secondSurface, surfaces[originals[1]]);
            }
            var lastPreview = surfaces[originals[0]];
            BackgroundPainter.Paint(ctx, theme.Spec.Background, canvas);
            Assert.Equal(IntPtr.Zero, lastPreview.Handle);
            Assert.Equal(new SKSizeI(100, 50), surfaces[originals[0]].Canvas.DeviceClipBounds.Size);
            Assert.Equal(2, surfaces.Count);
        }
        finally
        {
            foreach (var surface in surfaces.Values) surface.Dispose();
        }
    }

    const string Landscape = "canvas: { orientation: landscape }\nbackground:\n  - fill: \"#203040\"\nwidgets:\n";
    static readonly SKColor Background = new(0x20, 0x30, 0x40);
    static readonly SKColor[] Rgb = [SKColors.Red, SKColors.Lime, SKColors.Blue];

    static SKColor At(SKImage image, int x, int y) => Images.PixelAt(image, x, y);

    static Dictionary<WidgetSpec, WidgetSpec> StandIns(params (WidgetSpec StandIn, WidgetSpec Original)[] pairs)
    {
        var map = new Dictionary<WidgetSpec, WidgetSpec>(ReferenceEqualityComparer.Instance);
        foreach (var (standIn, original) in pairs) map[standIn] = original;
        return map;
    }

    [Fact]
    public void The_widgets_given_are_drawn_instead_of_the_themes_own()
    {
        using var folder = new TempTheme(Landscape + "  - { type: shape, shape: rect, at: [0, 0], size: [40, 40], style: { fill: \"#FF0000\" } }\n");
        using var theme = folder.Load();
        using var renderer = new ThemeRenderer(theme);
        var original = theme.Spec.Widgets[0];
        var moved = original with { Bounds = SKRect.Create(100, 0, 40, 40) };

        using (var preview = renderer.Render(TestSensors.Of(), TimeSpan.Zero, [moved], StandIns((moved, original))))
        {
            Pixels.AssertNear(SKColors.Red, At(preview, 120, 20));
            Pixels.AssertNear(Background, At(preview, 20, 20));
        }

        using var after = renderer.Render(TestSensors.Of(), TimeSpan.Zero);
        Pixels.AssertNear(SKColors.Red, At(after, 20, 20));
        Pixels.AssertNear(Background, At(after, 120, 20));
    }

    [Fact]
    public void A_moved_and_resized_video_widget_plays_its_clip_in_its_new_box()
    {
        using var folder = new TempTheme(Landscape + "  - { type: video, at: [100, 100], size: [320, 80], src: rgb.gif }\n");
        folder.AddFile("rgb.gif", GifWriter.Write(16, 4, Rgb, GifFrame.Solid(SKRectI.Create(16, 4), 0, 10)));
        using var theme = folder.Load();
        using var renderer = new ThemeRenderer(theme);
        var original = theme.Spec.Widgets[0];
        var moved = original with { Bounds = SKRect.Create(500, 200, 160, 40) };

        using var preview = renderer.Render(TestSensors.Of(), TimeSpan.Zero, [moved], StandIns((moved, original)));

        Pixels.AssertNear(SKColors.Red, At(preview, 501, 201));
        Pixels.AssertNear(SKColors.Red, At(preview, 658, 238));
        Pixels.AssertNear(Background, At(preview, 662, 220));
        Pixels.AssertNear(Background, At(preview, 580, 242));
        Pixels.AssertNear(Background, At(preview, 200, 140));
    }

    [Fact]
    public void A_widget_standing_in_eases_on_from_where_its_original_was()
    {
        using var folder = new TempTheme(Landscape +
            "  - { type: bar, at: [0, 0], size: [200, 20], source: x, smooth: 1000, style: { fill: \"#FF0000\", track: \"#000000\" } }\n");
        using var theme = folder.Load();
        using var renderer = new ThemeRenderer(theme);
        var original = theme.Spec.Widgets[0];
        var standIn = original with { };

        using (renderer.Render(TestSensors.Of(("x", 0)), TimeSpan.Zero)) { }
        using (renderer.Render(TestSensors.Of(("x", 100)), TimeSpan.FromSeconds(1), [standIn], StandIns((standIn, original)))) { }
        using var halfway = renderer.Render(TestSensors.Of(("x", 100)), TimeSpan.FromSeconds(1.5), [standIn], StandIns((standIn, original)));

        // Cubic ease-out is 87.5% of the way at half the duration: 175 of the bar's 200 pixels.
        Pixels.AssertNear(SKColors.Red, At(halfway, 170, 10));
        Pixels.AssertNear(SKColors.Black, At(halfway, 180, 10));
    }
}
