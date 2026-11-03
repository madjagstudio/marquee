using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Core.Tests.TestSupport;
using Marquee.Editor.Model.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Editor.Model.Tests;

public class BackgroundPreviewTests
{
    const string Layout = "canvas: { orientation: landscape }\nbackground:\n  - { fill: '#FF0000', at: [100, 100], size: [200, 100] }\n";
    static readonly YamlPath Layer = YamlPath.Parse("background[0]");

    [Fact]
    public void Animated_background_preview_cancel_undo_save_and_reopen_preserve_geometry_and_stacking()
    {
        const string layout = """
            canvas: { orientation: landscape }
            background:
              - { fill: '#101018' }
              - { video: rgb.gif, fit: stretch, at: [100, 100], size: [200, 100] }
            widgets:
              - { type: shape, shape: rect, at: [470, 230], size: [20, 20], style: { fill: '#0000FF' } }
            """;
        using var theme = TempTheme.With(layout);
        File.WriteAllBytes(Path.Combine(theme.Folder, "rgb.gif"), GifWriter.Write(16, 4,
            [SKColors.Red, SKColors.Lime, SKColors.Blue],
            GifFrame.Solid(SKRectI.Create(16, 4), 0, 10), GifFrame.Solid(SKRectI.Create(16, 4), 1, 10),
            GifFrame.Solid(SKRectI.Create(16, 4), 2, 10)));
        using var saving = new Saving(theme);
        var session = saving.Session;
        var path = YamlPath.Parse("background[1]");
        session.Select([path]);
        var original = session.Theme!;
        var player = original.Assets.Video((VideoLayer)original.Spec.Background[1]);
        Assert.NotNull(player);
        using (session.RenderFrame(TimeSpan.FromSeconds(10))) { }
        var time = TimeSpan.FromSeconds(10.15);
        AssertVideoPixel(session, time, 150, 150, SKColors.Lime);
        var placement = new BackgroundPlacement(path, SKRect.Create(400, 200, 160, 80), 90);

        session.BeginBackgroundPreview(path);
        session.PreviewBackground(placement with { Bounds = SKRect.Create(400, 200, 200, 100), Rotate = 0 });
        AssertVideoPixel(session, time, 480, 280, SKColors.Lime);
        AssertVideoPixel(session, TimeSpan.FromSeconds(10.25), 480, 280, SKColors.Blue);
        // Resizing discards queued frames at the old size; the displayed frame keeps its animation time.
        session.PreviewBackground(placement);
        AssertVideoPixel(session, TimeSpan.FromSeconds(10.25), 480, 280, SKColors.Blue);
        Assert.Same(original, session.Theme);
        Assert.Equal(layout, session.Document.Text);
        saving.Advance(3);
        Assert.Equal(layout, saving.OnDisk);
        session.CancelPreview();
        Assert.Equal(layout, session.Document.Text);
        Assert.Equal(0, session.History.Count);
        AssertVideoPixel(session, TimeSpan.FromSeconds(10.25), 150, 150, SKColors.Blue);
        AssertVideoPixel(session, TimeSpan.FromSeconds(10.25), 480, 280, new SKColor(16, 16, 24));

        session.BeginBackgroundPreview(path);
        session.PreviewBackground(placement);
        session.CommitPreview();
        var changed = session.Document.Text;
        Assert.Same(player, session.Theme!.Assets.Video((VideoLayer)session.Theme.Spec.Background[1]));
        Assert.Equal(1, session.History.Count);
        Assert.True(session.Undo());
        Assert.Equal(layout, session.Document.Text);
        Assert.True(session.Redo());
        Assert.Equal(changed, session.Document.Text);
        Assert.True(saving.Autosaver.Flush(), saving.Autosaver.State.ToString());
        Assert.Equal(changed, saving.OnDisk);

        using var reopened = theme.Open();
        var video = Assert.IsType<VideoLayer>(reopened.Theme!.Spec.Background[1]);
        Assert.Equal(new SKPoint(400, 200), video.At);
        Assert.Equal(new SKSize(160, 80), video.Size);
        Assert.Equal(90, video.Rotate);
        Assert.Null(reopened.Theme.Spec.Background[0].At);
        Assert.Null(reopened.Theme.Spec.Background[0].Size);
        AssertVideoPixel(reopened, TimeSpan.Zero, 480, 280, SKColors.Red);
        AssertVideoPixel(reopened, TimeSpan.Zero, 480, 240, SKColors.Blue); // Widget stays above the clip.
        AssertVideoPixel(reopened, TimeSpan.Zero, 550, 240, new SKColor(16, 16, 24)); // Rotated clip boundary.
    }

