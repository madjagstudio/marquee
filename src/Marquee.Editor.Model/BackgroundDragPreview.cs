using Marquee.Core.Rendering;
using Marquee.Core.Sensors;
using Marquee.Core.Themes;
using SkiaSharp;

namespace Marquee.Editor.Model;

/// One layer's in-memory placement. Copies stand in for the loaded original so its assets and animation survive.
sealed class BackgroundDragPreview(BackgroundRef original)
{
    static readonly IReadOnlyDictionary<WidgetSpec, WidgetSpec> NoWidgetStandIns =
        new Dictionary<WidgetSpec, WidgetSpec>(ReferenceEqualityComparer.Instance);

    public BackgroundPlacement Placement { get; private set; } = new(original.Path, original.Bounds, original.Rotate);

    (IReadOnlyList<BackgroundLayer> Background, IReadOnlyDictionary<BackgroundLayer, BackgroundLayer> StandIns)? _frame;

    public bool HasChanges => Placement.Bounds != original.Bounds || Placement.Rotate != original.Rotate;

    public string Description => Placement.Rotate != original.Rotate ? "Rotate"
        : Placement.Bounds.Size != original.Bounds.Size ? "Resize" : "Move";

    public void Place(BackgroundPlacement placement)
    {
        if (placement.Layer != original.Path)
            throw new ArgumentException("Only the active background layer can be previewed.", nameof(placement));
        var box = placement.Bounds;
        var size = BackgroundPlacement.SizeOf(box);
        if (!float.IsFinite(box.Left) || !float.IsFinite(box.Top) || !float.IsFinite(box.Right) || !float.IsFinite(box.Bottom)
            || !float.IsFinite(box.Width) || !float.IsFinite(box.Height)
            || size.Width < 1 || size.Height < 1 || size.Width > BackgroundLayer.MaxDimension || size.Height > BackgroundLayer.MaxDimension
            || !float.IsFinite(placement.Rotate) || placement.Rotate < -360 || placement.Rotate > 360)
            throw new ArgumentException($"Background geometry must be finite, with size between 1 and {BackgroundLayer.MaxDimension} and rotation between -360 and 360.", nameof(placement));
        Placement = placement;
        _frame = null;
    }

    public IReadOnlyList<BackgroundLayer> Background(IReadOnlyList<BackgroundLayer> background)
    {
        _frame ??= Frame(background);
        return _frame.Value.Background;
    }

    public SKImage Render(ThemeRenderer renderer, ThemeSpec spec, SensorSnapshot sensors, TimeSpan time)
    {
        var background = Background(spec.Background);
        return renderer.Render(sensors, time, spec.Widgets, NoWidgetStandIns,
            background, _frame!.Value.StandIns);
    }

    (IReadOnlyList<BackgroundLayer>, IReadOnlyDictionary<BackgroundLayer, BackgroundLayer>) Frame(IReadOnlyList<BackgroundLayer> background)
    {
        var drawn = original.Spec with
        {
            At = Placement.Bounds.Location == original.Bounds.Location ? original.Spec.At : Placement.Bounds.Location,
            Size = BackgroundPlacement.SizeOf(Placement.Bounds) == BackgroundPlacement.SizeOf(original.Bounds)
                ? original.Spec.Size : BackgroundPlacement.SizeOf(Placement.Bounds),
            Rotate = Placement.Rotate,
        };
        var copied = background.ToArray();
        copied[original.Path.Last!.Value.Index] = drawn;
        var standIns = new Dictionary<BackgroundLayer, BackgroundLayer>(ReferenceEqualityComparer.Instance) { [drawn] = original.Spec };
        return (copied, standIns);
    }
}
