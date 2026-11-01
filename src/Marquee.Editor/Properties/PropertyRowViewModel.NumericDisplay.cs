using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model;
using Marquee.Editor.Mvvm;
using Marquee.Editor.Resources;

namespace Marquee.Editor.Properties;

public sealed partial class PropertyRowViewModel
{
    DisplayFormat? _documentDisplay;
    int? _displayDecimals;
    string _displaySuffix = "";
    DisplayScale _selectedDisplayScale;

    public bool SupportsNumericDisplay => Name == "format" && _owner.Model?.SupportsNumericDisplay == true;
    public bool ShowNumericDisplaySelectionHint => Name == "format"
        && _owner.Model is { Target: PropertyTargetKind.Widgets, Type: "value", Widgets.Count: > 1 };
    public bool IsCustomDisplayFormat => SupportsNumericDisplay && _documentDisplay is null;
    public string NumericDisplayApplyLabel => IsCustomDisplayFormat ? Strings.UseNumberSettings : Strings.ApplyNumberSettings;
    public IReadOnlyList<DisplayDecimalOption> DisplayDecimalChoices { get; } =
        [new(-1, Strings.DisplayDefaultDecimals), new(0, "0"), new(1, "1"), new(2, "2"), new(3, "3")];

    // A concrete value keeps Default selectable in WPF, where a null selection means no item.
    public int SelectedDisplayDecimals
    {
        get => DisplayDecimals ?? -1;
        set => DisplayDecimals = value == -1 ? null : value;
    }

    public IReadOnlyList<DisplayScaleOption> DisplayScaleChoices { get; } =
        [new(DisplayScale.None, Strings.DisplayScaleNone), new(DisplayScale.DivideBy1000, Strings.DisplayScaleThousand)];

    public int? DisplayDecimals
    {
        get => _displayDecimals;
        set
        {
            if (!Set(ref _displayDecimals, value)) return;
            Raise(nameof(SelectedDisplayDecimals));
            RefreshNumericDisplay();
        }
    }

    public string DisplaySuffix
    {
        get => _displaySuffix;
        set { if (Set(ref _displaySuffix, value)) RefreshNumericDisplay(); }
    }

    public DisplayScale SelectedDisplayScale
    {
        get => _selectedDisplayScale;
        set { if (Set(ref _selectedDisplayScale, value)) RefreshNumericDisplay(); }
    }

    DisplayFormat StagedDisplay => new(DisplayDecimals, DisplaySuffix, SelectedDisplayScale,
        _documentDisplay?.SpaceBeforeSuffix ?? true);

    public bool CanApplyNumericDisplay => SupportsNumericDisplay && IsEditable && !_dirty
        && DisplayDecimals is not (< 0 or > 3) && Enum.IsDefined(SelectedDisplayScale)
        && StagedDisplay != _documentDisplay
        && _owner.Model!.Validate(_row, new YamlText(NumericDisplay.WriteFormat(StagedDisplay))) is null;

    public RelayCommand ApplyNumericDisplayCommand { get; }

    void ApplyNumericDisplay()
    {
        if (CanApplyNumericDisplay && _owner.Model is { } model)
            _owner.Write(() => model.SetNumericDisplay(StagedDisplay));
    }

    void LoadNumericDisplay()
    {
        _documentDisplay = SupportsNumericDisplay
            ? NumericDisplay.ReadFormat((_row.Value as YamlText)?.Value) : null;
        var display = _documentDisplay ?? new DisplayFormat(2, "");
        _displayDecimals = display.Decimals;
        _displaySuffix = display.Suffix;
        _selectedDisplayScale = display.Scale;
        RefreshNumericDisplay();
    }

    void RefreshNumericDisplay()
    {
        Raise(nameof(CanApplyNumericDisplay));
        ApplyNumericDisplayCommand.Refresh();
    }
}

public sealed record DisplayScaleOption(DisplayScale Scale, string Label);

public sealed record DisplayDecimalOption(int Decimals, string Label);
