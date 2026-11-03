using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Editor.Canvas;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class CanvasZoomTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void Bitmap_scaling_is_nearest_neighbour_only_at_whole_device_pixel_scales(double dpiScale) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var view = new CanvasView { DataContext = editor.Canvas };
        var frame = (System.Windows.Controls.Image)view.FindName("FrameImage");
        foreach (var (zoom, expected) in new[]
        {
            (1d, BitmapScalingMode.NearestNeighbor),
            (1.2, BitmapScalingMode.HighQuality),
            (2d, BitmapScalingMode.NearestNeighbor),
            (1.5, BitmapScalingMode.HighQuality),
            (3d, BitmapScalingMode.NearestNeighbor),
            (0.5, BitmapScalingMode.HighQuality),
            (8d, BitmapScalingMode.NearestNeighbor),
            (1 - 0.0000005, BitmapScalingMode.NearestNeighbor),
            (2 + 0.0000005, BitmapScalingMode.NearestNeighbor),
            (1 - 0.000002, BitmapScalingMode.HighQuality),
            (2 + 0.000002, BitmapScalingMode.HighQuality),
        })
        {
            editor.Zoom(zoom, dpiScale);
            Assert.Equal(expected, RenderOptions.GetBitmapScalingMode(frame));
        }
    });

    [Fact]
    public void Fit_is_initial_and_recalculates_with_viewport_and_dpi() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var canvas = editor.Canvas;
        Assert.Null(canvas.Zoom);
        Assert.True(canvas.IsFitZoom);
        canvas.SetViewport(new Size(960, 480), 1);
        Assert.Equal(0.5, canvas.Transform.Zoom);
        canvas.SetViewport(new Size(1920, 480), 1);
        Assert.Equal(1, canvas.Transform.Zoom);
        Assert.True(canvas.IsFitZoom);
        Assert.False(canvas.IsActualZoom);
        canvas.SetViewport(new Size(1920, 480), 2);
        Assert.Equal(2, canvas.Transform.Zoom);
        Assert.True(canvas.IsFitZoom);
        Assert.False(canvas.IsDoubleZoom);
        Assert.Equal(new Size(1920, 480), canvas.SurfaceSize);
    });

    [Fact]
    public void Numeric_zoom_survives_resize_and_dpi_changes() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        editor.Canvas.Zoom = 0.37;
        editor.Canvas.SetViewport(new Size(960, 480), 1);
        Assert.Equal(0.37, editor.Canvas.Transform.Zoom);
        editor.Canvas.SetViewport(new Size(300, 200), 1.5);
        Assert.Equal(0.37, editor.Canvas.Zoom);
        Assert.Equal(0.37, editor.Canvas.Transform.Zoom);
        Assert.Equal(0.37 / 1.5, editor.Canvas.Transform.Scale);
        Assert.Equal(1920 * 0.37 / 1.5, editor.Canvas.SurfaceSize.Width, 9);
        Assert.Equal("37%", editor.Canvas.ZoomText);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Presets_and_free_zoom_are_view_state_even_for_read_only_themes(bool readOnly) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", installed: readOnly));
        var original = editor.Session.Document;
        var saveState = editor.Workspace.Autosaver?.State;
        var changes = 0;
        editor.Session.Changed += (_, _) => changes++;
        Assert.Equal(readOnly, editor.Model.IsReadOnly);

        foreach (var preset in new[] { "Actual", "Double", "Fit" })
        {
            Assert.True(editor.Model.ZoomCommand.CanExecute(preset));
            editor.Model.ZoomCommand.Execute(preset);
            Assert.Equal(preset == "Fit", editor.Canvas.IsFitZoom);
            Assert.Equal(preset == "Actual", editor.Canvas.IsActualZoom);
            Assert.Equal(preset == "Double", editor.Canvas.IsDoubleZoom);
        }

        editor.Canvas.Zoom = 1.2;
        Assert.False(editor.Canvas.IsFitZoom);
        Assert.False(editor.Canvas.IsActualZoom);
        Assert.False(editor.Canvas.IsDoubleZoom);
        Assert.Equal("120%", editor.Canvas.ZoomText);
        foreach (var invalid in new object?[] { null, "unknown", "actual", 1d })
        {
            Assert.False(editor.Model.ZoomCommand.CanExecute(invalid));
            editor.Model.ZoomCommand.Execute(invalid);
            Assert.Equal(1.2, editor.Canvas.Zoom);
        }

        Assert.Same(original, editor.Session.Document);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(editor.Session.LayoutPath));
        Assert.Equal(saveState, editor.Workspace.Autosaver?.State);
        Assert.Equal(0, changes);
        Assert.False(editor.Session.CanUndo);
        Assert.Equal(0, editor.Session.History.Count);
    });

    [Fact]
    public void Zoom_notifies_the_transform_surface_status_and_presets() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var changed = new List<string?>();
        editor.Canvas.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        editor.Canvas.Zoom = 1.2;
        foreach (var property in new[] { nameof(CanvasViewModel.Zoom), nameof(CanvasViewModel.Transform),
                     nameof(CanvasViewModel.SurfaceSize), nameof(CanvasViewModel.ZoomText),
                     nameof(CanvasViewModel.IsFitZoom), nameof(CanvasViewModel.IsActualZoom), nameof(CanvasViewModel.IsDoubleZoom) })
            Assert.Contains(property, changed);

        changed.Clear();
        editor.Canvas.Zoom = 1.2;
        Assert.Empty(changed);
    });

    [Theory]
    [InlineData(-1, 0.05)]
    [InlineData(9, 8)]
    public void Numeric_state_is_clamped(double requested, double expected) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        editor.Canvas.Zoom = requested;
        Assert.Equal(expected, editor.Canvas.Zoom);
        Assert.Equal(expected, editor.Canvas.Transform.Zoom);
    });

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Invalid_zoom_leaves_the_current_state_unchanged(double number) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        editor.Canvas.Zoom = 0.37;
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.Canvas.Zoom = number);
        Assert.Equal(0.37, editor.Canvas.Zoom);
        Assert.Equal(0.37, editor.Canvas.Transform.Zoom);
    });

    [Theory]
    [InlineData(null)]
    [InlineData(1.2)]
    public void Changing_zoom_cancels_a_preview_and_stale_pointer_events_cannot_resume_it(double? zoom) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        editor.Zoom();
        var canvas = editor.Canvas;
        var saveState = editor.Workspace.Autosaver!.State;
        canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        canvas.PointerMove(editor.View(500, 300), ModifierKeys.Alt);
        Assert.True(editor.Session.IsPreviewing);

        canvas.Zoom = zoom;

        Assert.False(canvas.IsDragging);
        Assert.False(editor.Session.IsPreviewing);
        Assert.Empty(editor.Session.PreviewPlacements);
        Assert.Equal(editor.View(100, 100), canvas.Overlay.Outlines[0][0]);
        canvas.PointerMove(editor.View(600, 350), ModifierKeys.Alt);
        canvas.PointerUp(editor.View(600, 350), ModifierKeys.Alt);
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
        Assert.False(editor.Session.CanUndo);
        Assert.Equal(0, editor.Session.History.Count);
        Assert.Equal(saveState, editor.Workspace.Autosaver.State);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(editor.Session.LayoutPath));
    });
}
