using System.Windows;
using System.Windows.Input;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model;
using Marquee.Editor.Resources;
using SkiaSharp;

namespace Marquee.Editor.Canvas;

/// The canvas's mouse and keys, each through the model:
/// - click selects widgets or exposed backgrounds; Shift/Ctrl-click adds or removes widgets, and Shift/Ctrl-drag
///   selects a box of widgets even over a background;
/// - a drag on a widget or background moves the selection, a handle resizes or turns it (CanvasDrag); Alt places freely, and Shift
///   keeps a resize's proportions or snaps a turn to 15°; Esc cancels;
/// - double-click or Ctrl-click picks inside a group, and Esc, or a click outside it, leaves it;
/// - the arrow keys nudge (1 px, 10 with Shift) and Delete removes the selection; clipboard, group and style actions
///   work on widgets only.
/// Positions come in the view's coordinates (CanvasTransform), from the canvas's top-left corner.
public sealed partial class CanvasViewModel
{
    /// How far, in the view's units, a click may miss a thin widget or background.
    const double HitSlop = 3;

    Gesture? _gesture;
    IReadOnlyList<SnapGuide> _guides = [];
    bool _selectingCanvas;
    bool _groupHintShown;

    /// True while a move, resize or turn is under way.
    public bool IsDragging => _gesture is Dragging;

