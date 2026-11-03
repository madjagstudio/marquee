using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using SkiaSharp;

namespace Marquee.Editor.Model;

public sealed partial class CanvasDrag
{
    /// Starts moving one background after the caller crosses StartDistance. The baseline is the pointer-down position.
    /// Hidden, locked or aliased layers return null. Session preview/interaction/paused/disposed guards still apply.
    public static CanvasDrag? MoveBackground(EditorSession session, YamlPath layer, SKPoint start)
    {
        session.CheckCanBeginPreview();
        var original = BackgroundGeometry.Of(session).Find(layer);
        if (original is not { Hidden: false, Locked: false, IsEditable: true }) return null;
        var snapper = new Snapper(CanvasGeometry.Of(session), []);
        var frame = new BoxFrame(original.Bounds, original.Rotate, SKMatrix.Identity);
        return BackgroundDrag(session, original, start, (point, keys, zoom) =>
        {
            var delta = new SKPoint(MathF.Round(point.X - start.X), MathF.Round(point.Y - start.Y));
            var moved = CanvasMath.Moved(original.Bounds, delta);
            // Snap the bounds on screen, including rotation, as widget moves do.
            var onCanvas = Offset(frame.ToCanvas.MapRect(original.Bounds), moved.Location - original.Bounds.Location);
            var snap = keys.HasFlag(DragKeys.Alt) ? SnapResult.None : snapper.Snap(onCanvas, zoom);
            session.PreviewBackground(new(layer, CanvasMath.Moved(moved, snap.Offset), original.Rotate));
            return snap.Guides;
        });
    }

    /// Grabs the layer's resize or rotate handle, using the same gesture math and screen threshold as widgets.
    public static CanvasDrag? GrabBackground(EditorSession session, YamlPath layer,
        BoxFrame frame, SelectionHandle handle, SKPoint start)
    {
        session.CheckCanBeginPreview();
        var original = BackgroundGeometry.Of(session).Find(layer);
        if (original is not { Hidden: false, Locked: false, IsEditable: true }) return null;
        if (handle == SelectionHandle.Rotate)
        {
            if (!frame.CanRotate) throw new ArgumentException("This frame cannot be turned.", nameof(frame));
            var centre = frame.ToCanvas.MapPoint(frame.Box.MidX, frame.Box.MidY);
            var from = CanvasMath.Angle(centre, start);
            return BackgroundDrag(session, original, start, AfterStart(start, (point, keys, _) =>
            {
                var turn = CanvasMath.Turn(original.Rotate + CanvasMath.Angle(centre, point) - from, keys.HasFlag(DragKeys.Shift));
                session.PreviewBackground(new(layer, original.Bounds, turn));
                return [];
            }));
        }

        var box = original.Bounds;
        var toFrame = CanvasGeometry.Inverse(frame.ToCanvas);
        var grab = BoxFrame.PointOf(box, handle) - toFrame.MapPoint(start);
        // Background frames are in canvas coordinates. Even 180 degrees swaps the dragged and fixed edges.
        var upright = Math.Abs(CanvasMath.Normalised(frame.Rotate)) < 1e-6;
        var snapper = new Snapper(CanvasGeometry.Of(session), []);
        return BackgroundDrag(session, original, start, AfterStart(start, (point, keys, zoom) =>
        {
            var pointer = toFrame.MapPoint(point) + grab;
            var keep = keys.HasFlag(DragKeys.Shift);
            var resized = BoundedBackgroundResize(box, handle, pointer, keep);
            var snap = SnapResult.None;
            if (upright && !keep && !keys.HasFlag(DragKeys.Alt))
            {
                snap = snapper.Snap(frame.ToCanvas.MapRect(resized), zoom, CanvasMath.EdgesOf(handle));
                if (snap.Offset != SKPoint.Empty)
                {
                    var snapped = BoundedBackgroundResize(box, handle, pointer + snap.Offset, keep);
                    // Clamping can prevent reaching a guide: don't display a snap that wasn't made.
                    if (snapped == CanvasMath.Resize(box, handle, pointer + snap.Offset, keep, 1)) resized = snapped;
                    else snap = SnapResult.None;
                }
            }
            session.PreviewBackground(new(layer, CanvasMath.Placed(box, original.Rotate, resized), original.Rotate));
            return snap.Guides;
        }));
    }

    static CanvasDrag BackgroundDrag(EditorSession session, BackgroundRef original, SKPoint start,
        Func<SKPoint, DragKeys, float, IReadOnlyList<SnapGuide>> update)
    {
        if (!float.IsFinite(start.X) || !float.IsFinite(start.Y))
            throw new ArgumentException("The drag start must be finite.", nameof(start));
        return new CanvasDrag(session, (point, keys, zoom) =>
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return [];
            // Restore exact fractional geometry and omitted defaults when the pointer returns to its starting point.
            if (point == start)
            {
                session.PreviewBackground(new(original.Path, original.Bounds, original.Rotate));
                return [];
            }
            return update(point, keys, zoom);
        }, () => session.BeginBackgroundPreview(original.Path));
    }

    static SKRect BoundedBackgroundResize(SKRect box, SelectionHandle handle, SKPoint pointer, bool keep)
    {
        var requested = CanvasMath.Resize(box, handle, pointer, keep, 1);
        var (width, height) = (requested.Width, requested.Height);
        const float max = BackgroundLayer.MaxDimension;
        if (width <= max && height <= max) return requested;
        if (keep)
        {
            var scale = Math.Min(max / box.Width, max / box.Height);
            (width, height) = (MathF.Round(box.Width * scale), MathF.Round(box.Height * scale));
        }
        else (width, height) = (Math.Min(width, max), Math.Min(height, max));
        var edges = CanvasMath.EdgesOf(handle);
        var left = edges.HasFlag(SnapEdges.Left) ? box.Right - width
            : edges.HasFlag(SnapEdges.Right) ? box.Left : box.MidX - width / 2;
        var top = edges.HasFlag(SnapEdges.Top) ? box.Bottom - height
            : edges.HasFlag(SnapEdges.Bottom) ? box.Top : box.MidY - height / 2;
        return SKRect.Create(left, top, width, height);
    }
}
