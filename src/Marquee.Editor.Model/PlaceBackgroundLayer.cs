using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Core.Themes.Parsing;
using SkiaSharp;

namespace Marquee.Editor.Model;

/// A background's unrotated box and clockwise turn in design canvas coordinates.
public readonly record struct BackgroundPlacement(YamlPath Layer, SKRect Bounds, float Rotate)
{
    // Rect dimensions subtract float endpoints: a valid 1px box can resolve to 0.99999994.
    // Clamp only roundoff outside the limits, both for validation and for the size written to YAML.
    internal static SKSize SizeOf(SKRect box) => new(Dimension(box.Width), Dimension(box.Height));

    static float Dimension(float value)
    {
        const float tolerance = 0.001f;
        if (value < 1 && value >= 1 - tolerance) return 1;
        if (value > BackgroundLayer.MaxDimension && value <= BackgroundLayer.MaxDimension + tolerance)
            return BackgroundLayer.MaxDimension;
        return value;
    }
}

/// Writes only changed geometry as one reversible document edit, preserving omitted canvas defaults.
public sealed record PlaceBackgroundLayer(BackgroundPlacement Placement) : EditorCommand
{
    public string Description { get; init; } = "Move";

    public override string Label => Description;

    public override CommandResult Run(CommandContext context)
    {
        BackgroundEdits.RequireEditable(context.Document, Placement.Layer);
        var spec = LayoutParser.Parse(context.Document.Text);
        var before = BackgroundGeometry.Build(context.Document, spec.Background, context.CanvasSize).Find(Placement.Layer)
            ?? throw new LayoutEditException($"There is no background layer at {Placement.Layer}.");
        var box = Placement.Bounds;
        var size = BackgroundPlacement.SizeOf(box);
        if (!float.IsFinite(box.Left) || !float.IsFinite(box.Top) || !float.IsFinite(box.Right) || !float.IsFinite(box.Bottom)
            || !float.IsFinite(box.Width) || !float.IsFinite(box.Height))
            throw new LayoutEditException("Background position and size must be finite numbers.");
        if (size.Width < 1 || size.Height < 1 || size.Width > BackgroundLayer.MaxDimension || size.Height > BackgroundLayer.MaxDimension)
            throw new LayoutEditException($"Background width and height must be between 1 and {BackgroundLayer.MaxDimension}.");
        if (!float.IsFinite(Placement.Rotate) || Placement.Rotate < -360 || Placement.Rotate > 360)
            throw new LayoutEditException("Background rotation must be between -360 and 360 degrees.");

        var changed = PlaceWidgets.Place(context.Document, Placement.Layer,
            before.Bounds, before.Rotate, Placement.Bounds, Placement.Rotate,
            (BackgroundPlacement.SizeOf(before.Bounds), size));
        return new CommandResult(changed, [Placement.Layer]);
    }
}
