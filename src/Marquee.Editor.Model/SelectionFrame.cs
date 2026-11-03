using Marquee.Core.Themes.Editing;
using SkiaSharp;

namespace Marquee.Editor.Model;

/// The handles drawn around a selection, which drag to resize it or turn it.
public enum SelectionHandle { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Rotate }

/// A handle and where it is on screen.
public readonly record struct HandlePoint(SelectionHandle Handle, SKPoint At);

/// The box the selection's handles go round, and the widgets they resize:
/// - one widget: its own box, turned with it (and its groups), with the rotate handle above it;
/// - several widgets in one list (siblings): the upright box round them all in their group's coordinates, with no
///   rotate handle, and resizing scales each widget's box within it.
///
/// Widgets the mouse can't move (locked, or using an anchor or alias) are left out; a selection that leaves none, or
/// whose widgets are in different lists, has no frame (Of is null) and can only be moved.
///
/// Screen pixels are theme pixels times the zoom, from the canvas's top-left corner: handles stay the same size on
/// screen at any zoom.
public sealed record SelectionFrame(IReadOnlyList<WidgetRef> Widgets, SKRect Box, float Rotate, SKMatrix ParentToCanvas)
{
    public const float HandleRadius = BoxFrame.HandleRadius;
    public const float RotateHandleGap = BoxFrame.RotateHandleGap;

    /// The frame round `selection`'s movable widgets, or null (the class comment says when).
    public static SelectionFrame? Of(CanvasGeometry geometry, IReadOnlyList<YamlPath> selection)
    {
        var widgets = selection.Distinct().Select(path => geometry.Widget(path))
            .OfType<WidgetRef>()
            .Where(widget => widget.IsEditable && !geometry.IsLocked(widget.Path))
            .ToList();
        if (widgets.Count == 0) return null;
        var group = CanvasGeometry.GroupOf(widgets[0].Path);
        if (widgets.Any(widget => CanvasGeometry.GroupOf(widget.Path) != group)) return null;

        var parent = geometry.ChildFrame(group);
        if (widgets.Count == 1) return new SelectionFrame(widgets, widgets[0].LocalBounds, widgets[0].Rotate, parent);

        // Each box as drawn in the group's coordinates, before the group turns it.
        var box = widgets.Select(widget => Turned(widget).MapRect(widget.LocalBounds)).Aggregate(SKRect.Union);
        return new SelectionFrame(widgets, box, 0, parent);
    }

    /// One widget can be turned; several can't.
    public bool CanRotate => Widgets.Count == 1;

    BoxFrame Frame => new(Box, Rotate, ParentToCanvas, CanRotate);

    /// Maps the box, upright as Box gives it, to the canvas.
    public SKMatrix ToCanvas => Frame.ToCanvas;

    /// The shared handles in screen pixels at this zoom.
    public IReadOnlyList<HandlePoint> Handles(float zoom) => Frame.Handles(zoom);

    /// The nearest shared handle in reach, keeping the interior of tiny boxes available for moving.
    public SelectionHandle? HitHandle(SKPoint screenPoint, float zoom) => Frame.HitHandle(screenPoint, zoom);

    internal static SKPoint PointOf(SKRect box, SelectionHandle handle) => BoxFrame.PointOf(box, handle);

    /// A widget's own turn about its centre, in its group's coordinates.
    internal static SKMatrix Turned(WidgetRef widget) =>
        SKMatrix.CreateRotationDegrees(widget.Rotate, widget.LocalBounds.MidX, widget.LocalBounds.MidY);
}
