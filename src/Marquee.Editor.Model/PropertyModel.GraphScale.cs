using Marquee.Core.Themes.Editing;

namespace Marquee.Editor.Model;

public sealed partial class PropertyModel
{
    public bool SupportsGraphScale => Target == PropertyTargetKind.Widgets
        && Widgets.Count > 0 && Widgets.All(widget => widget.Type == "graph");

    public bool CanSetGraphScale => SupportsGraphScale
        && Widgets.All(widget => Editable(widget.Path.Child("scale").Child("enabled")));

    /// Absence means off; an existing block defaults to on. Null is reserved for mixed graph selections.
    public bool? GraphScaleEnabled
    {
        get
        {
            if (!SupportsGraphScale) return false;
            var states = Widgets.Select(widget =>
            {
                var scale = widget.Path.Child("scale");
                return _document.GetNode(scale)?.Kind == LayoutNodeKind.Mapping
                    && (!_document.Exists(scale.Child("enabled"))
                        || _document.TryGetScalar(scale.Child("enabled"), out var value) && value == "true");
            }).Distinct().ToList();
            return states.Count == 1 ? states[0] : null;
        }
    }

    /// One command for the entire selection, preserving disabled settings and exact undo text.
    public EditorCommand SetGraphScaleEnabled(bool enabled)
    {
        if (!CanSetGraphScale) throw new PropertyValueException(ModuleText.Get("GraphScaleReadOnly"));
        var paths = Widgets.Select(widget => widget.Path.Child("scale")).ToList();
        return new EditDocument(ModuleText.Get(enabled ? "ShowScale" : "HideScale"), document => paths.Aggregate(document, (current, scale) =>
            enabled || current.Exists(scale)
                ? EditDocument.Set(current, scale.Child("enabled"), new YamlText(enabled ? "true" : "false"))
                : current));
    }
}
