using Marquee.Core.Themes;
using Marquee.Editor.Start;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class StartScreenTests
{
    [Theory]
    [InlineData("landscape")]
    [InlineData("portrait")]
    public void Bom_theme_tile_renders_like_the_same_theme_without_bom(string orientation) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, "orientation: " + orientation + "\n");
        var folder = environment.AddTheme("start-blank", installed: true);
        using var plain = new StartViewModel(environment.Environment);
        var expected = GalleryPlaybackTests.Pixels(Assert.Single(plain.Tiles).Bitmap!);
        var path = Path.Combine(folder, "layout.yaml");
        var bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFF" + TestEnvironment.Layout);
        File.WriteAllBytes(path, bytes);

        using var bom = new StartViewModel(environment.Environment);

        Assert.Equal(expected, GalleryPlaybackTests.Pixels(Assert.Single(bom.Tiles).Bitmap!));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    });

    [Fact]
    public void Import_preserves_package_orientation_and_ignores_reentrant_requests() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, "orientation: portrait\n");
        var source = Path.Combine(environment.Root, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "layout.yaml"), TestEnvironment.Layout);
        var archive = Path.Combine(environment.Root, "incoming.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(source, archive);
        environment.Dialogs.ThemeImportFile = archive;
        environment.AddTheme("incoming"); // Force the naming prompt, where the reentrant/disposal checks run.
        using var start = new StartViewModel(environment.Environment);
        StartView? view = null;
        environment.Dialogs.ThemeImportNameHandler = (_, _, _) =>
        {
            Assert.True(start.IsImporting);
            Assert.False(start.CanImport);
            Assert.False(start.ImportThemeAsync().GetAwaiter().GetResult());
            Assert.False(start.Choose(start.Choices[0]));
            Assert.False(start.OpenYours());
            view = new StartView(start);
            var closing = new System.ComponentModel.CancelEventArgs();
            typeof(StartView).GetMethod("OnClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(view, [closing]);
            Assert.True(closing.Cancel);
            return new("Imported", false);
        };
        var task = start.ImportThemeAsync();
        try
        {
            Assert.True(Sta.PumpUntil(() => task.IsCompleted));
            Assert.True(task.GetAwaiter().GetResult());
        }
        finally { view?.Close(); }
        using var imported = ThemeLoader.Load(start.ChosenFolder!);
        Assert.Equal(ThemeOrientation.Landscape, imported.Spec.Canvas.Orientation);
        Assert.Equal("orientation: portrait\n", File.ReadAllText(environment.ConfigFile));
        Assert.Equal(1, environment.Dialogs.ThemeImportPickerCalls);
        Assert.False(start.IsImporting);
        Assert.False(start.CanImport); // Closing the view disposes its model.
    });

    [Fact]
    public void Portrait_start_screen_keeps_import_button_inside_the_window() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, "orientation: portrait\n");
        environment.AddTheme("start-blank", installed: true);
        using var model = new StartViewModel(environment.Environment);
        var window = new StartView(model)
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            Sta.Pump();
            var panel = Assert.IsType<System.Windows.Controls.StackPanel>(window.Content);
            var button = Assert.Single(panel.Children.OfType<System.Windows.Controls.Button>(),
                item => Equals(item.Content, Marquee.Editor.Resources.Strings.StartImport));
            Assert.True(button.TranslatePoint(new System.Windows.Point(0, button.ActualHeight), window).Y < window.ActualHeight - 16,
                "Import must be reachable below the portrait previews without being clipped.");
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Disposed_start_screen_rejects_choices_and_import_without_dialogs() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var start = new StartViewModel(environment.Environment);
        start.Dispose();
        Assert.False(start.CanImport);
        Assert.False(start.ImportThemeAsync().GetAwaiter().GetResult());
        Assert.False(start.Choose(start.Choices[0]));
        Assert.False(start.OpenYours());
        Assert.Equal(0, environment.Dialogs.ThemeImportPickerCalls);
        Assert.Empty(environment.Dialogs.CopyQuestions);
        Assert.Null(start.ChosenFolder);
    });

    [Fact]
    public void Disposal_during_import_does_not_choose_a_folder_when_the_flow_finishes() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var source = Path.Combine(environment.Root, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "layout.yaml"), TestEnvironment.Layout);
        var archive = Path.Combine(environment.Root, "incoming.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(source, archive);
        environment.Dialogs.ThemeImportFile = archive;
        environment.AddTheme("incoming"); // Force the naming prompt, where the reentrant/disposal checks run.
        using var start = new StartViewModel(environment.Environment);
        environment.Dialogs.ThemeImportNameHandler = (_, _, _) =>
        {
            start.Dispose();
            return new("Imported", false);
        };
        var task = start.ImportThemeAsync();
        Assert.True(Sta.PumpUntil(() => task.IsCompleted));
        Assert.False(task.GetAwaiter().GetResult());
        Assert.Null(start.ChosenFolder);
        Assert.False(start.IsImporting);
        Assert.False(start.CanImport);
    });

    [Fact]
    public void Import_cancel_and_failure_preserve_choice_and_reset_busy_state() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.AddTheme("start-blank", installed: true);
        environment.Dialogs.CopyNameAnswer = "existing";
        using var start = new StartViewModel(environment.Environment);
        Assert.True(start.Choose(start.Choices[0]));
        var existing = start.ChosenFolder;
        var cancel = start.ImportThemeAsync();
        Assert.True(Sta.PumpUntil(() => cancel.IsCompleted));
        Assert.False(cancel.GetAwaiter().GetResult());
        Assert.Equal(existing, start.ChosenFolder);
        environment.Dialogs.ThemeImportFile = Path.Combine(environment.Root, "missing.zip");
        var failure = start.ImportThemeAsync();
        Assert.True(Sta.PumpUntil(() => failure.IsCompleted));
        Assert.False(failure.GetAwaiter().GetResult());
        Assert.Equal(existing, start.ChosenFolder);
        Assert.False(start.IsImporting);
        Assert.True(start.CanImport);
    });

    [Fact]
    public void Monitor_preview_draws_a_trace_when_sensors_have_no_history() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.AddExample("start-monitor", installed: true);
        using var start = new StartViewModel(environment.Environment);
        var bitmap = Assert.Single(start.Tiles).Bitmap!;
        var pixels = GalleryPlaybackTests.Pixels(bitmap);
        // Interior of the Load graph at [780, 130], size [320, 140], on the 1920 x 480 canvas.
        var trace = 0;
        for (var y = 19; y < 36; y++)
            for (var x = 109; x < 150; x++)
            {
                var p = pixels[y * bitmap.PixelWidth + x];
                // The 2px stroke is subpixel at thumbnail size: antialiasing blends cyan with the track.
                if (((p >> 16) & 255) < 100 && ((p >> 8) & 255) > 120 && (p & 255) > 120) trace++;
            }
        Assert.True(trace > 10, "The monitor's graph must contain cyan trace pixels, not just its dark track.");
    });

    [Theory]
    [InlineData("landscape", ThemeOrientation.Landscape)]
    [InlineData("portrait", ThemeOrientation.Portrait)]
    public void Choosing_gaming_copies_the_named_theme_in_the_screens_orientation(string orientation, ThemeOrientation expected) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.AddExample("start-gaming", installed: true);
        File.WriteAllText(environment.ConfigFile, "orientation: " + orientation + "\n");
        using var start = new StartViewModel(environment.Environment);
        var folder = start.Create("start-gaming", "My game screen");
        using var editor = new OpenEditor(environment, folder);
        Assert.Equal("My game screen", editor.Model.ThemeName);
        Assert.Equal(expected, editor.Session.Theme!.Spec.Canvas.Orientation);
        Assert.Equal(3, editor.Session.Widgets.Count);
        Assert.Empty(editor.Session.Theme.Warnings);
        Assert.StartsWith(environment.UserThemes, folder);
        using var original = ThemeLoader.Load(Path.Combine(environment.InstalledThemes, "start-gaming"));
        Assert.Equal(ThemeOrientation.Landscape, original.Spec.Canvas.Orientation);
    });
}