    /// The left button went down at `at`, with `modifiers` held; `clicks` is 2 for a double-click.
    public void PointerDown(Point at, ModifierKeys modifiers, int clicks)
    {
        if (Session is not { Theme: not null } session || Geometry() is not { } geometry) return;
        CancelGesture();
        var point = Transform.ToTheme(at);
        var additive = (modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;

        // A background's handles win even over foreground content, but its interior never swallows a widget hit.
        if (!additive && CanEdit && session.SelectedLayer is { } layer
            && Backgrounds()?.FrameOf(layer) is { } backgroundFrame
            && backgroundFrame.HitHandle(new SKPoint((float)at.X, (float)at.Y), (float)Transform.Scale) is { } backgroundHandle)
        {
            StartDrag(() => CanvasDrag.GrabBackground(session, layer, backgroundFrame, backgroundHandle, point), point, modifiers);
            return;
        }

        if (_group is not null) Group = geometry.GroupAfterClick(point, _group);
        var hit = geometry.HitTest(point, _group, (float)(HitSlop / Transform.Scale));
        if (clicks >= 2 || modifiers.HasFlag(ModifierKeys.Control) && hit is { IsGroup: true })
        {
            if (hit is { IsGroup: true })
            {
                Group = hit.Path;
                var inside = geometry.HitTest(point, _group, (float)(HitSlop / Transform.Scale));
                Select(inside is null ? [] : [inside.Path]);
            }

            return;
        }

        if (!additive && CanEdit && SelectionFrame.Of(geometry, session.Selection) is { } frame
            && frame.HitHandle(new SKPoint((float)at.X, (float)at.Y), (float)Transform.Scale) is { } handle)
        {
            StartDrag(() => CanvasDrag.Grab(session, frame, handle, point), point, modifiers);
            return;
        }

        // A selected child wins over its enclosing group (or an overlapping sibling). Its box is tested in its own
        // rotated frame, independently of the group the canvas is currently working in.
        if (!additive)
        {
            var selected = session.Selection.LastOrDefault(path =>
                geometry.Widget(path) is not null && !geometry.IsHidden(path) && !geometry.IsLocked(path)
                && geometry.FrameOf(path).TryInvert(out var inverse)
                && geometry.Widget(path)!.LocalBounds.Contains(inverse.MapPoint(point)));
            if (selected is not null)
            {
                ShowGroupHint(geometry.Widget(selected)!);
                if (CanEdit) _gesture = new Pressed(point, at);
                return;
            }
        }
        if (hit is null)
        {
            if (!additive && _group is null && Backgrounds()?.HitTest(point, (float)(HitSlop / Transform.Scale)) is { } background)
            {
                Select([background.Path]);
                if (CanEdit && background.IsEditable) _gesture = new Pressed(point, at);
                return;
            }

            var before = session.Selection.Where(path => geometry.Widget(path) is not null).ToList();
            _gesture = new Boxing(point, point, additive, additive ? before : []);
            if (!additive || session.SelectedLayer is not null) Select([]);
            UpdateOverlay();
            return;
        }

        if (additive)
        {
            var before = session.Selection.Where(path => geometry.Widget(path) is not null).ToList();
            Select(before.Contains(hit.Path)
                ? before.Where(path => path != hit.Path).ToList()
                : [.. before, hit.Path]);
            if (session.Selection.Contains(hit.Path)) ShowGroupHint(hit);
            return;
        }

        if (!session.Selection.Contains(hit.Path)) Select([hit.Path]);
        ShowGroupHint(hit);
        // A move waits until the mouse has gone as far as a handle must (CanvasDrag.StartDistance), so a click never
        // nudges the widget.
        if (CanEdit) _gesture = new Pressed(point, at);
    }

    void ShowGroupHint(WidgetRef widget)
    {
        if (!widget.IsGroup || _groupHintShown) return;
        _groupHintShown = true;
        _report(Strings.GroupPickHint);
    }

    /// The mouse moved to `at`, with `modifiers` held.
    public void PointerMove(Point at, ModifierKeys modifiers)
    {
        if (Session is not { } session) return;
        var point = Transform.ToTheme(at);
        switch (_gesture)
        {
            case Pressed pressed when (at - pressed.ViewStart).Length >= CanvasDrag.StartDistance:
                StartDrag(() => session.SelectedLayer is { } layer
                    ? CanvasDrag.MoveBackground(session, layer, pressed.Start)
                    : CanvasDrag.Move(session, session.Selection, pressed.Start), point, modifiers);
                break;
            case Dragging dragging:
                Update(dragging with { Last = point }, modifiers);
                break;
            case Boxing box:
                _gesture = box with { Current = point };
                UpdateOverlay();
                break;
        }
    }

    /// The left button came up at `at`.
    public void PointerUp(Point at, ModifierKeys modifiers)
    {
        var gesture = _gesture;
        _gesture = null;
        switch (gesture)
        {
            case Dragging dragging:
                _guides = [];
                Try(Strings.ActionDrag, () => dragging.Drag.Commit(), onFailure: dragging.Drag.Cancel);
                UpdateOverlay();
                break;
            case Boxing box when Geometry() is { } geometry:
                var end = Transform.ToTheme(at);
                var boxed = geometry.InBox(new SKRect(box.Start.X, box.Start.Y, end.X, end.Y), _group).Select(widget => widget.Path);
                Select(box.Additive ? [.. box.Before, .. boxed] : boxed.ToList());
                UpdateOverlay();
                break;
        }
    }

    /// The mouse was taken away mid-gesture (another window, a lost capture): a drag is cancelled.
    public void PointerLost() => CancelGesture();

    /// Shift or Alt went down or up during a drag: it follows at once, without waiting for the mouse to move.
    public void ModifiersChanged(ModifierKeys modifiers)
    {
        if (_gesture is Dragging dragging) Update(dragging, modifiers);
    }

    /// A key went down; true when the canvas used it.
    public bool KeyDown(Key key, ModifierKeys modifiers)
    {
        if (Session is not { } session) return false;
        if (_gesture is Dragging)
        {
            if (key == Key.Escape) CancelGesture();
            else ModifiersChanged(modifiers);
            return true;
        }

        var control = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        var selection = session.SelectedLayer is null ? session.Selection : [];
        switch (key)
        {
            case Key.Escape:
                Escape(session);
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when !control:
                if (session.SelectedLayer is not null) NudgeBackground(Arrow(key), shift);
                else if (selection.Count > 0) _run(NudgeWidgets.Arrow(selection, Arrow(key), shift));
                return true;
            case Key.Delete when !control:
                DeleteSelection();
                return true;
            case Key.C when control && shift:
                CopyStyle();
                return true;
            case Key.V when control && shift:
                PasteStyle();
                return true;
            case Key.C when control:
                CopySelection();
                return true;
            case Key.V when control:
                Paste();
                return true;
            case Key.D when control:
                DuplicateSelection();
                return true;
            case Key.G when control && shift:
                UngroupSelection();
                return true;
            case Key.G when control:
                GroupSelection();
                return true;
            default:
                return false;
        }
    }

    /// Esc: out of the group being worked in, with that group selected, or, on the canvas, nothing selected.
    void Escape(EditorSession session)
    {
        if (_gesture is not null)
        {
            CancelGesture();
            return;
        }

        if (_group is { } group)
        {
            Group = CanvasGeometry.GroupOf(group);
            Select([group]);
            return;
        }

        if (session.Selection.Count > 0) Select([]);
    }

    void StartDrag(Func<CanvasDrag?> start, SKPoint point, ModifierKeys modifiers)
    {
        CanvasDrag? drag = null;
        Try(Strings.ActionDrag, () => drag = start());
        if (drag is null)
        {
            _gesture = null;
            return;
        }

        Update(new Dragging(drag, point), modifiers);
    }

    void Update(Dragging dragging, ModifierKeys modifiers)
    {
        _gesture = dragging;
        if (!Try(Strings.ActionDrag, () => _guides = dragging.Drag.Update(dragging.Last, Keys(modifiers), (float)Transform.Scale)))
        {
            CancelGesture();
            return;
        }

        UpdateOverlay();
    }

    void CancelGesture()
    {
        var gesture = _gesture;
        _gesture = null;
        _guides = [];
        if (gesture is Dragging dragging) dragging.Drag.Cancel();
        if (gesture is not null) UpdateOverlay();
    }

    void Select(IReadOnlyList<YamlPath> widgets)
    {
        _selectingCanvas = true;
        try
        {
            if (Session is { } session) Try(Strings.ActionSelect, () => session.Select(widgets));
        }
        finally { _selectingCanvas = false; }
    }

    /// Runs `action`, reporting what the model refuses, as `what` failing. True when it went through.
    bool Try(string what, Action action, Action? onFailure = null)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is LayoutEditException or ThemeException or ArgumentException or InvalidOperationException
                                       or IOException or UnauthorizedAccessException)
        {
            onFailure?.Invoke();
            _report(Strings.ActionFailed(what, ex.Message));
            return false;
        }
    }

    static DragKeys Keys(ModifierKeys modifiers) =>
        (modifiers.HasFlag(ModifierKeys.Shift) ? DragKeys.Shift : DragKeys.None)
        | (modifiers.HasFlag(ModifierKeys.Alt) ? DragKeys.Alt : DragKeys.None);

    static ArrowKey Arrow(Key key) => key switch
    {
        Key.Left => ArrowKey.Left,
        Key.Right => ArrowKey.Right,
        Key.Up => ArrowKey.Up,
        _ => ArrowKey.Down,
    };

    /// What the left button is doing.
    abstract record Gesture;

    /// Down on a widget or background, not yet moved far enough to move it.
    sealed record Pressed(SKPoint Start, Point ViewStart) : Gesture;

    /// A move, resize or turn, with the last mouse position, in theme pixels.
    sealed record Dragging(CanvasDrag Drag, SKPoint Last) : Gesture;

    /// A selection box from Start to Current, in theme pixels; Additive (Shift or Ctrl) adds what it takes to Before.
    sealed record Boxing(SKPoint Start, SKPoint Current, bool Additive, IReadOnlyList<YamlPath> Before) : Gesture;
}
