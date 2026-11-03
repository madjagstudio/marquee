using Marquee.Core.Themes.Editing;
using Marquee.Core.Themes.Parsing;
using Marquee.Editor.Model.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Editor.Model.Tests;

public class BackgroundGeometryTests
{
    static YamlPath P(int index = 0) => YamlPath.Parse($"background[{index}]");

    [Theory]
    [InlineData("landscape", 1920, 480)]
    [InlineData("portrait", 480, 1920)]
    public void Missing_geometry_follows_the_design_canvas(string orientation, int width, int height)
    {
        using var theme = TempTheme.With($"canvas: {{ orientation: {orientation} }}\nbackground: [{{ fill: '#123456' }}]\n");
        using var session = theme.Open();
        var geometry = BackgroundGeometry.Of(session);
        var layer = Assert.IsType<BackgroundRef>(geometry.Find(P()));

        Assert.Equal(SKRect.Create(width, height), layer.Bounds);
        Assert.Equal(0, layer.Rotate);
        Assert.Same(session.Theme!.Spec.Background[0], layer.Spec);
        Assert.True(layer.IsEditable);
        var frame = Assert.IsType<BoxFrame>(geometry.FrameOf(P()));
        Assert.Equal(layer.Bounds, frame.Box);
        Assert.Equal(SKMatrix.Identity, frame.ParentToCanvas);
        Assert.True(frame.CanRotate);
        Assert.Equal(9, frame.Handles(1).Count);
        Assert.Equal(P(), geometry.HitTest(new SKPoint(width / 2, height / 2))?.Path);
        Assert.Null(geometry.Find(YamlPath.Parse("widgets[0]")));
        Assert.Null(geometry.Find(P(1)));
        Assert.Null(geometry.FrameOf(P(1)));
    }

    [Fact]
    public void Corners_turn_about_the_box_center_and_hits_use_the_actual_rotated_box()
    {
        var geometry = Build("- { fill: '#123456', at: [100, 100], size: [100, 40], rotate: 90 }");
        var expected = new SKPoint[] { new(170, 70), new(170, 170), new(130, 170), new(130, 70) };
        Assert.Equal(expected, geometry.CornersOf(P()).Select(Round));
        Assert.NotNull(geometry.HitTest(new SKPoint(150, 80)));
        Assert.Null(geometry.HitTest(new SKPoint(110, 120)));

        geometry = Build("- { fill: '#123456', at: [100, 100], size: [100, 40], rotate: 45 }");
        Assert.NotNull(geometry.HitTest(new SKPoint(150, 120)));
        // This is inside the rotated AABB, but outside the rotated rectangle.
        Assert.Null(geometry.HitTest(new SKPoint(102, 72)));
    }

    [Theory]
    [InlineData("at: [-12.5, 8]", -12.5f, 8f, 1920f, 480f, 0f)]
    [InlineData("size: [120, 80]", 0f, 0f, 120f, 80f, 0f)]
    [InlineData("rotate: 30", 0f, 0f, 1920f, 480f, 30f)]
    public void Position_size_and_rotation_defaults_are_independent(string keys, float x, float y, float width, float height, float rotate)
    {
        var geometry = Build("- { fill: '#123456', " + keys + " }");
        var layer = geometry.Find(P())!;
        Assert.Equal(SKRect.Create(x, y, width, height), layer.Bounds);
        Assert.Equal(rotate, layer.Rotate);
        Assert.Equal(layer.Bounds, geometry.FrameOf(P())!.Box);
        Assert.Equal(rotate, geometry.FrameOf(P())!.Rotate);
    }

    [Fact]
    public void Slop_is_in_box_coordinates_and_never_extends_hits_outside_the_canvas()
    {
        var geometry = Build("- { fill: '#123456', at: [100, 100], size: [100, 40], rotate: 90 }");
        Assert.Null(geometry.HitTest(new SKPoint(172, 120)));
        Assert.NotNull(geometry.HitTest(new SKPoint(172, 120), 3));
        geometry = Build("- { fill: '#123456', at: [-100, -100], size: [2200, 800] }");
        foreach (var point in new SKPoint[] { new(-1, 50), new(50, -1), new(1921, 50), new(50, 481) })
            Assert.Null(geometry.HitTest(point, 10));
    }

    [Fact]
    public void Last_drawn_wins_and_hidden_or_locked_layers_are_skipped()
    {
        var geometry = Build("""
            - { fill: '#111111' }
            - { fill: '#222222', size: [100, 100] }
            - { fill: '#333333', hidden: true }
            - { fill: '#444444', locked: true }
            """);

        Assert.Equal(P(1), geometry.HitTest(new SKPoint(50, 50))?.Path);
        Assert.Equal(P(0), geometry.HitTest(new SKPoint(150, 150))?.Path);
        Assert.True(geometry.Find(P(2))!.Hidden);
        Assert.True(geometry.Find(P(3))!.Locked);
        Assert.Null(geometry.FrameOf(P(2)));
        Assert.Null(geometry.FrameOf(P(3)));
        Assert.Equal(4, geometry.CornersOf(P(2)).Length);
    }

    [Fact]
    public void Anchors_and_aliases_can_be_inspected_but_have_no_editing_handles()
    {
        var geometry = Build("- &sky { fill: '#123456', size: [100, 100] }\n- *sky");
        Assert.Equal(P(1), geometry.HitTest(new SKPoint(50, 50))?.Path);
        foreach (var index in new[] { 0, 1 })
        {
            Assert.False(geometry.Find(P(index))!.IsEditable);
            Assert.Null(geometry.FrameOf(P(index)));
            Assert.Equal(4, geometry.CornersOf(P(index)).Length);
        }
    }

    static BackgroundGeometry Build(string layers)
    {
        var document = LayoutDocument.Open("canvas: { orientation: landscape }\nbackground:\n" + layers + "\n");
        var spec = LayoutParser.Parse(document.Text);
        return BackgroundGeometry.Build(document, spec.Background, spec.Canvas.Size);
    }

    static SKPoint Round(SKPoint point) => new(MathF.Round(point.X, 3), MathF.Round(point.Y, 3));
}
