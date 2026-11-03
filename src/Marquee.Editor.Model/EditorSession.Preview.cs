using Marquee.Core.Themes.Editing;
using SkiaSharp;

namespace Marquee.Editor.Model;

/// A drag on the canvas (move, resize, rotate). Frames draw the dragged widgets where the drag has them, from the
/// loaded theme changed in memory, and the YAML is written once, when the drag ends:
/// 1. BeginPreview when the mouse goes down on a handle or a widget;
/// 2. PreviewMove, PreviewResize or PreviewRotate as it moves, for each widget dragged, each call giving the widget's
///    whole new `at`, box or turn (not a change from the last), in its group's coordinates, as layout.yaml writes them:
///    the canvas geometry works them out from the mouse;
/// 3. CommitPreview when it is let go, which writes the changed numbers as one undo step (PlaceWidgets), or
///    CancelPreview on Esc, which puts everything back.
///
/// Commands, undo and redo wait until it ends. A hidden widget can be dragged (from the layers panel's selection) but
/// isn't drawn; one that uses an anchor or alias can't be dragged at all. Locked widgets aren't refused here: the
/// canvas doesn't offer them to the mouse.
/// Background drags use BeginBackgroundPreview and PreviewBackground for one visible, editable, unlocked layer.
/// They share the commit/cancel lifecycle and exclude widget previews and panel interactions.
public sealed partial class EditorSession
{
    DragPreview? _preview;
    BackgroundDragPreview? _backgroundPreview;

    public bool IsPreviewing => _preview is not null || _backgroundPreview is not null;

    /// The active layer's current unrotated box and turn, for its canvas overlay; null outside a background drag.
    public BackgroundPlacement? PreviewBackgroundPlacement => _backgroundPreview?.Placement;

    /// Where the drag has put the widgets it moved, as `at`, `size` and `rotate` would write them (in their groups'
    /// coordinates), for the canvas's selection outline to follow the drag; empty when there is no drag, or it hasn't
    /// moved anything yet.
    public IReadOnlyList<WidgetPlacement> PreviewPlacements => _preview?.Placements ?? [];

    /// The same fitted geometry the renderer shows, for visibility feedback before a drag is committed.
    internal IReadOnlyList<WidgetRef> DrawnWidgets => _preview is { } preview && Theme is { } theme
        ? WidgetTree.Build(Document, theme.Spec with { Widgets = preview.Widgets(theme.Spec.Widgets) }).Roots
        : Widgets;

    /// Starts a drag. Throws InvalidOperationException during another one, or while editing is paused.
    public void BeginPreview()
    {
        CheckCanBeginPreview();
        _preview = new DragPreview();
        Raise(SessionChanges.Preview);
    }

    internal void CheckCanBeginPreview()
    {
        ThrowIfDisposed();
        if (IsPreviewing) throw new InvalidOperationException("A drag is already being previewed.");
        ThrowIfInteracting();
        if (IsPaused || Theme is null)
            throw new InvalidOperationException($"Editing is paused until layout.yaml loads as a theme again: {LoadError}");
    }

    /// Starts previewing one visible, editable, unlocked background layer, exclusively of all other interactions.
    public void BeginBackgroundPreview(YamlPath layer)
    {
        CheckCanBeginPreview();
        var original = BackgroundGeometry.Of(this).Find(layer)
            ?? throw new ArgumentException($"There is no background layer at {layer}.", nameof(layer));
        if (original.Hidden || original.Locked || !original.IsEditable)
            throw new InvalidOperationException("Hidden, locked or aliased background layers cannot be dragged.");
        _backgroundPreview = new BackgroundDragPreview(original);
        Raise(SessionChanges.Preview);
    }

    /// Gives the active layer its complete placement, without parsing the document or reopening its assets.
    public void PreviewBackground(BackgroundPlacement placement)
    {
        ThrowIfDisposed();
        var preview = _backgroundPreview ?? throw new InvalidOperationException("No background drag is being previewed.");
        preview.Place(placement);
        Raise(SessionChanges.Preview);
    }

    /// Moves the widget at `widget` so its `at` is `at`, keeping its size.
    public void PreviewMove(YamlPath widget, SKPoint at) =>
        Preview(widget, placement => placement with { Bounds = SKRect.Create(at, placement.Bounds.Size) });

    /// Gives the widget at `widget` the box `bounds`: its `at` and `size`.
    public void PreviewResize(YamlPath widget, SKRect bounds) => Preview(widget, placement => placement with { Bounds = bounds });

    /// Turns the widget at `widget` to `degrees` clockwise about its centre: its `rotate`.
    public void PreviewRotate(YamlPath widget, float degrees) => Preview(widget, placement => placement with { Rotate = degrees });

    /// Ends the drag, writing what it changed as one undo step, labelled Move, Resize or Rotate. A drag that ends where
    /// it began is no step. If the file refuses the edit, the drag is cancelled and the exception thrown.
    public void CommitPreview()
    {
        ThrowIfDisposed();
        if (_backgroundPreview is { } background)
        {
            _backgroundPreview = null;
            try
            {
                if (background.HasChanges)
                    Apply(new PlaceBackgroundLayer(background.Placement) { Description = background.Description });
                else
                    Raise(SessionChanges.Preview);
            }
            catch
            {
                Raise(SessionChanges.Preview);
                throw;
            }
            return;
        }
        var preview = _preview ?? throw new InvalidOperationException("No drag is being previewed.");
        _preview = null;
        if (preview.Placements is not { Count: > 0 } placements)
        {
            Raise(SessionChanges.Preview);
            return;
        }

        try
        {
            Apply(new PlaceWidgets(placements) { Description = preview.Description });
        }
        catch
        {
            Raise(SessionChanges.Preview);
            throw;
        }
    }

    /// Ends the drag with everything as it was. Does nothing when there is no drag, so Esc can always call it.
    public void CancelPreview()
    {
        ThrowIfDisposed();
        if (!IsPreviewing) return;
        _preview = null;
        _backgroundPreview = null;
        Raise(SessionChanges.Preview);
    }

    void Preview(YamlPath path, Func<WidgetPlacement, WidgetPlacement> change)
    {
        ThrowIfDisposed();
        var preview = _preview ?? throw new InvalidOperationException("No drag is being previewed: call BeginPreview first.");
        var widget = _tree.Find(path) ?? throw new ArgumentException($"There is no widget at {path}.", nameof(path));
        if (!widget.IsEditable)
        {
            throw new InvalidOperationException(
                $"{path} uses an anchor (&) or alias (*), so moving it would move the other places that use it too. " +
                "Edit it in the file.");
        }

        preview.Place(widget, change);
        Raise(SessionChanges.Preview);
    }
}
