using Marquee.Core.Expressions;
using Marquee.Core.Sensors;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

public class NumericDisplayWritingTests
{
    const string Layout = "canvas: { orientation: landscape }\nwidgets:\n"
        + "  - type: value\n    at: [0, 0]\n    size: [300, 60]\n"
        + "    source: gpu.clock\n    format: '{0:0} MHz'\n";
    static readonly DisplayFormat GHz = new(2, "GHz", DisplayScale.DivideBy1000);
    static readonly YamlPath Widget = YamlPath.Parse("widgets[0]");

    static PropertyModel Model(EditorSession session)
    {
        session.Select([Widget]);
        return PropertyModel.For(session);
    }

    static string Format(EditorSession session) => ((YamlText)PropertyModel.For(session).Row("format")!.Value!).Value;

    [Theory]
    [InlineData("gpu.clock")]
    [InlineData("(gpu.clock + 10) / 1000")]
    [InlineData("&clock gpu.clock")]
    public void Only_format_changes_in_one_reversible_step(string source)
    {
        var original = Layout.Replace("source: gpu.clock", "source: " + source);
        using var folder = TempTheme.With(original);
        using var session = folder.Open();
        session.Apply(Model(session).SetNumericDisplay(GHz));
        Assert.Equal(original.Replace("{0:0} MHz", "{0:0,.00} GHz"), session.Document.Text);
        Assert.Equal(1, session.History.Count);
        Assert.Equal("Change units and decimals", session.History.NextUndo!.Label);
        var changed = session.Document.Text;
        Assert.True(session.Undo());
        Assert.Equal(original, session.Document.Text);
        Assert.True(session.Redo());
        Assert.Equal(changed, session.Document.Text);

        // Save the edited document and reopen it through the same folder loader.
        File.WriteAllText(folder.LayoutPath, session.Document.Text);
        using var reopened = folder.Open();
        reopened.Apply(Model(reopened).SetNumericDisplay(GHz with { Decimals = 3 }));
        Assert.Equal("{0:0,.000} GHz", Format(reopened));
        var once = reopened.Document.Text;
        reopened.Apply(Model(reopened).SetNumericDisplay(GHz with { Decimals = 3 }));
        Assert.Equal(once, reopened.Document.Text);
        reopened.Apply(Model(reopened).SetNumericDisplay(GHz with { Decimals = 3, Scale = DisplayScale.None }));
        Assert.Equal("{0:0.000} GHz", Format(reopened));
        Assert.Contains("source: " + source + "\n", reopened.Document.Text);
    }

