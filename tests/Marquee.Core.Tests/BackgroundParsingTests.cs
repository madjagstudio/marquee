using Marquee.Core.Themes;
using Marquee.Core.Themes.Parsing;
using Marquee.Core.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Core.Tests;

public class BackgroundParsingTests
{
    static IReadOnlyList<BackgroundLayer> Layers(string background) =>
        Layouts.Parse($"canvas: {{ orientation: landscape }}\nbackground:\n{background}").Background;

    static ThemeException LayerError(string background) =>
        Layouts.Error($"canvas: {{ orientation: landscape }}\nbackground:\n{background}");

    public static IEnumerable<object[]> GeometryCombinations()
    {
        foreach (var content in new[] { "fill: '#123456'", "image: picture.png", "video: clip.mp4", "shader: effect.sksl" })
            for (var keys = 0; keys < 8; keys++)
                yield return [content, (keys & 1) != 0, (keys & 2) != 0, (keys & 4) != 0];
    }

    [Theory]
    [MemberData(nameof(GeometryCombinations))]
    public void Common_geometry_is_independently_optional_and_resolves_against_the_canvas(
        string content, bool hasAt, bool hasSize, bool hasRotate)
    {
        var fields = content + (hasAt ? ", at: [-10.5, 20]" : "")
            + (hasSize ? ", size: [120.5, 80]" : "") + (hasRotate ? ", rotate: 30" : "");
        var layer = Layers($"  - {{ {fields} }}")[0];

        Assert.Equal(hasAt ? new SKPoint(-10.5f, 20) : (SKPoint?)null, layer.At);
        Assert.Equal(hasSize ? new SKSize(120.5f, 80) : (SKSize?)null, layer.Size);
        Assert.Equal(hasRotate ? 30f : 0f, layer.Rotate);
        Assert.Equal(hasAt || hasSize || hasRotate, layer.HasPlacement);
        foreach (var canvas in new[] { SKRect.Create(480, 1920), SKRect.Create(1920, 480), SKRect.Create(7, 11, 480, 1920) })
            Assert.Equal(SKRect.Create(canvas.Left + (hasAt ? -10.5f : 0), canvas.Top + (hasAt ? 20 : 0),
                hasSize ? 120.5f : canvas.Width, hasSize ? 80 : canvas.Height), layer.ResolveBounds(canvas));

        if (!hasAt && !hasSize && !hasRotate)
            Assert.Equal(layer, layer with { At = null, Size = null, Rotate = 0 });
    }

    [Theory]
    [InlineData("at: [0, 0]")]
    [InlineData("size: [1920, 480]")]
    public void Explicit_default_box_counts_as_placement(string geometry) =>
        Assert.True(Layers($"  - {{ fill: '#123456', {geometry} }}")[0].HasPlacement);

    [Fact]
    public void Explicit_zero_rotation_alone_is_not_placement() =>
        Assert.False(Layers("  - { fill: '#123456', rotate: 0 }")[0].HasPlacement);

    [Theory]
    [InlineData(1, 8192, -360)]
    [InlineData(8192, 1, 360)]
    public void Geometry_bounds_are_inclusive(float width, float height, float rotate)
    {
        var layer = Layers($"  - {{ fill: '#123456', size: [{width}, {height}], rotate: {rotate} }}")[0];
        Assert.Equal(new SKSize(width, height), layer.Size);
        Assert.Equal(rotate, layer.Rotate);
    }

    [Theory]
    [InlineData("at", "3", "at must be a pair of numbers like [10, 20]")]
    [InlineData("at", "{ x: 1, y: 2 }", "at must be a pair of numbers like [10, 20]")]
    [InlineData("at", "[1]", "at must be a pair of numbers like [10, 20]")]
    [InlineData("at", "[1, 2, 3]", "at must be a pair of numbers like [10, 20]")]
    [InlineData("size", "3", "background layer size must be a list")]
    [InlineData("size", "{ width: 1, height: 2 }", "background layer size must be a list")]
    [InlineData("size", "[1]", "background layer size must have two numbers")]
    [InlineData("size", "[1, 2, 3]", "background layer size must have two numbers")]
    [InlineData("size", "[0, 1]", "background layer width must be between 1 and 8192")]
    [InlineData("size", "[1, 0]", "background layer height must be between 1 and 8192")]
    [InlineData("size", "[-1, 1]", "background layer width must be between 1 and 8192")]
    [InlineData("size", "[1, -1]", "background layer height must be between 1 and 8192")]
    [InlineData("size", "[8193, 1]", "background layer width must be between 1 and 8192")]
    [InlineData("size", "[1, 8193]", "background layer height must be between 1 and 8192")]
    [InlineData("rotate", "-360.5", "rotate must be between -360 and 360")]
    [InlineData("rotate", "360.5", "rotate must be between -360 and 360")]
    public void Invalid_geometry_has_a_source_location(string key, string value, string reason)
    {
        var error = LayerError($"  - fill: '#123456'\n    {key}: {value}");
        Assert.Equal(reason, error.Reason);
        Assert.Equal(4, error.Line);
    }

