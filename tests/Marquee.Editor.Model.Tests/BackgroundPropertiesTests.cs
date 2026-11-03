using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

/// Background and canvas properties come from the catalog and use the existing property commands.
public class BackgroundPropertiesTests
{
    [Theory]
    [InlineData("fill: \"#102030\"", "fill", new[] { "at", "size", "rotate", "opacity", "blend", "hidden", "locked", "name", "fill" })]
    [InlineData("image: images/a.png", "image", new[] { "at", "size", "rotate", "opacity", "blend", "hidden", "locked", "name", "image", "fit" })]
    [InlineData("video: video/a.mp4", "video", new[] { "at", "size", "rotate", "opacity", "blend", "hidden", "locked", "name", "video", "fit" })]
    [InlineData("shader: shaders/a.sksl", "shader", new[] { "at", "size", "rotate", "opacity", "blend", "hidden", "locked", "name", "shader", "uniforms", "scale" })]
    public void A_layer_lists_its_kinds_keys(string layer, string kind, string[] rows)
    {
        var document = LayoutDocument.Open($"canvas: {{ orientation: landscape }}\nbackground:\n  - {layer}\nwidgets: []\n");

        var model = PropertyModel.ForLayer(document, YamlPath.Parse("background[0]"));

        Assert.Equal(PropertyTargetKind.Layer, model.Target);
        Assert.Equal(kind, model.Type);
        Assert.Equal(rows, model.Rows.Select(row => row.Name));
        Assert.Empty(model.Style);
        Assert.Null(model.StyleUse);
        Assert.Empty(model.Rules);
    }

    [Fact]
    public void A_layer_without_a_kind_lists_only_common_rows()
    {
        var document = LayoutDocument.Open("background: [ { name: Sky } ]\n");

        var model = PropertyModel.ForLayer(document, YamlPath.Parse("background[0]"));

        Assert.Equal(PropertyTargetKind.Layer, model.Target);
        Assert.Null(model.Type);
        Assert.Equal(["at", "size", "rotate", "opacity", "blend", "hidden", "locked", "name"], model.Rows.Select(row => row.Name));
        Assert.Empty(model.Style);
        Assert.Null(model.StyleUse);
        Assert.Empty(model.Rules);
    }

