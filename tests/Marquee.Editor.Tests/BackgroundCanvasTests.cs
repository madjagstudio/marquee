using System.Windows.Input;
using Marquee.Core.Themes;
using Marquee.Editor.Model;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;
using SkiaSharp;
using static Marquee.Editor.Tests.TestSupport.OpenEditor;

namespace Marquee.Editor.Tests;

public class BackgroundCanvasTests
{
    const string Box = "canvas: { orientation: landscape }\nbackground:\n  - { fill: '#FF0000', at: [100, 100], size: [200, 100] }\n";

    [Fact]
    public void Bom_theme_opens_previews_commits_and_nudges_without_losing_the_bom() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var yaml = "\uFEFF" + Box;
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", yaml));
        editor.Zoom(1, 1);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(230, 170), ModifierKeys.Alt);
        Assert.Equal(SKRect.Create(130, 120, 200, 100), editor.Session.PreviewBackgroundPlacement!.Value.Bounds);
        editor.Canvas.PointerUp(editor.View(230, 170), ModifierKeys.Alt);
        editor.Canvas.KeyDown(Key.Right, ModifierKeys.None);
        Assert.StartsWith("\uFEFF", editor.Session.Document.Text);
        Assert.Contains("at: [131, 120]", editor.Session.Document.Text);
        Assert.False(editor.Session.IsPaused);
        editor.Model.Undo();
        editor.Model.Undo();
        Assert.Equal(yaml, editor.Session.Document.Text);
    });

    [Theory]
    [InlineData(0.05, 1.5)]
    [InlineData(0.37, 1)]
    [InlineData(1.2, 1.5)]
    [InlineData(8, 1)]
    public void Tiny_background_uses_three_view_units_of_hit_slop(double zoom, double dpi) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box.Replace("[200, 100]", "[1, 1]")));
        editor.Zoom(zoom, dpi);
        var edge = editor.View(101, 100.5f);
        var outside = new System.Windows.Point(edge.X + 4, edge.Y);
        editor.Canvas.PointerDown(outside, ModifierKeys.None, 1);
        editor.Canvas.PointerUp(outside, ModifierKeys.None);
        Assert.Empty(editor.Session.Selection);
        var inside = new System.Windows.Point(edge.X + 2, edge.Y);
        editor.Canvas.PointerDown(inside, ModifierKeys.None, 1);
        editor.Canvas.PointerUp(inside, ModifierKeys.None);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        Assert.Equal(0, editor.Session.History.Count);
    });

    [Fact]
    public void Image_background_canvas_workflow_survives_undo_save_and_reopen() => Sta.Run(() =>
    {
        const string layout = """
            canvas: { orientation: landscape }
            background:
              - { fill: '#00FF00' }
              - { image: picture.png, fit: stretch, at: [100, 100], size: [200, 100] }
            widgets:
              - { type: shape, shape: rect, at: [440, 230], size: [20, 20], style: { fill: '#0000FF' } }
            """;
        using var environment = new TestEnvironment(new FakeClock());
        var folder = environment.AddTheme("mine", layout);
        TestEnvironment.WritePng(Path.Combine(folder, "picture.png"));
        var path = P("background[1]");
        string saved;
        using (var editor = new OpenEditor(environment, folder))
        {
            editor.Zoom(1, 1.5);
            Click(editor, 200, 150);
            Assert.Equal(path, editor.Session.SelectedLayer);
            Assert.Equal(9, editor.Canvas.Overlay.Handles.Count);

            void Preview(System.Windows.Point from, System.Windows.Point to, SKRect bounds, float rotation, int x, int y)
            {
                var before = editor.Session.Document.Text;
                editor.Canvas.PointerDown(from, ModifierKeys.None, 1);
                editor.Canvas.PointerMove(to, ModifierKeys.Alt);
                Assert.Equal(bounds, editor.Session.PreviewBackgroundPlacement!.Value.Bounds);
                Assert.Equal(rotation, editor.Session.PreviewBackgroundPlacement.Value.Rotate);
                Assert.Equal(before, editor.Session.Document.Text);
                Assert.Equal(layout, File.ReadAllText(Path.Combine(folder, "layout.yaml")));
                AssertPixel(editor, x, y, SKColors.Orange);
                AssertPixel(editor, 450, 240, SKColors.Blue);
                AssertPixel(editor, 20, 20, SKColors.Lime);
                var corners = rotation == 0
                    ? new SKPoint[] { new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top),
                        new(bounds.Right, bounds.Bottom), new(bounds.Left, bounds.Bottom) }
                    : [new(540, 90), new(540, 390), new(360, 390), new(360, 90)];
                var outline = Assert.Single(editor.Canvas.Overlay.Outlines);
                Assert.Equal(4, outline.Count);
                for (var i = 0; i < corners.Length; i++)
                {
                    var expected = editor.Canvas.Transform.ToView(corners[i]);
                    Assert.InRange(Math.Abs(expected.X - outline[i].X), 0, 0.0001);
                    Assert.InRange(Math.Abs(expected.Y - outline[i].Y), 0, 0.0001);
                }
                editor.Canvas.PointerUp(to, ModifierKeys.Alt);
                Assert.False(editor.Session.IsPreviewing);
            }

            Preview(editor.View(200, 150), editor.View(400, 200), SKRect.Create(300, 150, 200, 100), 0, 400, 200);
            AssertPixel(editor, 200, 150, SKColors.Lime);
            Preview(editor.Canvas.Overlay.Handles[4].At, editor.View(600, 330), SKRect.Create(300, 150, 300, 180), 0, 580, 240);
            Preview(editor.Canvas.Overlay.Handles.Single(handle => handle.IsRotate).At, editor.View(650, 240),
                SKRect.Create(300, 150, 300, 180), 90, 450, 280);
            AssertPixel(editor, 580, 240, SKColors.Lime); // Rotation carries the clip with the image.
            Assert.Equal(3, editor.Session.History.Count);
            saved = editor.Session.Document.Text;

            // A covered background is reachable from Layers; ordinary clicks still select the widget.
            editor.Canvas.KeyDown(Key.Escape, ModifierKeys.None);
            Click(editor, 450, 240);
            Assert.Equal(P("widgets[0]"), Assert.Single(editor.Session.Selection));
            editor.Model.Layers.SelectBackground(1);
            Assert.Equal(path, Assert.Single(editor.Session.Selection));

            editor.Canvas.PointerDown(editor.View(450, 280), ModifierKeys.None, 1);
            editor.Canvas.PointerMove(editor.View(900, 300), ModifierKeys.Alt);
            AssertPixel(editor, 900, 300, SKColors.Orange);
            AssertPixel(editor, 450, 280, SKColors.Lime);
            editor.Canvas.KeyDown(Key.Escape, ModifierKeys.None);
            Assert.False(editor.Session.IsPreviewing);
            Assert.Equal(saved, editor.Session.Document.Text);
            Assert.Equal(3, editor.Session.History.Count);
            AssertPixel(editor, 450, 280, SKColors.Orange);
            AssertPixel(editor, 900, 300, SKColors.Lime);

            for (var i = 0; i < 3; i++) editor.Model.Undo();
            Assert.Equal(layout, editor.Session.Document.Text);
            AssertPixel(editor, 200, 150, SKColors.Orange);
            for (var i = 0; i < 3; i++) editor.Model.Redo();
            Assert.Equal(saved, editor.Session.Document.Text);
            AssertPixel(editor, 450, 280, SKColors.Orange);
            Assert.True(editor.Workspace.Flush(), editor.Workspace.Autosaver!.State.ToString());
            // Close through the shell before reopening, releasing its watcher and theme lock.
            Assert.True(editor.Model.TryClose());
            Assert.Equal(saved, File.ReadAllText(Path.Combine(folder, "layout.yaml")));
        }

        using var reopened = new OpenEditor(environment, folder);
        reopened.Zoom(1, 1.5);
        var image = Assert.IsType<ImageLayer>(reopened.Session.Theme!.Spec.Background[1]);
        Assert.Equal(new SKPoint(300, 150), image.At);
        Assert.Equal(new SKSize(300, 180), image.Size);
        Assert.Equal(90, image.Rotate);
        Assert.Null(reopened.Session.Theme.Spec.Background[0].At);
        Assert.Null(reopened.Session.Theme.Spec.Background[0].Size);
        Assert.Equal(saved, reopened.Session.Document.Text);
        reopened.Model.Layers.SelectBackground(1);
        Assert.Equal(9, reopened.Canvas.Overlay.Handles.Count);
        AssertPixel(reopened, 450, 280, SKColors.Orange);
        AssertPixel(reopened, 450, 240, SKColors.Blue);
        AssertPixel(reopened, 580, 240, SKColors.Lime);
    });

    static void AssertPixel(OpenEditor editor, int x, int y, SKColor expected)
    {
        using var image = editor.Session.RenderFrame(TimeSpan.Zero);
        using var pixels = SKBitmap.FromImage(image!);
        Assert.Equal(expected, pixels.GetPixel(x, y));
    }

    [Fact]
    public void A_layer_selected_in_the_list_keeps_selection_when_its_handle_is_pressed() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom(1, 1);
        var path = P("background[0]");
        editor.Model.Layers.SelectBackground(0);
        Assert.Equal(9, editor.Canvas.Overlay.Handles.Count);
        editor.Canvas.PointerDown(editor.View(300, 200), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(350, 220), ModifierKeys.Alt);
        Assert.Equal(path, editor.Session.SelectedLayer);
        Assert.Equal(editor.View(350, 220), editor.Canvas.Overlay.Outlines[0][2]);
        Assert.Equal(Box, editor.Session.Document.Text);
        editor.Canvas.PointerUp(editor.View(350, 220), ModifierKeys.Alt);
        Assert.Contains("size: [250, 120]", editor.Session.Document.Text);
        Assert.Equal(1, editor.Session.History.Count);
        var changed = editor.Session.Document.Text;
        editor.Model.Undo();
        Assert.Equal(Box, editor.Session.Document.Text);
        editor.Model.Redo();
        Assert.Equal(changed, editor.Session.Document.Text);
        Assert.Equal(path, editor.Session.SelectedLayer);
    });

    [Theory]
    [InlineData(0.05, 1.5)]
    [InlineData(0.37, 1)]
    [InlineData(1.2, 1.5)]
    [InlineData(8, 1)]
    public void Canvas_selection_moves_in_theme_pixels_and_preview_matches_render(double zoom, double dpi) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom(zoom, dpi);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        editor.Canvas.PointerMove(editor.View(500, 350), ModifierKeys.Alt);
        Assert.True(editor.Canvas.IsDragging);
        Assert.Equal(SKRect.Create(400, 300, 200, 100), editor.Session.PreviewBackgroundPlacement!.Value.Bounds);
        Assert.Equal(editor.View(400, 300), editor.Canvas.Overlay.Outlines[0][0]);
        using var image = editor.Session.RenderFrame(TimeSpan.Zero);
        using var pixels = SKBitmap.FromImage(image!);
        Assert.Equal(SKColors.Red, pixels.GetPixel(500, 350));
        Assert.Equal(SKColors.Black, pixels.GetPixel(200, 150));
        Assert.Equal(Box, editor.Session.Document.Text);
        editor.Canvas.PointerUp(editor.View(500, 350), ModifierKeys.Alt);
        Assert.Contains("at: [400, 300]", editor.Session.Document.Text);
        Assert.Equal(1, editor.Session.History.Count);
        editor.Model.Undo();
        Assert.Equal(Box, editor.Session.Document.Text);
        Assert.Equal(editor.View(100, 100), editor.Canvas.Overlay.Outlines[0][0]);
    });

    [Theory]
    [InlineData(0.05, 1.5)]
    [InlineData(0.37, 1)]
    [InlineData(1.2, 1.5)]
    [InlineData(8, 1)]
    public void Resize_and_rotation_follow_modifiers_without_another_pointer_move(double zoom, double dpi) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom(zoom, dpi);
        editor.Session.Select([P("background[0]")]);
        editor.Canvas.PointerDown(editor.Canvas.Overlay.Handles[4].At, ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(500, 220), ModifierKeys.Alt);
        Assert.Equal(120, editor.Session.PreviewBackgroundPlacement!.Value.Bounds.Height);
        editor.Canvas.ModifiersChanged(ModifierKeys.Alt | ModifierKeys.Shift);
        Assert.Equal(200, editor.Session.PreviewBackgroundPlacement!.Value.Bounds.Height);
        Assert.Equal(editor.View(500, 300), editor.Canvas.Overlay.Outlines[0][2]);
        editor.Canvas.PointerUp(editor.View(500, 220), ModifierKeys.Alt | ModifierKeys.Shift);
        Assert.Equal(1, editor.Session.History.Count);
        editor.Model.Undo();

        var rotate = editor.Canvas.Overlay.Handles.Single(handle => handle.IsRotate).At;
        Assert.Equal(editor.View(200, 100), editor.Canvas.Overlay.RotateFrom);
        editor.Canvas.PointerDown(rotate, ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(500, 260), ModifierKeys.Alt);
        var free = editor.Session.PreviewBackgroundPlacement!.Value.Rotate;
        editor.Canvas.ModifiersChanged(ModifierKeys.Shift | ModifierKeys.Alt);
        var snapped = editor.Session.PreviewBackgroundPlacement!.Value.Rotate;
        Assert.NotEqual(free, snapped);
        Assert.Equal(0, snapped % 15);
        editor.Canvas.ModifiersChanged(ModifierKeys.Alt);
        Assert.Equal(free, editor.Session.PreviewBackgroundPlacement!.Value.Rotate);
        editor.Canvas.PointerUp(editor.View(500, 260), ModifierKeys.Alt);
        Assert.Equal(free, BackgroundGeometry.Of(editor.Session).Find(P("background[0]"))!.Rotate);
        Assert.Equal(1, editor.Session.History.Count);
        var corners = BackgroundGeometry.Of(editor.Session).CornersOf(P("background[0]"));
        Assert.Equal(corners.Select(editor.Canvas.Transform.ToView), editor.Canvas.Overlay.Outlines[0]);
    });

    [Theory]
    [InlineData("escape")]
    [InlineData("capture")]
    [InlineData("zoom")]
    [InlineData("detach")]
    public void Gesture_cancellation_restores_the_document_and_preview(string cancel) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom();
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(500, 350), ModifierKeys.Alt);
        Assert.True(editor.Session.IsPreviewing);
        switch (cancel)
        {
            case "escape": editor.Canvas.KeyDown(Key.Escape, ModifierKeys.None); break;
            case "capture": editor.Canvas.PointerLost(); break;
            case "zoom": editor.Canvas.Zoom = 2; break;
            case "detach": editor.Canvas.Detach(); break;
        }
        editor.Canvas.PointerUp(editor.View(500, 350), ModifierKeys.Alt);
        Assert.False(editor.Session.IsPreviewing);
        Assert.False(editor.Canvas.IsDragging);
        Assert.Equal(Box, editor.Session.Document.Text);
        Assert.Equal(0, editor.Session.History.Count);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        if (cancel == "escape")
        {
            editor.Canvas.KeyDown(Key.Escape, ModifierKeys.None);
            Assert.Empty(editor.Session.Selection);
        }
    });

    [Fact]
    public void Clicks_and_no_op_drags_leave_no_history() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom(1, 1);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(201, 151), ModifierKeys.None);
        Assert.False(editor.Session.IsPreviewing);
        editor.Canvas.PointerUp(editor.View(201, 151), ModifierKeys.None);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(250, 180), ModifierKeys.Alt);
        editor.Canvas.PointerMove(editor.View(200, 150), ModifierKeys.Alt);
        editor.Canvas.PointerUp(editor.View(200, 150), ModifierKeys.Alt);
        Assert.Equal(Box, editor.Session.Document.Text);
        Assert.Equal(0, editor.Session.History.Count);
    });

    [Fact]
    public void Frontmost_background_wins_and_a_rotated_box_can_miss_its_axis_aligned_extent() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var layout = Box + "  - { fill: '#00FF00', at: [100, 100], size: [200, 100], rotate: 90 }\n";
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", layout));
        editor.Zoom(1, 1);
        Click(editor, 200, 150);
        Assert.Equal(P("background[1]"), editor.Session.SelectedLayer);
        editor.Canvas.KeyDown(Key.Escape, ModifierKeys.None);
        Click(editor, 110, 150);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        Click(editor, 500, 500);
        Assert.Empty(editor.Session.Selection);
    });

    [Theory]
    [InlineData("landscape", 1920, 480)]
    [InlineData("portrait", 480, 1920)]
    public void Default_box_nudges_without_materializing_size_and_delete_is_undoable(string orientation, int width, int height) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var layout = $"canvas: {{ orientation: {orientation} }}\nbackground: [{{ fill: '#FF0000' }}]\n";
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", layout));
        editor.Zoom(1, 1);
        Click(editor, 200, 200);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        Assert.Equal(editor.View(width, height), editor.Canvas.Overlay.Outlines[0][2]);
        editor.Canvas.KeyDown(Key.Right, ModifierKeys.None);
        editor.Canvas.KeyDown(Key.Down, ModifierKeys.Shift);
        Assert.Contains("at: [1, 10]", editor.Session.Document.Text);
        Assert.DoesNotContain("size:", editor.Session.Document.Text);
        Assert.DoesNotContain("rotate:", editor.Session.Document.Text);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        Assert.Equal(1, editor.Session.History.Count);
        Assert.Equal("Nudge", editor.Session.History.NextUndo!.Label);
        var nudged = editor.Session.Document.Text;
        editor.Canvas.KeyDown(Key.Delete, ModifierKeys.None);
        Assert.Empty(editor.Session.Selection);
        Assert.Empty(editor.Session.Theme!.Spec.Background);
        Assert.Equal(2, editor.Session.History.Count);
        editor.Model.Undo();
        Assert.Equal(nudged, editor.Session.Document.Text);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        editor.Model.Undo();
        Assert.Equal(layout, editor.Session.Document.Text);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        editor.Model.Redo();
        Assert.Equal(nudged, editor.Session.Document.Text);
        editor.Model.Redo();
        Assert.Empty(editor.Session.Selection);
    });

    [Theory]
    [InlineData("hidden", 0)]
    [InlineData("locked", 1)]
    [InlineData("anchor", 1)]
    [InlineData("alias", 1)]
    [InlineData("readonly", 1)]
    public void Protected_layers_have_no_edit_handles_or_mutations(string protection, int outlines) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var layout = protection switch
        {
            "hidden" or "locked" => Box.Replace("size: [200, 100]", $"size: [200, 100], {protection}: true"),
            "anchor" => Box.Replace("- {", "- &box {"),
            "alias" => Box.Replace("- {", "- &box {") + "  - *box\n",
            _ => Box,
        };
        var folder = environment.AddTheme("mine", layout, installed: protection == "readonly");
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, folder);
        editor.Zoom(1, 1);
        var index = protection == "alias" ? 1 : 0;
        editor.Model.Layers.SelectBackground(index);
        Assert.Equal(outlines, editor.Canvas.Overlay.Outlines.Count);
        Assert.Empty(editor.Canvas.Overlay.Handles);
        editor.Canvas.KeyDown(Key.Right, ModifierKeys.None);
        // Hidden layers remain deletable through list selection; visibility only removes their canvas targets.
        if (protection != "hidden") editor.Canvas.KeyDown(Key.Delete, ModifierKeys.None);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(500, 350), ModifierKeys.Alt);
        editor.Canvas.PointerUp(editor.View(500, 350), ModifierKeys.Alt);
        Assert.False(editor.Session.IsPreviewing);
        Assert.Equal(layout, editor.Session.Document.Text);
        Assert.Equal(0, editor.Session.History.Count);
        if (protection is "hidden" or "locked") Assert.Null(editor.Session.SelectedLayer);
        else Assert.Equal(P($"background[{index}]"), editor.Session.SelectedLayer);
    });

    [Theory]
    [InlineData(0.05, 1.5)]
    [InlineData(0.37, 1)]
    [InlineData(1.2, 1.5)]
    [InlineData(8, 1)]
    public void Tiny_selected_box_keeps_its_interior_available_for_moving(double zoom, double dpi) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box.Replace("[200, 100]", "[1, 1]")));
        editor.Zoom(zoom, dpi);
        editor.Session.Select([P("background[0]")]);
        editor.Canvas.PointerDown(editor.View(100.5f, 100.5f), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(400.5f, 300.5f), ModifierKeys.Alt);
        Assert.Equal(SKRect.Create(400, 300, 1, 1), editor.Session.PreviewBackgroundPlacement!.Value.Bounds);
        editor.Canvas.PointerUp(editor.View(400.5f, 300.5f), ModifierKeys.Alt);
        Assert.Equal(1, editor.Session.History.Count);
    });

    [Fact]
    public void Widget_clipboard_group_and_style_actions_ignore_background_selection() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        editor.Session.Select([P("widgets[0]")]);
        editor.Canvas.CopySelection();
        editor.Canvas.CopyStyle();
        var clipboard = environment.Clipboard.Text;
        editor.Session.Select([P("background[0]")]);
        Assert.False(editor.Canvas.CanPaste);
        Assert.Throws<ArgumentException>(() => editor.Session.Select([P("background[0]"), P("widgets[0]")]));
        foreach (var (key, modifiers) in new[]
        {
            (Key.C, ModifierKeys.Control), (Key.V, ModifierKeys.Control), (Key.D, ModifierKeys.Control),
            (Key.G, ModifierKeys.Control), (Key.G, ModifierKeys.Control | ModifierKeys.Shift),
            (Key.C, ModifierKeys.Control | ModifierKeys.Shift), (Key.V, ModifierKeys.Control | ModifierKeys.Shift),
        }) editor.Canvas.KeyDown(key, modifiers);
        Assert.Equal(clipboard, environment.Clipboard.Text);
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
        Assert.Equal(P("background[0]"), editor.Session.SelectedLayer);
        Assert.Equal(0, editor.Session.History.Count);
    });

    [Fact]
    public void Alt_changes_a_move_preview_and_its_guides_without_another_pointer_move() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Box));
        editor.Zoom(1, 1);
        editor.Canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        editor.Canvas.PointerMove(editor.View(106, 150), ModifierKeys.None);
        Assert.Equal(0, editor.Session.PreviewBackgroundPlacement!.Value.Bounds.Left);
        Assert.NotEmpty(editor.Canvas.Overlay.Guides);
        editor.Canvas.ModifiersChanged(ModifierKeys.Alt);
        Assert.Equal(6, editor.Session.PreviewBackgroundPlacement!.Value.Bounds.Left);
        Assert.Equal(editor.View(6, 100), editor.Canvas.Overlay.Outlines[0][0]);
        Assert.Empty(editor.Canvas.Overlay.Guides);
        editor.Canvas.ModifiersChanged(ModifierKeys.None);
        Assert.Equal(0, editor.Session.PreviewBackgroundPlacement!.Value.Bounds.Left);
        Assert.NotEmpty(editor.Canvas.Overlay.Guides);
        editor.Canvas.PointerUp(editor.View(106, 150), ModifierKeys.None);
        Assert.Contains("at: [0, 100]", editor.Session.Document.Text);
        Assert.Empty(editor.Canvas.Overlay.Guides);
        Assert.Equal(1, editor.Session.History.Count);
    });

    static void Click(OpenEditor editor, float x, float y, ModifierKeys modifiers = ModifierKeys.None)
    {
        editor.Canvas.PointerDown(editor.View(x, y), modifiers, 1);
        editor.Canvas.PointerUp(editor.View(x, y), modifiers);
    }
}
