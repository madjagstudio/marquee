using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using SkiaSharp;

namespace Marquee.Editor.Model;

/// A background's identity and unrotated box in canvas coordinates, separate from the widget tree.
public sealed record BackgroundRef(YamlPath Path, SKRect Bounds, float Rotate,
    bool Hidden, bool Locked, bool IsEditable, BackgroundLayer Spec);

/// A snapshot of the background stack, back to front. All coordinates are design canvas pixels.
/// The view chooses whether to hit widgets first; this geometry only knows about backgrounds.
public sealed class BackgroundGeometry
{
    readonly IReadOnlyList<BackgroundRef> _layers;
    readonly SKRect _canvas;

    BackgroundGeometry(IReadOnlyList<BackgroundRef> layers, SKRect canvas) => (_layers, _canvas) = (layers, canvas);

    public static BackgroundGeometry Of(EditorSession session) =>
        Build(session.Document, session.Theme?.Spec.Background ?? [], session.CanvasSize);

    /// Use the complete background list from a valid parse, so indices are exact document paths.
    public static BackgroundGeometry Build(LayoutDocument document, IReadOnlyList<BackgroundLayer> layers, SKSizeI canvasSize)
    {
        var canvas = SKRect.Create(canvasSize.Width, canvasSize.Height);
        var refs = layers.Select((layer, index) =>
        {
            var path = BackgroundEdits.List.Item(index);
            return new BackgroundRef(path, layer.ResolveBounds(canvas), layer.Rotate,
                layer.Hidden, layer.Locked, document.IsEditable(path), layer);
        }).ToList();
        return new BackgroundGeometry(refs, canvas);
    }

    public BackgroundRef? Find(YamlPath path) => _layers.FirstOrDefault(layer => layer.Path == path);

    /// Front-most visible, unlocked layer containing the point in its rotated box. Anchors and aliases can be
    /// selected for inspection, but FrameOf never offers them editing handles. Slop is in theme pixels.
    public BackgroundRef? HitTest(SKPoint point, float slop = 0)
    {
        if (!Contains(_canvas, point)) return null;
        for (var i = _layers.Count - 1; i >= 0; i--)
        {
            var layer = _layers[i];
            if (layer.Hidden || layer.Locked) continue;
            var box = layer.Bounds;
            var inverse = SKMatrix.CreateRotationDegrees(-layer.Rotate, box.MidX, box.MidY);
            var local = inverse.MapPoint(point);
            box.Inflate(slop, slop);
            if (Contains(box, local)) return layer;
        }
        return null;
    }

    /// Corners in canvas coordinates, in original top-left, top-right, bottom-right, bottom-left order.
    public SKPoint[] CornersOf(YamlPath path)
    {
        var layer = Find(path) ?? throw new ArgumentException($"There is no background layer at {path}.", nameof(path));
        var box = layer.Bounds;
        return new BoxFrame(box, layer.Rotate, SKMatrix.Identity).ToCanvas.MapPoints([
            new(box.Left, box.Top), new(box.Right, box.Top), new(box.Right, box.Bottom), new(box.Left, box.Bottom)]);
    }

    public BoxFrame? FrameOf(YamlPath path) => Find(path) is { Hidden: false, Locked: false, IsEditable: true } layer
        ? new BoxFrame(layer.Bounds, layer.Rotate, SKMatrix.Identity) : null;

    static bool Contains(SKRect box, SKPoint point) =>
        point.X >= box.Left && point.X <= box.Right && point.Y >= box.Top && point.Y <= box.Bottom;
}