    [Fact]
    public void Setting_a_layers_fill_writes_only_that_key()
    {
        const string layout = "canvas: { orientation: landscape }\nbackground:\n  - fill: \"#102030\" # night\nwidgets: []\n";
        using var theme = TempTheme.With(layout);
        using var session = EditorSession.Open(theme.Folder);
        session.Select([YamlPath.Parse("background[0]")]);
        var model = PropertyModel.For(session);

        session.Apply(model.Set(model.Row("fill")!, YamlValue.Parse("\"#FF0000\"")));

        Assert.Equal("canvas: { orientation: landscape }\nbackground:\n  - fill: \"#FF0000\" # night\nwidgets: []\n", session.Document.Text);
        Assert.True(session.Undo());
        Assert.Equal(layout, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void With_nothing_selected_the_panel_is_the_canvas()
    {
        using var theme = TempTheme.With("canvas: { orientation: landscape, fps: 30 }\nwidgets: []\n");
        using var session = EditorSession.Open(theme.Folder);

        var model = PropertyModel.For(session);

        Assert.Equal(PropertyTargetKind.Canvas, model.Target);
        Assert.Equal(["canvas.orientation", "canvas.fps"], model.Rows.Select(row => row.Name));
        Assert.Empty(model.Style);
        Assert.Null(model.StyleUse);
        Assert.Empty(model.Rules);
        session.Apply(model.Set(model.Row("canvas.fps")!, YamlValue.Parse("60")));
        Assert.Contains("fps: 60", session.Document.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reset_removes_an_optional_key_and_undo_restores_the_exact_text(bool layer)
    {
        const string layout = "canvas: { orientation: landscape, fps: 30 }\nbackground:\n  - fill: \"#102030\"\n    opacity: 0.5 # dim\nwidgets: []\n";
        using var theme = TempTheme.With(layout);
        using var session = theme.Open();
        if (layer) session.Select([YamlPath.Parse("background[0]")]);
        var model = PropertyModel.For(session);
        var row = model.Row(layer ? "opacity" : "canvas.fps")!;

        session.Apply(model.Reset(row));

        Assert.False(session.Document.Exists(YamlPath.Parse(layer ? "background[0].opacity" : "canvas.fps")));
        Assert.True(session.Undo());
        Assert.Equal(layout, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void A_locked_layers_rows_are_read_only()
    {
        var document = LayoutDocument.Open("canvas: { orientation: landscape }\nbackground:\n  - fill: '#102030'\n    locked: true\n");

        var model = PropertyModel.ForLayer(document, YamlPath.Parse("background[0]"));

        Assert.All(model.Rows, row => Assert.False(row.IsEditable));
        Assert.Throws<PropertyValueException>(() => model.Set(model.Row("fill")!, YamlValue.Parse("'#FFFFFF'")));
        Assert.Throws<PropertyValueException>(() => model.Reset(model.Row("locked")!));
    }

    [Theory]
    [InlineData("canvas: &screen { orientation: landscape }\n", true)]
    [InlineData("canvas: { orientation: landscape }\nbackground:\n  - &layer { fill: '#102030' }\n", false)]
    public void Anchored_owners_are_read_only_including_missing_properties(string layout, bool canvas)
    {
        var document = LayoutDocument.Open(layout);

        var model = canvas ? PropertyModel.ForCanvas(document) : PropertyModel.ForLayer(document, YamlPath.Parse("background[0]"));

        Assert.All(model.Rows, row => Assert.False(row.IsEditable));
    }

    [Theory]
    [InlineData("at", "[-12.5, 8.25]")]
    [InlineData("size", "[1, 8192]")]
    [InlineData("size", "[120.5, 80.25]")]
    [InlineData("rotate", "-360")]
    [InlineData("rotate", "360")]
    public void Geometry_rows_accept_valid_values_and_reset_to_omitted_defaults(string key, string value)
    {
        const string yaml = "canvas: { orientation: landscape }\nbackground: [{ fill: '#123456' }]\n";
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        var layer = YamlPath.Parse("background[0]");
        session.Select([layer]);
        var model = PropertyModel.For(session);
        var row = model.Row(key)!;
        Assert.True(row.IsEditable);
        Assert.True(row.CanReset);
        Assert.Null(model.Validate(row, YamlValue.Parse(value)));
        session.Apply(model.Set(row, YamlValue.Parse(value)));
        Assert.True(session.Document.Exists(layer.Child(key)));
        model = PropertyModel.For(session);
        session.Apply(model.Reset(model.Row(key)!));
        Assert.False(session.Document.Exists(layer.Child(key)));
        Assert.Null(session.LoadError);
        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Equal(yaml, session.Document.Text);
    }

    [Theory]
    [InlineData("at", "[1]")]
    [InlineData("at", "[1, 2, 3]")]
    [InlineData("at", "[.nan, 2]")]
    [InlineData("size", "[0, 80]")]
    [InlineData("size", "[100, -1]")]
    [InlineData("size", "[8193, 80]")]
    [InlineData("size", "[100, 8193]")]
    [InlineData("size", "[100, .inf]")]
    [InlineData("rotate", "361")]
    [InlineData("rotate", "-361")]
    [InlineData("rotate", ".nan")]
    public void Geometry_rows_refuse_invalid_values_without_changing_the_document(string key, string value)
    {
        const string yaml = "canvas: { orientation: landscape }\nbackground: [{ fill: '#123456' }]\n";
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        session.Select([YamlPath.Parse("background[0]")]);
        var model = PropertyModel.For(session);
        var row = model.Row(key)!;
        Assert.NotNull(model.Validate(row, YamlValue.Parse(value)));
        Assert.Throws<PropertyValueException>(() => session.Apply(model.Set(row, YamlValue.Parse(value))));
        Assert.Equal(yaml, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Missing_size_stays_dynamic_when_orientation_changes_and_after_a_property_reset()
    {
        using var theme = TempTheme.With("canvas: { orientation: landscape }\nbackground: [{ fill: '#123456' }]\n");
        using var session = theme.Open();
        var layer = YamlPath.Parse("background[0]");
        session.Select([layer]);
        var row = PropertyModel.For(session).Row("size")!;
        Assert.False(row.IsSet);
        Assert.Null(row.Default);
        session.Apply(new SetOrientation("portrait", false));
        Assert.Equal(SkiaSharp.SKRect.Create(480, 1920), BackgroundGeometry.Of(session).Find(layer)!.Bounds);
        var model = PropertyModel.For(session);
        session.Apply(model.Set(model.Row("size")!, YamlValue.Parse("[100, 80]")));
        model = PropertyModel.For(session);
        session.Apply(model.Reset(model.Row("size")!));
        Assert.Equal(SkiaSharp.SKRect.Create(480, 1920), BackgroundGeometry.Of(session).Find(layer)!.Bounds);
        session.Apply(new SetOrientation("landscape", false));
        Assert.Equal(SkiaSharp.SKRect.Create(1920, 480), BackgroundGeometry.Of(session).Find(layer)!.Bounds);
        Assert.False(session.Document.Exists(layer.Child("size")));
    }
}
