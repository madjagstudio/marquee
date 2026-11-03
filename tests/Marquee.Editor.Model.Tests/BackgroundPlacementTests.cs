using Marquee.Core.Themes.Editing;
using Marquee.Editor.Model.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Editor.Model.Tests;

public class BackgroundPlacementTests
{
    const string Implicit = "canvas: { orientation: landscape }\nbackground:\n  - fill: '#123456' # keep\n";
    static readonly YamlPath Layer = YamlPath.Parse("background[0]");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bom_is_preserved_through_placement_preview_commit_and_undo(bool preview)
    {
        var yaml = "\uFEFF" + Implicit;
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        Assert.Equal(yaml, session.Document.Text);
        var placement = new BackgroundPlacement(Layer, SKRect.Create(12, 8, 1920, 480), 30);
        if (preview)
        {
            session.BeginBackgroundPreview(Layer);
            session.PreviewBackground(placement);
            using var frame = session.RenderFrame(TimeSpan.Zero);
            Assert.NotNull(frame);
            session.CommitPreview();
        }
        else session.Apply(new PlaceBackgroundLayer(placement));
        Assert.StartsWith("\uFEFF", session.Document.Text);
        Assert.False(session.IsPaused);
        Assert.Equal(placement.Bounds, BackgroundGeometry.Of(session).Find(Layer)!.Bounds);
        Assert.True(session.Undo());
        Assert.Equal(yaml, session.Document.Text);
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(false, 8192f)]
    [InlineData(true, 8192f)]
    public void Size_roundoff_is_accepted_and_serialized_within_limits(bool preview, float size)
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        // Subtracting fractional endpoints can put a valid size just outside the limits.
        var rounded = size == 1 ? MathF.BitDecrement(size) : MathF.BitIncrement(size);
        var placement = new BackgroundPlacement(Layer, SKRect.Create(rounded, rounded), 0);
        if (preview)
        {
            session.BeginBackgroundPreview(Layer);
            session.PreviewBackground(placement);
            using var frame = session.RenderFrame(TimeSpan.Zero);
            Assert.NotNull(frame);
            session.CommitPreview();
        }
        else session.Apply(new PlaceBackgroundLayer(placement));
        Assert.False(session.IsPaused);
        Assert.Equal(new SKSize(size, size), session.Theme!.Spec.Background[0].Size);
        Assert.True(session.Undo());
        Assert.Equal(Implicit, session.Document.Text);
    }

    [Fact]
    public void Moving_a_valid_fractional_box_does_not_rewrite_its_rounded_size()
    {
        var yaml = Implicit.Replace("# keep", "\n    at: [0.3, 0.3]\n    size: [1.00, 1.00]");
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        var original = BackgroundGeometry.Of(session).Find(Layer)!;
        Assert.True(original.Bounds.Width < 1);
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(new(Layer, SKRect.Create(1.3f, 1.3f, 1, 1), 0));
        session.CommitPreview();
        Assert.False(session.IsPaused);
        Assert.Contains("size: [1.00, 1.00]", session.Document.Text);
    }

    [Fact]
    public void Moving_an_implicit_layer_keeps_its_size_implicit_and_undo_restores_text()
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(12, 8, 1920, 480), 0)));

        Assert.Contains("at: [12, 8]", session.Document.Text);
        Assert.False(session.Document.Exists(Layer.Child("size")));
        Assert.False(session.Document.Exists(Layer.Child("rotate")));
        Assert.Contains("# keep", session.Document.Text);
        Assert.Equal(Layer, session.SelectedLayer);
        Assert.Equal(1, session.History.Count);
        Assert.Equal("Move", session.History.NextUndo?.Label);
        var after = session.Document.Text;
        Assert.True(session.Undo());
        Assert.Equal(Implicit, session.Document.Text);
        Assert.Empty(session.Selection);
        Assert.True(session.Redo());
        Assert.Equal(after, session.Document.Text);
        Assert.Equal(Layer, session.SelectedLayer);
    }

    [Fact]
    public void Resize_and_rotate_write_only_changed_keys_and_zero_removes_rotation()
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        var box = SKRect.Create(120.5f, 80.25f);
        session.Apply(new PlaceBackgroundLayer(new(Layer, box, 0)) { Description = "Resize" });
        Assert.False(session.Document.Exists(Layer.Child("at")));
        Assert.False(session.Document.Exists(Layer.Child("rotate")));
        Assert.Contains("size: [120.5, 80.25]", session.Document.Text);
        Assert.Equal("Resize", session.History.NextUndo?.Label);
        var resized = session.Document.Text;
        session.Apply(new PlaceBackgroundLayer(new(Layer, box, -17.5f)) { Description = "Rotate" });
        Assert.Equal("Rotate", session.History.NextUndo?.Label);
        Assert.Contains("rotate: -17.5", session.Document.Text);
        session.Apply(new PlaceBackgroundLayer(new(Layer, box, 0)));
        Assert.Equal(resized, session.Document.Text);
    }

    [Fact]
    public void Rotation_alone_leaves_position_and_size_implicit()
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(1920, 480), 360)));
        Assert.False(session.Document.Exists(Layer.Child("at")));
        Assert.False(session.Document.Exists(Layer.Child("size")));
        Assert.Contains("rotate: 360", session.Document.Text);
    }

    [Fact]
    public void Unchanged_geometry_does_not_materialize_defaults_or_create_history()
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(1920, 480), 0)));
        Assert.Equal(Implicit, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", false)]
    [InlineData("\n", true)]
    [InlineData("\r\n", true)]
    public void Edits_preserve_sequence_style_unrelated_text_and_line_endings(string newline, bool flow)
    {
        var yaml = flow
            ? "canvas: { orientation: landscape }\nbackground: [{ fill: '#123456', at: [10.00, 20.00], size: [100.00, 80.00], opacity: 0.50 }] # keep\n"
            : "canvas: { orientation: landscape }\nbackground:\n  - fill: '#123456' # keep\n    at:\n      - 10.00 # x\n      - 20.00\n    size: [100.00, 80.00]\n    opacity: 0.50\n";
        yaml = yaml.Replace("\n", newline);
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(12.5f, 20, 100, 90), 0)));
        Assert.Equal(yaml.Replace("10.00", "12.5").Replace("80.00", "90"), session.Document.Text);
        session.Undo();
        Assert.Equal(yaml, session.Document.Text);
    }

    [Fact]
    public void Placement_reads_the_current_document_instead_of_loaded_geometry()
    {
        var document = LayoutDocument.Open(Implicit.Replace("# keep", "\n    at: [10, 20]\n    size: [100, 80]\n    rotate: 30"));
        var context = new CommandContext(document, WidgetTree.Empty, [], new SKSizeI(1920, 480));
        var result = new PlaceBackgroundLayer(new(Layer, SKRect.Create(10, 25, 100, 80), 30)).Run(context);
        Assert.Equal(document.Text.Replace("[10, 20]", "[10, 25]"), result.Document.Text);
        Assert.Equal([Layer], result.Selection);
    }

    [Theory]
    [InlineData(-360f)]
    [InlineData(360f)]
    public void Inclusive_limits_and_negative_fractional_positions_are_accepted(float rotate)
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        var box = SKRect.Create(-12.5f, -8.25f, 1, 8192);
        session.Apply(new PlaceBackgroundLayer(new(Layer, box, rotate)));
        var layer = BackgroundGeometry.Of(session).Find(Layer)!;
        Assert.Equal(box, layer.Bounds);
        Assert.Equal(rotate, layer.Rotate);
    }

    [Fact]
    public void Undo_restores_widget_selection_and_redo_restores_exclusive_background_selection()
    {
        var yaml = Implicit + "widgets: [{ type: text, at: [0, 0], size: [100, 20], text: Hi }]\n";
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        var widget = YamlPath.Parse("widgets[0]");
        session.Select([widget]);
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(12, 8, 1920, 480), 0)));
        Assert.Equal([Layer], session.Selection);
        session.Undo();
        Assert.Equal([widget], session.Selection);
        Assert.Equal(yaml, session.Document.Text);
        session.Redo();
        Assert.Equal([Layer], session.Selection);
        Assert.EndsWith("widgets: [{ type: text, at: [0, 0], size: [100, 20], text: Hi }]\n", session.Document.Text);
    }

    [Fact]
    public void An_implicit_layer_move_uses_the_current_orientation_for_its_unwritten_size()
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        session.Apply(new SetOrientation("portrait", false));
        session.Apply(new PlaceBackgroundLayer(new(Layer, SKRect.Create(-12.5f, 8, 480, 1920), 0)));
        Assert.False(session.Document.Exists(Layer.Child("size")));
        Assert.Equal(SKRect.Create(-12.5f, 8, 480, 1920), BackgroundGeometry.Of(session).Find(Layer)!.Bounds);
    }

    public static IEnumerable<object[]> InvalidPlacements()
    {
        foreach (var box in new[] {
            SKRect.Create(float.NaN, 0, 100, 80), SKRect.Create(0, float.PositiveInfinity, 100, 80),
            SKRect.Create(0, 0, float.PositiveInfinity, 80), SKRect.Create(0, 0, 100, float.NaN),
            SKRect.Create(0, 0, 0, 80), SKRect.Create(0, 0, 100, -1), SKRect.Create(0, 0, 0.5f, 80),
            SKRect.Create(0, 0, 0.998f, 80), SKRect.Create(0, 0, 100, 8192.002f),
            SKRect.Create(0, 0, 8193, 80), SKRect.Create(0, 0, 100, 8193),
            new SKRect(-float.MaxValue, 0, float.MaxValue, 80) })
            yield return [box, 0f];
        foreach (var rotate in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -361, 361 })
            yield return [SKRect.Create(100, 80), rotate];
    }

    [Theory]
    [MemberData(nameof(InvalidPlacements))]
    public void Invalid_values_are_refused_without_changes(SKRect box, float rotate)
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        session.Select([Layer]);
        Assert.Throws<LayoutEditException>(() => session.Apply(new PlaceBackgroundLayer(new(Layer, box, rotate))));
        Assert.Equal(Implicit, session.Document.Text);
        Assert.Equal(Layer, session.SelectedLayer);
        Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData("widgets[0]")]
    [InlineData("background")]
    [InlineData("background[0].fill")]
    [InlineData("background[1]")]
    public void Invalid_paths_are_refused_without_changes(string path)
    {
        using var theme = TempTheme.With(Implicit);
        using var session = theme.Open();
        Assert.Throws<ArgumentException>(() => session.Apply(new PlaceBackgroundLayer(new(YamlPath.Parse(path), SKRect.Create(100, 80), 0))));
        Assert.Equal(Implicit, session.Document.Text);
        Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Anchored_and_aliased_layers_refuse_placement(int index)
    {
        const string yaml = "canvas: { orientation: landscape }\nbackground:\n  - &sky { fill: '#123456' }\n  - *sky\n";
        using var theme = TempTheme.With(yaml);
        using var session = theme.Open();
        Assert.Throws<LayoutEditException>(() => session.Apply(new PlaceBackgroundLayer(
            new(YamlPath.Parse($"background[{index}]"), SKRect.Create(100, 80), 0))));
        Assert.Equal(yaml, session.Document.Text);
        Assert.False(session.CanUndo);
    }
}