    public static IEnumerable<object[]> InvalidGeometryNumbers()
    {
        foreach (var value in new[] { "nope", "NaN", "Infinity", "-Infinity", ".nan", ".inf", "-.inf", "1e39", "-1e39", "1e309" })
        {
            yield return ["at", $"[{value}, 1]", "at"];
            yield return ["at", $"[1, {value}]", "at"];
            yield return ["size", $"[{value}, 1]", "background layer width"];
            yield return ["size", $"[1, {value}]", "background layer height"];
            yield return ["rotate", value, "rotate"];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidGeometryNumbers))]
    public void Geometry_rejects_non_numbers_non_finite_numbers_and_float_overflow(string key, string value, string what)
    {
        var error = LayerError($"  - image: picture.png\n    {key}: {value}");
        Assert.StartsWith(what, error.Reason);
        Assert.Equal(4, error.Line);
    }

    [Fact]
    public void Size_reports_the_invalid_components_line()
    {
        var error = LayerError("  - fill: '#123456'\n    size:\n      - 1\n      - 8193");
        Assert.Equal("background layer height must be between 1 and 8192", error.Reason);
        Assert.Equal(6, error.Line);
    }

    [Fact]
    public void Layers_keep_their_order_and_defaults()
    {
        var layers = Layers("""
              - fill: "#101018"
              - image: art/sky.png
            """);

        var fill = Assert.IsType<FillLayer>(layers[0]);
        Assert.Equal(new SolidPaint(new SKColor(0x10, 0x10, 0x18)), fill.Paint);
        Assert.Equal(1f, fill.Opacity);
        Assert.Equal(SKBlendMode.SrcOver, fill.Blend);
        Assert.Equal(new ImageLayer("art/sky.png", ImageFit.Cover, 1f, SKBlendMode.SrcOver), layers[1]);
    }

    [Fact]
    public void At_most_16_layers()
    {
        Assert.Equal(16, Layers(string.Concat(Enumerable.Repeat("  - fill: \"#000\"\n", 16))).Count);

        var ex = LayerError(string.Concat(Enumerable.Repeat("  - fill: \"#000\"\n", 17)));

        Assert.Equal("a background can have at most 16 layers", ex.Reason);
        Assert.Equal(19, ex.Line); // the 17th layer
    }

    [Fact]
    public void Image_layer_options()
    {
        var layer = Layers("""
              - image: sky.png
                fit: contain
                opacity: 0.5
                blend: screen
            """)[0];

        Assert.Equal(new ImageLayer("sky.png", ImageFit.Contain, 0.5f, SKBlendMode.Screen), layer);
    }

    [Fact]
    public void Video_layer_defaults_match_images()
    {
        var layer = Layers("  - video: clips/rain.mp4\n")[0];

        Assert.Equal(new VideoLayer("clips/rain.mp4", ImageFit.Cover, 1f, SKBlendMode.SrcOver), layer);
    }

    [Fact]
    public void Video_layer_options()
    {
        var layer = Layers("""
              - video: clips/rain.mp4
                fit: stretch
                opacity: 0.8
                blend: screen
            """)[0];

        Assert.Equal(new VideoLayer("clips/rain.mp4", ImageFit.Stretch, 0.8f, SKBlendMode.Screen), layer);
    }

    [Theory]
    [InlineData("a.mp4")]
    [InlineData("a.M4V")]
    [InlineData("a.mov")]
    [InlineData("a.WMV")]
    [InlineData("loops/a.gif")]
    [InlineData("a.Webp")]
    public void Video_extensions_are_case_insensitive(string path) =>
        Assert.Equal(path, Assert.IsType<VideoLayer>(Layers($"  - video: {path}\n")[0]).Path);

    [Fact]
    public void At_most_2_video_layers()
    {
        // Each video layer decodes on its own thread and holds frames in memory; other layers don't count.
        Assert.Equal(2, Layers("  - video: a.mp4\n  - fill: \"#000\"\n  - video: b.gif\n").Count(l => l is VideoLayer));

        var ex = LayerError("  - video: a.mp4\n  - fill: \"#000\"\n  - video: b.gif\n  - video: c.webp\n");

        Assert.Equal("a background can have at most 2 video layers", ex.Reason);
        Assert.Equal(6, ex.Line); // the third video layer
    }

    [Fact]
    public void Linear_gradient_with_angle()
    {
        var fill = (FillLayer)Layers("""
              - fill: { linear: ["#000000", "#2040FF"], angle: 90 }
            """)[0];

        var gradient = Assert.IsType<LinearGradientPaint>(fill.Paint);
        Assert.Equal(new[] { SKColors.Black, new SKColor(0x20, 0x40, 0xFF) }, gradient.Colors);
        Assert.Equal(90f, gradient.Angle);
    }

    [Fact]
    public void Radial_gradient()
    {
        var fill = (FillLayer)Layers("""
              - fill: { radial: ["#FFFFFF", "#00000000", "#000"] }
            """)[0];

        Assert.Equal(3, Assert.IsType<RadialGradientPaint>(fill.Paint).Colors.Length);
    }

    [Theory]
    [InlineData("  - opacity: 1", 3, "background layer needs one of: fill, image, shader, video")]
    [InlineData("  - fill: \"#000\"\n    image: a.png", 3, "background layer can only have one of: fill, image")]
    [InlineData("  - fill: #000000", 3, "fill is empty. Quote colors, e.g. \"#FF0000\": an unquoted # starts a YAML comment")]
    [InlineData("  - fill: red", 3, "fill: 'red' is not a color. Use \"#RRGGBB\", \"#RRGGBBAA\" or \"transparent\"")]
    [InlineData("  - fill: \"#000\"\n    opacity: 2", 4, "background layer opacity must be between 0 and 1")]
    [InlineData("  - fill: \"#000\"\n    blend: burn", 4, "blend must be one of: normal, multiply, screen, overlay, darken, lighten, add; not 'burn'")]
    [InlineData("  - fill: \"#000\"\n    fit: cover", 4, "fit only applies to image and video layers")]
    [InlineData("  - video: a.mp4\n    uniforms: { a: 1 }", 4, "uniforms only applies to shader layers")]
    [InlineData("  - video: a.mp4\n    scale: 0.5", 4, "scale only applies to shader layers")]
    [InlineData("  - video: a.mp4\n    fit: tile", 4, "fit must be one of: cover, contain, stretch, none; not 'tile'")]
    [InlineData("  - video: clips/rain.avi", 3, "video must be a .mp4, .m4v, .mov, .wmv, .gif or .webp file, not 'clips/rain.avi'")]
    [InlineData("  - video: clips/rain", 3, "video must be a .mp4, .m4v, .mov, .wmv, .gif or .webp file, not 'clips/rain'")]
    [InlineData("  - video: [a.mp4]", 3, "video must be a single value, not a list or mapping")]
    [InlineData("  - image: a.png\n    fit: tile", 4, "fit must be one of: cover, contain, stretch, none; not 'tile'")]
    [InlineData("  - fill: { linear: [\"#000\"] }", 3, "fill.linear needs at least two colors")]
    [InlineData("  - fill: { radial: [\"#000\", \"#fff\"], angle: 45 }", 3, "fill: angle only applies to linear gradients")]
    [InlineData("  - fill: { linear: [\"#000\", \"#fff\"], angle: 1e39 }", 3, "fill.angle is too large")]
    [InlineData("  - fill: { conic: [\"#000\", \"#fff\"] }", 3, "Unknown key 'conic' in fill. Expected one of: linear, radial, angle, stops, center, radius")]
    [InlineData("  - fill: \"#000\"\n    unknown: 3", 4, "Unknown key 'unknown' in background layer. Expected one of: fill, image, shader, video, fit, uniforms, scale, opacity, blend, hidden, locked, name, at, size, rotate")]
    public void Layer_errors(string background, int line, string reason)
    {
        var ex = LayerError(background);

        Assert.Equal(reason, ex.Reason);
        Assert.Equal(line, ex.Line);
    }

    [Fact]
    public void Background_must_be_a_list() =>
        Assert.Equal("background must be a list", Layouts.Error("canvas: { orientation: landscape }\nbackground: \"#000\"").Reason);

    [Theory]
    [InlineData("#F00", 255, 0, 0, 255)]
    [InlineData("#00FF00", 0, 255, 0, 255)]
    [InlineData("#0000FF80", 0, 0, 255, 0x80)]
    [InlineData("#abcdef", 0xAB, 0xCD, 0xEF, 255)]
    [InlineData("transparent", 0, 0, 0, 0)]
    public void Colors_are_css_hex(string text, int r, int g, int b, int a)
    {
        Assert.True(PaintParser.TryParseColor(text, out var color));
        Assert.Equal(new SKColor((byte)r, (byte)g, (byte)b, (byte)a), color);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("FF0000")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void Invalid_colors_are_rejected(string text) => Assert.False(PaintParser.TryParseColor(text, out _));
}
