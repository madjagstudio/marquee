using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

public class GraphScaleEditingTests
{
    const string Header = "canvas: { orientation: landscape }\n";
    static string Graph(string suffix = "") => "  - { type: graph, at: [0, 0], size: [300, 120], source: cpu.load" + suffix + " }\n";
    static PropertyModel Select(EditorSession session, params int[] indices)
    {
        session.Select(indices.Select(i => YamlPath.Parse($"widgets[{i}]")));
        return PropertyModel.For(session);
    }
    static GraphWidget Parsed(EditorSession session) => Assert.IsType<GraphWidget>(session.Theme!.Spec.Widgets[0]);
    static void Set(EditorSession session, string name, string value)
    {
        var model = PropertyModel.For(session);
        session.Apply(model.Set(model.Row(name)!, value));
        Assert.Null(session.LoadError);
    }

    [Theory]
    [InlineData("{ enabled: yes }")]
    [InlineData("{ enabled: null }")]
    [InlineData("{ enabled: [] }")]
    [InlineData("{ enabled: {} }")]
    [InlineData("true")]
    [InlineData("null")]
    public void Malformed_scale_is_never_shown_as_enabled(string scale)
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph());
        using var session = theme.Open();
        var malformed = LayoutDocument.Open(Header + "widgets:\n" + Graph(", scale: " + scale));
        var model = PropertyModel.Build(malformed, session.Widgets);
        Assert.True(model.SupportsGraphScale);
        Assert.False(model.GraphScaleEnabled);
        Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(", scale: {}", true)]
    [InlineData(", scale: { enabled: false }", false)]
    public void Selection_reads_effective_scale_state_without_writing(string suffix, bool expected)
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph(suffix));
        using var session = theme.Open();
        var before = session.Document.Text;
        var model = Select(session, 0);
        Assert.True(model.SupportsGraphScale);
        Assert.True(model.CanSetGraphScale);
        Assert.Equal((bool?)expected, model.GraphScaleEnabled);
        Assert.Equal(before, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Absent_scale_turns_on_with_defaults_and_undo_restores_complete_absence()
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph());
        using var session = theme.Open();
        var model = Select(session, 0);
        session.Apply(model.SetGraphScaleEnabled(false));
        Assert.Equal(theme.Text, session.Document.Text);
        Assert.False(session.CanUndo);
        session.Apply(model.SetGraphScaleEnabled(true));
        Assert.True(Parsed(session).Scale!.Enabled);
        Assert.True(Parsed(session).Scale!.Labels);
        Assert.Equal(3, Parsed(session).Scale!.Gridlines);
        Assert.Equal(1, session.History.Count);
        session.Undo();
        Assert.Equal(theme.Text, session.Document.Text);
        session.Redo();
        Assert.True(PropertyModel.For(session).GraphScaleEnabled);
    }

    [Fact]
    public void Toggle_retains_settings_comments_and_unrelated_graph_properties()
    {
        const string layout = Header + "widgets:\n  - type: graph\n    at: [0, 0]\n    size: [300, 120]\n    source: cpu.load\n"
            + "    min: 0\n    max: 100\n    kind: area\n    grid: { lines: 7 }\n    style: { color: '#123456' }\n    format: '{0:0}%'\n"
            + "    scale:\n      labels: false # keep labels off\n      gridlines: 5 # keep this count\n      color: '#abcdef80'\n      label_style: { size: 18 }\n";
        using var theme = TempTheme.With(layout);
        using var session = theme.Open();
        Select(session, 0);
        var original = Parsed(session);
        var hide = PropertyModel.For(session).SetGraphScaleEnabled(false);
        Assert.Equal("Hide scale", hide.Label);
        session.Apply(hide);
        Set(session, "scale.gridlines", "0");
        Assert.False(Parsed(session).Scale!.Enabled);
        session.Apply(PropertyModel.For(session).SetGraphScaleEnabled(true));
        Assert.Equal(original.Scale! with { Gridlines = 0 }, Parsed(session).Scale);
        Assert.Equal(original.Style, Parsed(session).Style);
        Assert.Equal(original.Grid, Parsed(session).Grid);
        Assert.Equal(original.Kind, Parsed(session).Kind);
        Assert.Equal(original.Min, Parsed(session).Min);
        Assert.Equal(original.Max, Parsed(session).Max);
        Assert.Equal(original.Format, Parsed(session).Format);
        Assert.Contains("# keep labels off", session.Document.Text);
        Assert.Contains("# keep this count", session.Document.Text);
        session.Undo(); session.Undo(); session.Undo();
        Assert.Equal(layout, session.Document.Text);
    }

    [Fact]
    public void Mixed_graphs_toggle_atomically_and_non_graph_selections_are_unsupported()
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph() + Graph(", scale: {}")
            + "  - { type: text, at: [0, 0], size: [50, 50], text: hi }\n");
        using var session = theme.Open();
        var model = Select(session, 0, 1);
        Assert.Null(model.GraphScaleEnabled);
        session.Apply(model.SetGraphScaleEnabled(true));
        Assert.True(PropertyModel.For(session).GraphScaleEnabled);
        Assert.Equal(1, session.History.Count);
        session.Undo();
        Assert.Equal(theme.Text, session.Document.Text);
        foreach (var indices in new[] { new[] { 0, 2 }, new[] { 2 }, Array.Empty<int>() })
        {
            model = Select(session, indices);
            Assert.False(model.SupportsGraphScale);
            Assert.False(model.CanSetGraphScale);
            Assert.Throws<PropertyValueException>(() => model.SetGraphScaleEnabled(true));
        }
    }

    [Theory]
    [InlineData("&scale { enabled: false, gridlines: 4 }", "*scale")]
    [InlineData("{ enabled: &enabled false }", "{ enabled: *enabled }")]
    public void Anchors_and_aliases_refuse_the_whole_selection(string first, string second)
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph() + Graph(", scale: " + first) + Graph(", scale: " + second));
        using var session = theme.Open();
        foreach (var index in new[] { 1, 2 })
        {
            var model = Select(session, 0, index);
            Assert.True(model.SupportsGraphScale);
            Assert.False(model.CanSetGraphScale);
            Assert.Throws<PropertyValueException>(() => model.SetGraphScaleEnabled(true));
            Assert.Equal(theme.Text, session.Document.Text);
            Assert.False(session.CanUndo);
        }
    }

    [Fact]
    public void Styling_is_available_while_absent_and_nested_letter_controls_write_to_label_style()
    {
        using var theme = TempTheme.With(Header + "styles: { caption: { size: 22, color: '#abcdef' } }\nwidgets:\n" + Graph());
        using var session = theme.Open();
        var model = Select(session, 0);
        var group = Assert.Single(model.MoreStyling, g => g.Title == "Scale and gridlines");
        Assert.Equal(new[] { "format", "scale" }, group.Rows.Select(r => r.Name).Order());
        Assert.Same(model.Row("scale"), model.Raw.Single(r => r.Name == "scale"));
        foreach (var key in new[] { "font", "size", "weight", "color", "italic", "underline", "strike", "case", "text_stroke.width", "text_stroke.color" })
            Assert.NotNull(model.Row("scale.label_style." + key));
        Assert.Null(model.Row("scale.label_style.fill"));
        Assert.Null(model.Row("scale.enabled"));
        Assert.Equal("12", model.Row("scale.label_style.size")!.Default);
        Assert.Equal("#FFFFFF", model.Row("scale.label_style.color")!.Default);
        Set(session, "scale.label_style", "caption");
        Assert.True(PropertyModel.For(session).GraphScaleEnabled);
        Set(session, "scale.label_style.size", "28");
        Assert.Equal(28, Parsed(session).Scale!.LabelStyle.Size);
        Assert.Contains("extends: caption", session.Document.Text);
        Assert.False(session.Document.Exists(YamlPath.Parse("widgets[0].style")));
        model = PropertyModel.For(session);
        session.Apply(model.Reset(model.Row("scale.label_style.size")!));
        Assert.Equal(new YamlText("caption"), session.Document.ValueAt(YamlPath.Parse("widgets[0].scale.label_style")));
        model = PropertyModel.For(session);
        session.Apply(model.Reset(model.Row("scale")!));
        Assert.False(PropertyModel.For(session).GraphScaleEnabled);
        Assert.Null(Parsed(session).Scale);
    }

    [Theory]
    [InlineData("format", "{0:")]
    [InlineData("scale.gridlines", "-1")]
    [InlineData("scale.gridlines", "21")]
    [InlineData("scale.gridlines", "1.5")]
    [InlineData("scale.color", "#notacolor")]
    public void Invalid_values_never_mutate_the_document(string name, string value)
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph());
        using var session = theme.Open();
        var model = Select(session, 0);
        Assert.NotNull(model.Validate(model.Row(name)!, value));
        Assert.Throws<PropertyValueException>(() => model.Set(model.Row(name)!, value));
        Assert.Equal(theme.Text, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Edited_scale_survives_save_and_reopen()
    {
        using var theme = TempTheme.With(Header + "widgets:\n" + Graph());
        using var session = theme.Open();
        Select(session, 0);
        Set(session, "scale.labels", "false");
        Set(session, "scale.gridlines", "20");
        Set(session, "scale.color", "#12345678");
        Set(session, "format", "{0:0}%");
        session.Apply(PropertyModel.For(session).SetGraphScaleEnabled(false));
        File.WriteAllText(theme.LayoutPath, session.Document.Text);
        using var reopened = theme.Open();
        Assert.Null(reopened.LoadError);
        Assert.Equal(Parsed(session).Scale, Parsed(reopened).Scale);
        Assert.Equal(Parsed(session).Format, Parsed(reopened).Format);
        Assert.False(Select(reopened, 0).GraphScaleEnabled);
    }
}
