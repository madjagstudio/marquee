using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using Marquee.Editor.Canvas;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class CanvasWheelTests
{
    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    [InlineData(240)]
    [InlineData(60)]
    [InlineData(-60)]
    public void Control_wheel_preserves_the_measured_cursor_anchor(int delta) => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var point = new Point(scroller.ViewportWidth * 0.43, scroller.ViewportHeight * 0.57);
        var theme = ThemePoint(editor, surface, scroller, point);

        Assert.True(view.HandleWheel(delta, ModifierKeys.Control, point));
        Sta.Pump();

        Assert.Equal(2 * Math.Pow(1.2, delta / 120d), editor.Canvas.Transform.Zoom, 9);
        AssertAnchor(editor, surface, scroller, theme, point);
        AssertLegalOffsets(scroller);
    });

    [Fact]
    public void Rapid_in_out_cycles_do_not_accumulate_anchor_drift() => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var point = Center(scroller);
        var theme = ThemePoint(editor, surface, scroller, point);
        var offset = new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
        // No dispatcher pump between inputs: every event must finish restoring its own anchor.
        for (var i = 0; i < 12; i++)
        {
            Assert.True(view.HandleWheel(120, ModifierKeys.Control, point));
            Assert.True(view.HandleWheel(-120, ModifierKeys.Control, point));
        }
        Sta.Pump();
        Assert.Equal(2, editor.Canvas.Transform.Zoom, 9);
        AssertAnchor(editor, surface, scroller, theme, point);
        Near(offset.X, scroller.HorizontalOffset);
        Near(offset.Y, scroller.VerticalOffset);
    });

    [Fact]
    public void ZoomBy_uses_the_viewport_center() => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var point = Center(scroller);
        var theme = ThemePoint(editor, surface, scroller, point);
        view.ZoomBy(1);
        Sta.Pump();
        Assert.Equal(2.4, editor.Canvas.Transform.Zoom, 9);
        AssertAnchor(editor, surface, scroller, theme, point);
    });

    [Fact]
    public void Fit_transitions_to_scrolling_and_back_to_centered() => Hosted((editor, view, surface, scroller) =>
    {
        Assert.Null(editor.Canvas.Zoom);
        Assert.Equal(0, scroller.ScrollableWidth);
        Assert.Equal(0, scroller.ScrollableHeight);
        AssertCenteredOnFittingAxes(surface, scroller);
        var zoom = editor.Canvas.Transform.Zoom;
        var point = Center(scroller);
        var theme = ThemePoint(editor, surface, scroller, point);

        Assert.True(view.HandleWheel(120, ModifierKeys.Control, point));
        Sta.Pump();
        Assert.Equal(zoom * 1.2, editor.Canvas.Zoom!.Value, 9);
        Assert.True(scroller.ScrollableWidth > 0);
        // The vertical axis still fits and must stay centered, even as the horizontal scrollbar appears.
        var actual = surface.TranslatePoint(new Point(theme.X * editor.Canvas.Transform.Scale, 0), scroller);
        Near(point.X, actual.X);
        AssertCenteredOnFittingAxes(surface, scroller);

        Assert.True(view.HandleWheel(-120, ModifierKeys.Control, point));
        Sta.Pump();
        Assert.Equal(zoom, editor.Canvas.Transform.Zoom, 9);
        Assert.Equal(0, scroller.ScrollableWidth);
        Assert.Equal(0, scroller.ScrollableHeight);
        AssertCenteredOnFittingAxes(surface, scroller);
        AssertLegalOffsets(scroller);
    }, zoom: null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Zoom_out_clamps_an_anchor_beyond_the_scroll_boundaries(bool farEdge) => Hosted((editor, view, surface, scroller) =>
    {
        scroller.ScrollToHorizontalOffset(farEdge ? scroller.ScrollableWidth : 0);
        scroller.ScrollToVerticalOffset(farEdge ? scroller.ScrollableHeight : 0);
        Sta.Pump();
        // Anchor inside the frame: the gutter itself can still be anchored exactly by scrolling a few units.
        var point = farEdge ? new Point(scroller.ViewportWidth - 50, scroller.ViewportHeight - 50) : new Point(50, 50);
        Assert.True(view.HandleWheel(-120, ModifierKeys.Control, point));
        Sta.Pump();
        AssertLegalOffsets(scroller);
        Near(farEdge ? scroller.ScrollableWidth : 0, scroller.HorizontalOffset);
        Near(farEdge ? scroller.ScrollableHeight : 0, scroller.VerticalOffset);
    });

    [Fact]
    public void Zoom_over_the_gutter_preserves_the_anchor_when_offsets_allow_it() => Hosted((editor, view, surface, scroller) =>
    {
        // Horizontal gutter, with enough vertical scroll room for exact anchoring on both axes.
        scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
        Sta.Pump();
        var point = new Point(8, scroller.ViewportHeight / 2);
        var theme = ThemePoint(editor, surface, scroller, point);
        Assert.True(theme.X < 0);
        Assert.True(view.HandleWheel(-120, ModifierKeys.Control, point));
        Sta.Pump();
        AssertAnchor(editor, surface, scroller, theme, point);
    });

    [Theory]
    [InlineData(0.06, -240, 0.05)]
    [InlineData(7, 240, 8)]
    [InlineData(0.05, -120, 0.05)]
    [InlineData(8, 120, 8)]
    public void Zoom_limits_consume_control_input_and_keep_legal_offsets(double initial, int delta, double expected) =>
        Hosted((editor, view, surface, scroller) =>
        {
            ScrollToMiddle(scroller);
            Assert.True(view.HandleWheel(delta, ModifierKeys.Control, Center(scroller)));
            Sta.Pump();
            Assert.Equal(expected, editor.Canvas.Transform.Zoom, 9);
            AssertLegalOffsets(scroller);
            AssertCenteredOnFittingAxes(surface, scroller);
            var offsets = new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
            Assert.True(view.HandleWheel(delta, ModifierKeys.Control, Center(scroller)));
            Sta.Pump();
            Near(offsets.X, scroller.HorizontalOffset);
            Near(offsets.Y, scroller.VerticalOffset);
        }, zoom: initial);

    [Theory]
    [InlineData(0, ModifierKeys.Control)]
    [InlineData(0, ModifierKeys.Shift)]
    [InlineData(120, ModifierKeys.None)]
    [InlineData(120, ModifierKeys.Alt)]
    public void Unhandled_input_does_not_change_zoom_or_offsets(int delta, ModifierKeys modifiers) => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var offsets = new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
        Assert.False(view.HandleWheel(delta, modifiers, Center(scroller)));
        view.ZoomAt(0, Center(scroller));
        Sta.Pump();
        Assert.Equal(2, editor.Canvas.Transform.Zoom);
        Assert.Equal(offsets, new Point(scroller.HorizontalOffset, scroller.VerticalOffset));
    });

    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    [InlineData(60)]
    public void Shift_scrolls_horizontally_using_system_wheel_distance(int delta) => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var horizontal = scroller.HorizontalOffset;
        var vertical = scroller.VerticalOffset;
        var lines = SystemParameters.WheelScrollLines;
        var distance = lines < 0 ? scroller.ViewportWidth : lines * 16d;
        Assert.True(view.HandleWheel(delta, ModifierKeys.Shift, Center(scroller)));
        Sta.Pump();
        Near(Math.Clamp(horizontal - delta / 120d * distance, 0, scroller.ScrollableWidth), scroller.HorizontalOffset);
        Assert.Equal(vertical, scroller.VerticalOffset);
        Assert.Equal(2, editor.Canvas.Transform.Zoom);
    });

    [Fact]
    public void Control_takes_priority_over_shift() => Hosted((editor, view, surface, scroller) =>
    {
        ScrollToMiddle(scroller);
        var point = Center(scroller);
        var theme = ThemePoint(editor, surface, scroller, point);
        Assert.True(view.HandleWheel(120, ModifierKeys.Control | ModifierKeys.Shift, point));
        Sta.Pump();
        Assert.Equal(2.4, editor.Canvas.Transform.Zoom, 9);
        AssertAnchor(editor, surface, scroller, theme, point);
    });

    [Fact]
    public void Routed_plain_wheel_passes_preview_and_reaches_native_vertical_scrolling() => Hosted((editor, view, surface, scroller) =>
    {
        Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
        ScrollToMiddle(scroller);
        var horizontal = scroller.HorizontalOffset;
        var vertical = scroller.VerticalOffset;
        var preview = new ObservedWheelEventArgs(-120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        surface.RaiseEvent(preview);
        Assert.Contains(view, preview.HandlerTargets);
        Assert.False(preview.Handled);
        // RaiseEvent does not promote synthetic preview input to bubbling input as MouseDevice does.
        var bubble = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.MouseWheelEvent };
        surface.RaiseEvent(bubble);
        Sta.Pump();
        Assert.True(bubble.Handled);
        Assert.Equal(horizontal, scroller.HorizontalOffset);
        if (SystemParameters.WheelScrollLines != 0) Assert.True(scroller.VerticalOffset > vertical);
        else Assert.Equal(vertical, scroller.VerticalOffset);
        Assert.Equal(2, editor.Canvas.Transform.Zoom);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Detached_view_does_not_handle_control_wheel(bool clearDataContext) => Hosted((editor, view, surface, scroller) =>
    {
        if (clearDataContext) view.DataContext = null;
        else editor.Canvas.Detach();
        Assert.False(view.HandleWheel(120, ModifierKeys.Control | ModifierKeys.Shift, Center(scroller)));
        view.ZoomAt(1, Center(scroller));
        view.ZoomBy(1);
        Sta.Pump();
        Assert.Equal(2, editor.Canvas.Zoom);
    });

    [Fact]
    public void Read_only_theme_can_zoom_around_the_pointer() => Hosted((editor, view, surface, scroller) =>
    {
        Assert.True(editor.Model.IsReadOnly);
        ScrollToMiddle(scroller);
        var point = Center(scroller);
        var theme = ThemePoint(editor, surface, scroller, point);
        Assert.True(view.HandleWheel(120, ModifierKeys.Control, point));
        Sta.Pump();
        Assert.Equal(2.4, editor.Canvas.Transform.Zoom, 9);
        AssertAnchor(editor, surface, scroller, theme, point);
    }, readOnly: true);

    [Fact]
    public void Wheel_zoom_cancels_preview_without_editing_and_keeps_frame_and_overlay_aligned() => Hosted((editor, view, surface, scroller) =>
    {
        var canvas = editor.Canvas;
        var saveState = editor.Workspace.Autosaver!.State;
        canvas.PointerDown(editor.View(200, 150), ModifierKeys.None, 1);
        canvas.PointerMove(editor.View(500, 300), ModifierKeys.Alt);
        Assert.True(editor.Session.IsPreviewing);
        Assert.True(view.HandleWheel(120, ModifierKeys.Control, Center(scroller)));
        Sta.Pump();
        Assert.False(editor.Session.IsPreviewing);
        Assert.False(canvas.IsDragging);
        Assert.Empty(editor.Session.PreviewPlacements);
        canvas.PointerMove(editor.View(600, 350), ModifierKeys.Alt);
        canvas.PointerUp(editor.View(600, 350), ModifierKeys.Alt);
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
        Assert.False(editor.Session.CanUndo);
        Assert.Equal(0, editor.Session.History.Count);
        Assert.Equal(saveState, editor.Workspace.Autosaver.State);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(editor.Session.LayoutPath));
        var frame = (Image)view.FindName("FrameImage");
        var overlay = (System.Windows.Controls.Canvas)view.FindName("Overlay");
        Near(surface.ActualWidth, frame.ActualWidth);
        Near(surface.ActualHeight, frame.ActualHeight);
        Assert.Equal(frame.TranslatePoint(new Point(), scroller), overlay.TranslatePoint(new Point(), scroller));
        Assert.Equal(editor.View(100, 100), Assert.Single(overlay.Children.OfType<Polygon>()).Points[0]);
    });

    static void Hosted(Action<OpenEditor, CanvasView, FrameworkElement, ScrollViewer> test,
        double? zoom = 2, bool readOnly = false) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", installed: readOnly));
        editor.Canvas.Zoom = zoom;
        var view = new CanvasView { DataContext = editor.Canvas };
        var window = new Window
        {
            Content = view, Width = 640, Height = 360,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            Sta.Pump();
            var surface = (FrameworkElement)view.FindName("Surface");
            var scroller = (ScrollViewer)view.FindName("Scroller");
            Assert.True(scroller.ViewportWidth > 0);
            Assert.True(surface.ActualWidth > 0);
            test(editor, view, surface, scroller);
        }
        finally { window.Close(); }
    });

    // Observe delivery through WPF's real event route without changing global keyboard state.
    sealed class ObservedWheelEventArgs(int delta) : MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
    {
        public List<object?> HandlerTargets { get; } = [];

        protected override void InvokeEventHandler(Delegate genericHandler, object genericTarget)
        {
            HandlerTargets.Add(genericHandler.Target);
            base.InvokeEventHandler(genericHandler, genericTarget);
        }
    }

    static Point Center(ScrollViewer scroller) => new(scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);

    static void ScrollToMiddle(ScrollViewer scroller)
    {
        scroller.ScrollToHorizontalOffset(scroller.ScrollableWidth / 2);
        scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
        Sta.Pump();
    }

    static Point ThemePoint(OpenEditor editor, FrameworkElement surface, ScrollViewer scroller, Point point)
    {
        var local = scroller.TranslatePoint(point, surface);
        return new Point(local.X / editor.Canvas.Transform.Scale, local.Y / editor.Canvas.Transform.Scale);
    }

    static void AssertAnchor(OpenEditor editor, FrameworkElement surface, ScrollViewer scroller, Point theme, Point point)
    {
        var scale = editor.Canvas.Transform.Scale;
        var actual = surface.TranslatePoint(new Point(theme.X * scale, theme.Y * scale), scroller);
        Near(point.X, actual.X);
        Near(point.Y, actual.Y);
    }

    static void AssertLegalOffsets(ScrollViewer scroller)
    {
        Assert.InRange(scroller.HorizontalOffset, 0, scroller.ScrollableWidth);
        Assert.InRange(scroller.VerticalOffset, 0, scroller.ScrollableHeight);
    }

    static void AssertCenteredOnFittingAxes(FrameworkElement surface, ScrollViewer scroller)
    {
        var presenter = (ScrollContentPresenter)scroller.Template.FindName("PART_ScrollContentPresenter", scroller);
        var origin = surface.TranslatePoint(new Point(), presenter);
        if (scroller.ScrollableWidth == 0) Near((presenter.ActualWidth - surface.ActualWidth) / 2, origin.X);
        if (scroller.ScrollableHeight == 0) Near((presenter.ActualHeight - surface.ActualHeight) / 2, origin.Y);
    }

    static void Near(double expected, double actual) => Assert.InRange(Math.Abs(actual - expected), 0, 1);
}
