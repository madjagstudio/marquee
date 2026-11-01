using Marquee.Core.Themes.Editing;

namespace Marquee.Editor.Model;

public sealed partial class PropertyModel
{
    public bool SupportsNumericDisplay => Target == PropertyTargetKind.Widgets && Widgets.Count == 1
        && Type == "value" && !_document.Exists(Widgets[0].Path.Child("spans"));

    public EditorCommand SetNumericDisplay(DisplayFormat format)
    {
        if (!SupportsNumericDisplay || Row("format") is not { } formatRow)
            throw new PropertyValueException("Select one value widget without spans to change units and decimals.");
        if (!Enum.IsDefined(format.Scale)) throw new PropertyValueException("Choose a supported display scale.");
        var formatValue = new YamlText(NumericDisplay.WriteFormat(format));
        if (Validate(formatRow, formatValue) is { } reason) throw new PropertyValueException(reason);
        return new EditDocument("Change units and decimals", document =>
            Write(document, formatRow.Targets.Single(), formatValue));
    }
}