    [Fact]
    public void Autosave_waits_for_background_commit()
    {
        using var saving = new Saving();
        saving.Session.BeginBackgroundPreview(Layer);
        saving.Session.PreviewBackground(new(Layer, SKRect.Create(100, 100, 200, 100), 30));
        saving.Advance(3);
        Assert.Equal(Saving.Layout, saving.OnDisk);
        saving.Session.CommitPreview();
        Assert.True(saving.Autosaver.Flush(), saving.Autosaver.State.ToString());
        Assert.Equal(saving.Session.Document.Text, saving.OnDisk);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Video_preview_keeps_the_loaded_player_and_animation_clock_through_updates_and_release(bool commit)
    {
        using var theme = TempTheme.With(Layout.Replace("fill: '#FF0000'", "video: rgb.gif, fit: stretch"));
        File.WriteAllBytes(Path.Combine(theme.Folder, "rgb.gif"), GifWriter.Write(16, 4, [SKColors.Red, SKColors.Lime, SKColors.Blue],
            GifFrame.Solid(SKRectI.Create(16, 4), 0, 10), GifFrame.Solid(SKRectI.Create(16, 4), 1, 10),
            GifFrame.Solid(SKRectI.Create(16, 4), 2, 10)));
        using var session = theme.Open();
        var original = session.Theme!;
        var layer = Assert.IsType<VideoLayer>(original.Spec.Background[0]);
        var player = original.Assets.Video(layer);
        Assert.NotNull(player);
        using (session.RenderFrame(TimeSpan.FromSeconds(10))) { }
        var time = TimeSpan.FromSeconds(10.15);
        AssertVideoPixel(session, time, 150, 150, SKColors.Lime);
        var loads = 0;
        session.LoadHook = _ => loads++;
        session.BeginBackgroundPreview(Layer);
        for (var i = 0; i < 10; i++)
        {
            session.PreviewBackground(new(Layer, SKRect.Create(100 + i, 100, 200, 100), i * 3));
            using var moving = session.RenderFrame(time)!;
            Frames.AssertNear(SKColors.Lime, Frames.PixelAt(moving, 200 + i, 150));
        }
        // Movement and rotation keep decoding against the session clock.
        time = TimeSpan.FromSeconds(10.25);
        AssertVideoPixel(session, time, 209, 150, SKColors.Blue);
        for (var i = 0; i < 20; i++)
        {
            session.PreviewBackground(new(Layer, SKRect.Create(400 + i, 200, 100 + 2 * i, 40), 90));
            using var image = session.RenderFrame(time)!;
            Frames.AssertNear(SKColors.Blue, Frames.PixelAt(image, 450 + 2 * i, 220));
            Frames.AssertNear(SKColors.Black, Frames.PixelAt(image, 150, 150));
            Assert.Equal(SKRectI.Create(400 + i, 200, 100 + 2 * i, 40), player.Destination);
            Assert.Same(original, session.Theme);
        }
        Assert.Equal(0, loads);
        // Resizing drops queued frames for the old size; the current frame stays at the same animation time.
        AssertVideoPixel(session, time, 488, 220, SKColors.Blue);
        if (commit) session.CommitPreview();
        else session.CancelPreview();
        Assert.Equal(commit ? 1 : 0, loads);
        Assert.Same(player, session.Theme!.Assets.Video((VideoLayer)session.Theme.Spec.Background[0]));
        AssertVideoPixel(session, time, commit ? 488 : 150, commit ? 220 : 150, SKColors.Blue);
        Assert.Equal(commit ? 1 : 0, session.History.Count);
    }

    static void AssertVideoPixel(EditorSession session, TimeSpan time, int x, int y, SKColor expected)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            using var image = session.RenderFrame(time)!;
            return Frames.Near(Frames.PixelAt(image, x, y), expected, 0);
        }, TimeSpan.FromSeconds(3)), $"Video did not reach {expected} at {time}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shader_preview_uses_the_loaded_effect_and_current_time_through_updates_and_release(bool commit)
    {
        using var theme = TempTheme.With(Layout.Replace("fill: '#FF0000'", "shader: s.sksl, scale: 1"));
        File.WriteAllText(Path.Combine(theme.Folder, "s.sksl"),
            "uniform float time; uniform float2 resolution; half4 main(float2 p) { return half4(time / 10, 0, p.x / resolution.x, 1); }");
        using var session = theme.Open();
        var original = session.Theme!;
        var effect = original.Assets.Shader((ShaderLayer)original.Spec.Background[0]);
        Assert.NotNull(effect);
        var loads = 0;
        session.LoadHook = _ => loads++;
        session.BeginBackgroundPreview(Layer);
        for (var i = 0; i < 20; i++)
        {
            session.PreviewBackground(new(Layer, SKRect.Create(400 + i, 200, 100 + 2 * i, 40), 90));
            using var image = session.RenderFrame(TimeSpan.FromSeconds(5))!;
            Frames.AssertNear(new SKColor(128, 0, 128), Frames.PixelAt(image, 450 + 2 * i, 220));
            Frames.AssertNear(SKColors.Black, Frames.PixelAt(image, 150, 150));
            Assert.Same(original, session.Theme);
        }
        Assert.Equal(0, loads);
        if (commit) session.CommitPreview();
        else session.CancelPreview();
        Assert.Equal(commit ? 1 : 0, loads);
        Assert.Same(effect, session.Theme!.Assets.Shader((ShaderLayer)session.Theme.Spec.Background[0]));
        using var restored = session.RenderFrame(TimeSpan.FromSeconds(8))!;
        Frames.AssertNear(new SKColor(204, 0, 128), Frames.PixelAt(restored, commit ? 488 : 200, commit ? 220 : 150));
    }

    [Fact]
    public void Fill_preview_draws_in_place_without_loading_or_mutating_the_theme_and_cancel_restores_it()
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        var original = session.Theme!;
        var renderer = session.Renderer;
        session.LoadHook = _ => throw new IOException("No loads during preview.");
        var changes = new List<SessionChanges>();
        session.Changed += (_, change) => changes.Add(change);
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(new(Layer, SKRect.Create(400, 200, 100, 40), 90));
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 450, 220));
        Frames.AssertNear(SKColors.Black, Frames.PixelAt(session, 150, 150));
        Assert.Equal(new SKPoint(100, 100), original.Spec.Background[0].At);
        Assert.Same(original, session.Theme);
        Assert.Same(renderer, session.Renderer);
        Assert.Equal(Layout, session.Document.Text);
        session.CancelPreview();
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 150, 150));
        Frames.AssertNear(SKColors.Black, Frames.PixelAt(session, 450, 220));
        Assert.Equal([SessionChanges.Preview, SessionChanges.Preview, SessionChanges.Preview], changes);
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void Preview_preserves_stack_order_and_unchanged_widgets()
    {
        using var theme = TempTheme.With(Layout + "  - { fill: '#00FF00', at: [400, 200], size: [20, 20] }\n" +
            "widgets:\n  - { type: shape, shape: rect, at: [440, 200], size: [20, 20], style: { fill: '#0000FF' } }\n");
        using var session = theme.Open();
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(new(Layer, SKRect.Create(400, 200, 100, 40), 0));
        Frames.AssertNear(SKColors.Lime, Frames.PixelAt(session, 410, 210));
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 430, 210));
        Frames.AssertNear(SKColors.Blue, Frames.PixelAt(session, 450, 210));
        Assert.Empty(session.PreviewPlacements);
    }

    [Fact]
    public void Failed_commit_clears_preview_and_restores_rendering_without_history()
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(new(Layer, SKRect.Create(400, 200, 100, 40), 0));
        session.LoadHook = _ => throw new IOException("Disk unavailable.");
        var changes = new List<SessionChanges>();
        session.Changed += (_, change) => changes.Add(change);
        Assert.Throws<IOException>(() => session.CommitPreview());
        Assert.False(session.IsPreviewing);
        Assert.Null(session.PreviewBackgroundPlacement);
        Assert.Equal(Layout, session.Document.Text);
        Assert.Equal(0, session.History.Count);
        Assert.Equal([SessionChanges.Preview], changes);
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 150, 150));
        Frames.AssertNear(SKColors.Black, Frames.PixelAt(session, 450, 220));
    }

    [Theory]
    [InlineData(0, 0, 0, 100, 0)]
    [InlineData(0, 0, 100, -1, 0)]
    [InlineData(0, 0, 8193, 100, 0)]
    [InlineData(0, 0, 0.998f, 100, 0)]
    [InlineData(0, 0, 100, 8192.002f, 0)]
    [InlineData(0, 0, 100, 8193, 0)]
    [InlineData(float.NaN, 0, 100, 100, 0)]
    [InlineData(0, float.PositiveInfinity, 100, 100, 0)]
    [InlineData(0, 0, float.PositiveInfinity, 100, 0)]
    [InlineData(0, 0, 100, 100, float.NaN)]
    [InlineData(0, 0, 100, 100, -361)]
    [InlineData(0, 0, 100, 100, 361)]
    public void Invalid_placements_are_rejected_without_changing_the_preview(float x, float y, float w, float h, float rotate)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        session.BeginBackgroundPreview(Layer);
        var before = session.PreviewBackgroundPlacement;
        Assert.Throws<ArgumentException>(() => session.PreviewBackground(new(Layer, SKRect.Create(x, y, w, h), rotate)));
        Assert.Equal(before, session.PreviewBackgroundPlacement);
        session.CommitPreview();
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void Only_the_active_layer_can_be_previewed_and_disposed_sessions_refuse_it()
    {
        using var theme = TempTheme.With(Layout + "  - { fill: '#000000' }\n");
        using var session = theme.Open();
        var placement = new BackgroundPlacement(Layer, SKRect.Create(0, 0, 10, 10), 0);
        Assert.Throws<InvalidOperationException>(() => session.PreviewBackground(placement));
        Assert.Throws<ArgumentException>(() => session.BeginBackgroundPreview(YamlPath.Parse("background[9]")));
        session.BeginBackgroundPreview(Layer);
        Assert.Throws<ArgumentException>(() => session.PreviewBackground(placement with { Layer = YamlPath.Parse("background[1]") }));
        session.Dispose();
        Assert.False(session.IsPreviewing);
        Assert.Throws<ObjectDisposedException>(() => session.BeginBackgroundPreview(Layer));
        Assert.Throws<ObjectDisposedException>(() => session.PreviewBackground(placement));
    }

    [Theory]
    [InlineData(0, 200, "Move")]
    [InlineData(0, 300, "Resize")]
    [InlineData(30, 300, "Rotate")]
    public void Commit_uses_widget_label_precedence(float rotate, float width, string label)
    {
        using var theme = TempTheme.With(Layout);
        using var session = theme.Open();
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(new(Layer, SKRect.Create(200, 200, width, 100), rotate));
        session.CommitPreview();
        Assert.Equal(label, session.History.NextUndo!.Label);
        Assert.Equal(1, session.History.Count);
    }

    [Fact]
    public void Return_to_origin_restores_implicit_geometry_in_copies_and_writes_no_step()
    {
        using var theme = TempTheme.With("canvas: { orientation: landscape }\nbackground:\n  - { fill: '#FF0000' }\n");
        using var session = theme.Open();
        var original = BackgroundGeometry.Of(session).Find(Layer)!;
        // Inspect the renderer input too: an explicit default box can change legacy image/video fitting.
        var preview = new BackgroundDragPreview(original);
        var placement = new BackgroundPlacement(Layer, original.Bounds, original.Rotate);
        preview.Place(placement with { Bounds = SKRect.Create(10, 20, original.Bounds.Width, original.Bounds.Height) });
        Assert.Null(preview.Background(session.Theme!.Spec.Background)[0].Size);
        preview.Place(placement with { Bounds = SKRect.Create(100, 40) });
        Assert.Null(preview.Background(session.Theme.Spec.Background)[0].At);
        preview.Place(placement with { Bounds = SKRect.Create(400, 200, 100, 40) });
        var moved = preview.Background(session.Theme!.Spec.Background);
        Assert.NotNull(moved[0].At);
        Assert.NotNull(moved[0].Size);
        preview.Place(placement);
        var restored = preview.Background(session.Theme.Spec.Background);
        Assert.Null(restored[0].At);
        Assert.Null(restored[0].Size);
        session.BeginBackgroundPreview(Layer);
        session.PreviewBackground(placement with { Bounds = SKRect.Create(400, 200, 100, 40) });
        session.PreviewBackground(placement);
        session.CommitPreview();
        Assert.Equal(theme.Text, session.Document.Text);
        Assert.Equal(0, session.History.Count);
    }

    [Fact]
    public void Equal_layers_remain_distinct_and_only_the_active_index_is_copied()
    {
        using var theme = TempTheme.With(Layout + "  - { fill: '#FF0000', at: [100, 100], size: [200, 100] }\n");
        using var session = theme.Open();
        var second = YamlPath.Parse("background[1]");
        var original = BackgroundGeometry.Of(session).Find(second)!;
        var preview = new BackgroundDragPreview(original);
        preview.Place(new(second, SKRect.Create(400, 200, 100, 40), 0));
        var copied = preview.Background(session.Theme!.Spec.Background);
        Assert.Same(session.Theme.Spec.Background[0], copied[0]);
        Assert.NotSame(original.Spec, copied[1]);
        Assert.Equal(original.Spec with { At = new SKPoint(400, 200), Size = new SKSize(100, 40) }, copied[1]);
        session.BeginBackgroundPreview(second);
        session.PreviewBackground(new(second, SKRect.Create(400, 200, 100, 40), 0));
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 150, 150));
        Frames.AssertNear(SKColors.Red, Frames.PixelAt(session, 450, 220));
    }
}