    [Theory]
    [InlineData("duration")]
    [InlineData("bytes")]
    [InlineData("time")]
    [InlineData("{0:N3} MHz")]
    [InlineData(null)]
    public void Reading_never_converts_helpers_custom_or_absent_formats(string? format)
    {
        var original = format is null ? Layout.Replace("    format: '{0:0} MHz'\n", "")
            : Layout.Replace("{0:0} MHz", format);
        using var folder = TempTheme.With(original);
        using var session = folder.Open();
        var model = Model(session);
        Assert.True(model.SupportsNumericDisplay);
        Assert.Equal(original, session.Document.Text);
        Assert.Equal(0, session.History.Count);
        session.Apply(model.SetNumericDisplay(GHz));
        Assert.Equal("{0:0,.00} GHz", Format(session));
        Assert.Contains("source: gpu.clock\n", session.Document.Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Anchored_and_aliased_formats_refuse_writes(int index)
    {
        var original = Layout.Replace("format: '", "format: &f '")
            + "  - { type: value, at: [0, 60], size: [300, 60], source: gpu.clock, format: *f }\n";
        using var folder = TempTheme.With(original);
        using var session = folder.Open();
        session.Select([YamlPath.Parse($"widgets[{index}]")]);
        Assert.Throws<PropertyValueException>(() => PropertyModel.For(session).SetNumericDisplay(GHz));
        Assert.Equal(original, session.Document.Text);
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void An_aliased_source_does_not_block_an_independent_format()
    {
        var original = Layout.Replace("source: gpu.clock", "source: &clock gpu.clock")
            + "  - { type: value, at: [0, 60], size: [300, 60], source: *clock, format: '{0:0} MHz' }\n";
        using var folder = TempTheme.With(original);
        using var session = folder.Open();
        session.Select([YamlPath.Parse("widgets[1]")]);
        session.Apply(PropertyModel.For(session).SetNumericDisplay(GHz));
        Assert.Contains("source: *clock", session.Document.Text);
        Assert.Contains("source: &clock gpu.clock", session.Document.Text);
        Assert.Equal("{0:0,.00} GHz", Format(session));
    }

    [Fact]
    public void Unsupported_targets_and_invalid_choices_leave_the_document_untouched()
    {
        using var folder = TempTheme.With(Layout);
        using var session = folder.Open();
        Assert.Throws<PropertyValueException>(() => PropertyModel.For(session).SetNumericDisplay(GHz));
        var model = Model(session);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.SetNumericDisplay(GHz with { Decimals = 4 }));
        Assert.Throws<PropertyValueException>(() => model.SetNumericDisplay(GHz with { Scale = (DisplayScale)42 }));
        Assert.Equal(Layout, session.Document.Text);
        session.Apply(model.SplitIntoSpans());
        var spans = session.Document.Text;
        Assert.Throws<PropertyValueException>(() => Model(session).SetNumericDisplay(GHz));
        Assert.Equal(spans, session.Document.Text);
    }

    [Fact]
    public void Multiple_values_and_non_value_formats_are_not_supported()
    {
        using var folder = TempTheme.With(Layout + "  - { type: value, at: [0, 60], size: [300, 60], source: cpu.temp }\n");
        using var session = folder.Open();
        session.Select([Widget, YamlPath.Parse("widgets[1]")]);
        Assert.Throws<PropertyValueException>(() => PropertyModel.For(session).SetNumericDisplay(GHz));
        using var otherFolder = TempTheme.With(Layout.Replace("type: value", "type: graph").Replace("    format: '{0:0} MHz'\n", ""));
        using var other = otherFolder.Open();
        Assert.Throws<PropertyValueException>(() => Model(other).SetNumericDisplay(GHz));
    }

    [Fact]
    public void Scaling_formats_the_smoothed_reading_and_keeps_warning_thresholds()
    {
        var original = Layout + "    smooth: 1000\n    when:\n"
            + "      - { above: 2000, style: { color: '#FF0000' } }\n"
            + "ring: { source: gpu.clock, when: [{ above: 2000, color: '#FF0000' }] }\n";
        using var folder = TempTheme.With(original);
        using var session = folder.Open();
        var store = new SensorStore();
        store.Set("gpu.clock", 2345);
        var before = Assert.IsType<ValueWidget>(session.Theme!.Spec.Widgets[0]);
        Assert.True(before.When.Single().Matches(before.Source!.Evaluate(store.Snapshot()), false));
        var ringBefore = Assert.IsType<RingSpec>(session.Theme.Spec.Ring);
        Assert.True(ringBefore.When.Single().Matches(ringBefore.Source!.Evaluate(store.Snapshot()), false));
        session.Apply(Model(session).SetNumericDisplay(GHz));
        var widget = Assert.IsType<ValueWidget>(session.Theme!.Spec.Widgets[0]);
        Assert.Equal(original.Replace("{0:0} MHz", "{0:0,.00} GHz"), session.Document.Text);
        Assert.Equal(2000, widget.When.Single().Number);
        Assert.True(widget.When.Single().Matches(widget.Source!.Evaluate(store.Snapshot()), false));
        var ringAfter = Assert.IsType<RingSpec>(session.Theme.Spec.Ring);
        Assert.Equal(2000, ringAfter.When.Single().Number);
        Assert.True(ringAfter.When.Single().Matches(ringAfter.Source!.Evaluate(store.Snapshot()), false));
        Assert.Equal("2.35 GHz", Formatting.Apply(widget.Format, widget.Source.Evaluate(store.Snapshot())!.Value));

        // Compare actual rendered pixels with a static text widget, including the warning colour.
        using var expectedFolder = TempTheme.With("canvas: { orientation: landscape }\nwidgets:\n"
            + "  - { type: text, at: [0, 0], size: [300, 60], text: '2.35 GHz', style: { color: '#FF0000' } }\n");
        using var expected = expectedFolder.Open();
        using (var actual = session.RenderFrame(store.Snapshot(), TimeSpan.Zero)!)
        using (var reference = expected.RenderFrame(TimeSpan.Zero)!)
            Assert.Equal(reference.Encode().ToArray(), actual.Encode().ToArray());

        // Start a fresh renderer at 1000, then move to 2345. Halfway through cubic ease-out is 2176.875.
        using var smoothed = folder.Open();
        smoothed.Apply(Model(smoothed).SetNumericDisplay(GHz));
        store.Set("gpu.clock", 1000);
        using var initial = smoothed.RenderFrame(store.Snapshot(), TimeSpan.Zero);
        store.Set("gpu.clock", 2345);
        using var start = smoothed.RenderFrame(store.Snapshot(), TimeSpan.FromMilliseconds(100));
        using var halfway = smoothed.RenderFrame(store.Snapshot(), TimeSpan.FromMilliseconds(600))!;
        expected.Apply(new SetValue(YamlPath.Parse("widgets[0].text"), "2.18 GHz"));
        using var expectedHalfway = expected.RenderFrame(TimeSpan.Zero)!;
        Assert.Equal(expectedHalfway.Encode().ToArray(), halfway.Encode().ToArray());
    }
}
