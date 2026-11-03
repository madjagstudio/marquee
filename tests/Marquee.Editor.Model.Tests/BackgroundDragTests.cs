using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Editor.Model.Tests;

public class BackgroundDragTests
{
    const string Layout = "canvas: { orientation: landscape }\nbackground:\n  - { fill: '#FF0000', at: [100, 100], size: [200, 100] }\n";
    static readonly YamlPath Layer = YamlPath.Parse("background[0]");
    static BoxFrame Frame(EditorSession session) => BackgroundGeometry.Of(session).FrameOf(Layer)!;
    static BackgroundPlacement Placement(EditorSession session) => session.PreviewBackgroundPlacement!.Value;

    [Fact]
    public void A_background_move_previews_without_writing_and_cancel_restores_it()
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = Assert.IsType<CanvasDrag>(CanvasDrag.MoveBackground(session, Layer, new SKPoint(150, 150)));
        drag.Update(new SKPoint(180, 170), DragKeys.Alt, 1);
        Assert.Equal(SKRect.Create(130, 120, 200, 100), Placement(session).Bounds);
        Assert.Equal(Layout, session.Document.Text);
        drag.Cancel();
        Assert.False(session.IsPreviewing);
        Assert.Null(session.PreviewBackgroundPlacement);
        Assert.Equal(Layout, session.Document.Text);
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void Moves_are_absolute_and_commit_as_one_undoable_step()
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = CanvasDrag.MoveBackground(session, Layer, new SKPoint(150, 150))!;
        drag.Update(new SKPoint(180, 170), DragKeys.Alt, 1);
        drag.Update(new SKPoint(190, 180), DragKeys.Alt, 1);
        drag.Commit();
        Assert.Equal(Layout.Replace("[100, 100]", "[140, 130]"), session.Document.Text);
        Assert.Equal(1, session.History.Count);
        Assert.Equal("Move", session.History.NextUndo!.Label);
        var changed = session.Document.Text;
        Assert.True(session.Undo());
        Assert.Equal(Layout, session.Document.Text);
        Assert.True(session.Redo());
        Assert.Equal(changed, session.Document.Text);
    }

    [Theory]
    [InlineData(SelectionHandle.TopLeft, -50, -20, 50, 80, 250, 120)]
    [InlineData(SelectionHandle.Top, 0, -20, 100, 80, 200, 120)]
    [InlineData(SelectionHandle.TopRight, 50, -20, 100, 80, 250, 120)]
    [InlineData(SelectionHandle.Right, 50, 0, 100, 100, 250, 100)]
    [InlineData(SelectionHandle.BottomRight, 50, 20, 100, 100, 250, 120)]
    [InlineData(SelectionHandle.Bottom, 0, 20, 100, 100, 200, 120)]
    [InlineData(SelectionHandle.BottomLeft, -50, 20, 50, 100, 250, 120)]
    [InlineData(SelectionHandle.Left, -50, 0, 50, 100, 250, 100)]
    public void All_handles_resize_from_the_opposite_edge(SelectionHandle handle, float dx, float dy,
        float x, float y, float width, float height)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var frame = Frame(session);
        // A grab slightly off the handle must not make the edge jump.
        var start = frame.Handles(1).Single(h => h.Handle == handle).At + new SKPoint(1, 1);
        var drag = CanvasDrag.GrabBackground(session, Layer, frame, handle, start)!;
        drag.Update(start + new SKPoint(dx, dy), DragKeys.Alt, 1);
        Assert.Equal(SKRect.Create(x, y, width, height), Placement(session).Bounds);
        drag.Commit();
        Assert.Equal("Resize", session.History.NextUndo!.Label);
        Assert.Equal(1, session.History.Count);
    }

    [Theory]
    [InlineData(SelectionHandle.TopLeft)]
    [InlineData(SelectionHandle.Right)]
    [InlineData(SelectionHandle.Rotate)]
    public void Fractional_geometry_survives_a_click_small_motion_and_return_to_origin(SelectionHandle handle)
    {
        var yaml = Layout.Replace("[100, 100]", "[100.5, 100.5]").Replace("[200, 100]", "[200.5, 100.5], rotate: 30.5");
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        var frame = Frame(session);
        var start = frame.Handles(1).Single(h => h.Handle == handle).At;
        var drag = CanvasDrag.GrabBackground(session, Layer, frame, handle, start)!;
        drag.Update(start, DragKeys.None, 2);
        drag.Update(start + new SKPoint(.5f, -.5f), DragKeys.None, 2);
        drag.Commit();
        Assert.Equal(yaml, session.Document.Text);
        Assert.Equal(0, session.History.Count);

        drag = CanvasDrag.GrabBackground(session, Layer, frame, handle, start)!;
        drag.Update(start + new SKPoint(40, 40), DragKeys.Alt, 1);
        drag.Update(start, DragKeys.None, 1);
        drag.Commit();
        Assert.Equal(yaml, session.Document.Text);
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void A_move_with_no_motion_or_returned_to_origin_is_no_step()
    {
        var yaml = Layout.Replace("[100, 100]", "[100.5, 100.5]");
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        var drag = CanvasDrag.MoveBackground(session, Layer, SKPoint.Empty)!;
        drag.Commit();
        Assert.Equal(0, session.History.Count);
        drag = CanvasDrag.MoveBackground(session, Layer, SKPoint.Empty)!;
        drag.Update(new SKPoint(30, 20), DragKeys.Alt, 1);
        drag.Update(SKPoint.Empty, DragKeys.None, 1);
        drag.Commit();
        Assert.Equal(yaml, session.Document.Text);
        Assert.Equal(0, session.History.Count);
    }

    [Theory]
    [InlineData(false, -10000, -10000, 8192, 8192)]
    [InlineData(true, -10000, -10000, 8192, 4096)]
    [InlineData(false, 10000, 10000, 1, 1)]
    [InlineData(true, 10000, 10000, 2, 1)]
    public void Sizes_are_clamped_before_placement_with_proportions_when_requested(bool shift, float x, float y, float w, float h)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = CanvasDrag.GrabBackground(session, Layer, Frame(session), SelectionHandle.TopLeft, new SKPoint(100, 100))!;
        drag.Update(new SKPoint(x, y), DragKeys.Alt | (shift ? DragKeys.Shift : DragKeys.None), 1);
        Assert.Equal(SKRect.Create(300 - w, 200 - h, w, h), Placement(session).Bounds);
        drag.Commit();
        Assert.False(session.IsPaused);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    public void A_rotated_resize_keeps_the_opposite_corner_fixed_and_does_not_snap(float rotation)
    {
        using var theme = TempTheme.With(Layout.Replace("size: [200, 100]", $"size: [200, 100], rotate: {rotation}"));
        using var session = theme.Open();
        var frame = Frame(session);
        var start = frame.ToCanvas.MapPoint(100, 100);
        var fixedCorner = frame.ToCanvas.MapPoint(300, 200);
        var drag = CanvasDrag.GrabBackground(session, Layer, frame, SelectionHandle.TopLeft, start)!;
        Assert.Empty(drag.Update(frame.ToCanvas.MapPoint(-10000, -10000), DragKeys.None, 1));
        var placement = Placement(session);
        var after = new BoxFrame(placement.Bounds, placement.Rotate, SKMatrix.Identity);
        Assert.InRange(SKPoint.Distance(fixedCorner, after.ToCanvas.MapPoint(placement.Bounds.Right, placement.Bounds.Bottom)), 0, .72f);
        Assert.Equal(new SKSize(8192, 8192), placement.Bounds.Size);
    }

    [Fact]
    public void Shift_resizes_about_the_fixed_edge_and_midline()
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = CanvasDrag.GrabBackground(session, Layer, Frame(session), SelectionHandle.Right, new SKPoint(300, 150))!;
        drag.Update(new SKPoint(400, 150), DragKeys.Shift, 1);
        Assert.Equal(SKRect.Create(100, 75, 300, 150), Placement(session).Bounds);
    }

    [Fact]
    public void An_upside_down_resize_does_not_apply_upright_snap_offsets()
    {
        using var theme = TempTheme.With(Layout.Replace("size: [200, 100]", "size: [200, 100], rotate: 180") +
            "widgets:\n  - { type: shape, shape: rect, at: [300, 300], size: [40, 40] }\n");
        using var session = theme.Open();
        var frame = Frame(session);
        var start = frame.ToCanvas.MapPoint(300, 150);
        var drag = CanvasDrag.GrabBackground(session, Layer, frame, SelectionHandle.Right, start)!;
        Assert.Empty(drag.Update(frame.ToCanvas.MapPoint(397, 150), DragKeys.None, 1));
        Assert.Equal(297, Placement(session).Bounds.Width);
    }

    [Theory]
    [InlineData(DragKeys.None, 960)]
    [InlineData(DragKeys.Alt, 957)]
    public void An_upright_resize_snaps_only_the_dragged_edge_unless_alt_is_held(DragKeys keys, float right)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = CanvasDrag.GrabBackground(session, Layer, Frame(session), SelectionHandle.Right, new SKPoint(300, 150))!;
        var guides = drag.Update(new SKPoint(957, 150), keys, 1);
        Assert.Equal(right, Placement(session).Bounds.Right);
        Assert.Equal(100, Placement(session).Bounds.Left);
        Assert.Equal(keys == DragKeys.None, guides.Count > 0);
    }

    [Theory]
    [InlineData(DragKeys.Shift, 45)]
    [InlineData(DragKeys.None, 50)]
    public void Rotation_is_absolute_and_shift_snaps_to_fifteen_degrees(DragKeys keys, float expected)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var drag = CanvasDrag.GrabBackground(session, Layer, Frame(session), SelectionHandle.Rotate, new SKPoint(200, 50))!;
        drag.Update(new SKPoint(300, 150), keys, 1);
        drag.Update(new SKPoint(200 + 100 * MathF.Sin(50 * MathF.PI / 180), 150 - 100 * MathF.Cos(50 * MathF.PI / 180)), keys, 1);
        Assert.Equal(expected, Placement(session).Rotate);
        drag.Commit();
        Assert.Equal("Rotate", session.History.NextUndo!.Label);
        Assert.Equal(expected, BackgroundGeometry.Of(session).Find(Layer)!.Rotate);
        var changed = session.Document.Text;
        Assert.True(session.Undo());
        Assert.Equal(Layout, session.Document.Text);
        Assert.Equal(0, BackgroundGeometry.Of(session).Find(Layer)!.Rotate);
        Assert.True(session.Redo());
        Assert.Equal(changed, session.Document.Text);
        Assert.Equal(expected, BackgroundGeometry.Of(session).Find(Layer)!.Rotate);
    }

    [Fact]
    public void Move_snaps_to_canvas_and_visible_widgets_but_alt_bypasses_it()
    {
        using var theme = TempTheme.With(Layout + "widgets:\n  - { type: shape, shape: rect, at: [600, 300], size: [40, 40] }\n");
        using var session = theme.Open();
        var drag = CanvasDrag.MoveBackground(session, Layer, new SKPoint(150, 150))!;
        var guides = drag.Update(new SKPoint(1013, 150), DragKeys.None, 1);
        Assert.Contains(new SnapGuide(new SKPoint(960, 0), new SKPoint(960, 480)), guides);
        Assert.Equal(960, Placement(session).Bounds.Left);
        Assert.Empty(drag.Update(new SKPoint(1013, 150), DragKeys.Alt, 1));
        Assert.Equal(963, Placement(session).Bounds.Left);
        Assert.NotEmpty(drag.Update(new SKPoint(653, 150), DragKeys.None, 1));
        Assert.Equal(600, Placement(session).Bounds.Left);
        Assert.Empty(drag.Update(new SKPoint(160, 160), DragKeys.None, 1));
    }

    [Theory]
    [InlineData("hidden: true")]
    [InlineData("locked: true")]
    public void Hidden_and_locked_layers_offer_no_drag(string flag)
    {
        using var theme = TempTheme.With(Layout.Replace("size: [200, 100]", $"size: [200, 100], {flag}"));
        using var session = theme.Open();
        Assert.Null(CanvasDrag.MoveBackground(session, Layer, SKPoint.Empty));
        Assert.Null(CanvasDrag.GrabBackground(session, Layer, new BoxFrame(SKRect.Create(100, 100, 200, 100), 0, SKMatrix.Identity), SelectionHandle.Right, SKPoint.Empty));
        Assert.Throws<InvalidOperationException>(() => session.BeginBackgroundPreview(Layer));
        Assert.False(session.IsPreviewing);
    }

    [Fact]
    public void Aliased_and_paused_layers_cannot_be_dragged()
    {
        using var theme = TempTheme.With("canvas: { orientation: landscape }\nbackground:\n  - &red { fill: '#FF0000' }\n  - *red\n");
        using var session = theme.Open();
        Assert.Null(CanvasDrag.MoveBackground(session, Layer, SKPoint.Empty));
        Assert.Null(CanvasDrag.MoveBackground(session, YamlPath.Parse("background[1]"), SKPoint.Empty));
        using var pausedTheme = TempTheme.With(Layout.Replace("'#FF0000'", "bad-color"));
        using var paused = pausedTheme.Open();
        Assert.Throws<InvalidOperationException>(() => paused.BeginBackgroundPreview(Layer));
        Assert.Throws<InvalidOperationException>(() => CanvasDrag.MoveBackground(paused, Layer, SKPoint.Empty));
        Assert.Throws<InvalidOperationException>(() => CanvasDrag.GrabBackground(paused, Layer,
            new BoxFrame(SKRect.Create(100, 100, 200, 100), 0, SKMatrix.Identity), SelectionHandle.Right, SKPoint.Empty));
    }
}
