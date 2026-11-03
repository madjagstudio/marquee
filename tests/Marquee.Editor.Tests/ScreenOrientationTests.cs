using System.Windows.Input;
using System.Windows;
using Marquee.Editor.Resources;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class ScreenOrientationTests
{
    [Fact]
    public void The_real_screen_switch_dialog_defaults_to_no() =>
        Assert.Equal(MessageBoxResult.No, MessageBoxDialogs.SwitchScreenOrientationDefault);

    [Theory]
    [InlineData("landscape", "portrait", "vertically", "portrait-flipped")]
    [InlineData("portrait", "landscape", "horizontally", "landscape-flipped")]
    public void Existing_mismatch_is_visible_without_prompt_and_refreshes(
        string screen, string theme, string mount, string matching) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        if (screen == "portrait") File.WriteAllText(environment.ConfigFile, "orientation: portrait\n");
        using var editor = new OpenEditor(environment, environment.AddTheme("mine",
            $"canvas: {{ orientation: {theme} }}\nwidgets: []\n"));
        var properties = editor.Model.Properties;
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.Equal($"This theme is {theme}, but your screen is set up as {screen}, so it will show small. Change the screen setting only if the screen is mounted {mount}.",
            properties.ScreenOrientationNote);
        Assert.True(properties.SwitchScreenOrientationCommand!.CanExecute(null));
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        if (screen == "landscape") Assert.False(File.Exists(environment.ConfigFile));

        File.WriteAllText(environment.ConfigFile, $"orientation: {matching}\n");
        editor.Model.RefreshScreen();

        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        Assert.False(properties.SwitchScreenOrientationCommand.CanExecute(null));
        properties.SwitchScreenOrientationCommand.Execute(null);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal($"orientation: {matching}\n", File.ReadAllText(environment.ConfigFile));
    });

    [Theory]
    [InlineData("landscape", "portrait", false)]
    [InlineData("portrait", "landscape", false)]
    [InlineData("landscape", "portrait", true)]
    [InlineData("portrait", "landscape", true)]
    public void Note_button_requires_consent_and_changes_only_config_even_for_read_only_themes(
        string screen, string theme, bool readOnly) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var config = $"# mounting\r\norientation: '{screen}' # keep\r\ntheme: other\r\nring: off\r\n";
        File.WriteAllText(environment.ConfigFile, config);
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, environment.AddTheme("mine",
            $"canvas: {{ orientation: {theme} }}\nwidgets: []\n", installed: readOnly));
        var before = editor.Session.Document.Text;
        var properties = editor.Model.Properties;
        var note = properties.ScreenOrientationNote;
        Assert.NotEmpty(note);
        Assert.Equal(!readOnly, properties.CanEdit);
        Assert.True(properties.SwitchScreenOrientationCommand!.CanExecute(null));

        properties.SwitchScreenOrientationCommand.Execute(null); // No by default.

        Assert.Equal((screen, theme), Assert.Single(environment.Dialogs.SwitchScreenQuestions));
        Assert.Equal(config, File.ReadAllText(environment.ConfigFile));
        Assert.Equal(before, editor.Session.Document.Text);
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.Equal(note, properties.ScreenOrientationNote);
        Assert.True(properties.SwitchScreenOrientationCommand.CanExecute(null));

        environment.Dialogs.SwitchScreenAnswer = true;
        properties.SwitchScreenOrientationCommand.Execute(null);

        Assert.Equal(new[] { (screen, theme), (screen, theme) }, environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(config.Replace($"'{screen}'", $"'{theme}'"), File.ReadAllText(environment.ConfigFile));
        Assert.Equal(before, editor.Session.Document.Text);
        Assert.Equal(0, editor.Session.History.Count);
        Assert.Equal($"Screen setting changed to {theme}.", editor.Model.Message);
        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        Assert.False(properties.SwitchScreenOrientationCommand.CanExecute(null));
    });

    [Theory]
    [InlineData("orientation: [unclosed\n")]
    [InlineData("orientation: sideways\n")]
    [InlineData("orientation: portrait\nring: invalid\n")]
    public void Invalid_config_never_offers_a_switch_and_recovers_after_repair(string config) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, config);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = true;
        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");
        var properties = editor.Model.Properties;
        Assert.False(editor.Model.ScreenMismatch);
        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        Assert.False(properties.SwitchScreenOrientationCommand!.CanExecute(null));
        properties.SwitchScreenOrientationCommand.Execute(null);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(config, File.ReadAllText(environment.ConfigFile));
        Assert.Contains("orientation: portrait", editor.Session.Document.Text);

        File.WriteAllText(environment.ConfigFile, "orientation: landscape\n");
        editor.Model.RefreshScreen();
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.True(properties.SwitchScreenOrientationCommand.CanExecute(null));
    });

    [Theory]
    [InlineData("widgets: [unclosed\n")]
    [InlineData("canvas: { orientation: sideways }\nwidgets: []\n")]
    public void Paused_or_broken_theme_hides_the_stale_switch_until_repaired(string broken) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string layout = "canvas: { orientation: portrait }\nwidgets: []\n";
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", layout));
        var properties = editor.Model.Properties;
        Assert.True(properties.HasScreenOrientationMismatch);
        File.WriteAllText(editor.Session.LayoutPath, broken);
        Assert.True(Sta.PumpUntil(() => editor.Session.IsPaused));
        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        Assert.False(properties.SwitchScreenOrientationCommand!.CanExecute(null));
        properties.SwitchScreenOrientationCommand.Execute(null);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.False(File.Exists(environment.ConfigFile));

        File.WriteAllText(editor.Session.LayoutPath, layout);
        Assert.True(Sta.PumpUntil(() => !editor.Session.IsPaused));
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.True(properties.SwitchScreenOrientationCommand.CanExecute(null));
    });

    [Fact]
    public void Note_tracks_undo_redo_without_extra_questions_or_config_writes() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        var properties = editor.Model.Properties;
        Assert.False(properties.HasScreenOrientationMismatch);

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        var note = properties.ScreenOrientationNote;
        Assert.NotEmpty(note);
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.Single(environment.Dialogs.SwitchScreenQuestions);
        editor.Model.KeyDown(Key.Z, ModifierKeys.Control);
        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        editor.Model.KeyDown(Key.Y, ModifierKeys.Control);
        Assert.True(properties.HasScreenOrientationMismatch);
        Assert.Equal(note, properties.ScreenOrientationNote);
        Assert.Single(environment.Dialogs.SwitchScreenQuestions);
        Assert.False(File.Exists(environment.ConfigFile));
    });

    [Fact]
    public void Note_is_hidden_for_widgets_layers_styles_and_a_detached_theme() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var layout = TestEnvironment.Layout.Replace("orientation: landscape", "orientation: portrait")
            + "styles: { accent: { fill: '#ff0000' } }\n";
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", layout));
        var properties = editor.Model.Properties;
        Assert.True(properties.HasScreenOrientationMismatch);
        foreach (var select in new Action[]
        {
            () => editor.Session.Select([OpenEditor.P("widgets[0]")]),
            () => editor.Model.Layers.SelectBackground(0),
            () => editor.Model.Styles.Select("accent"),
        })
        {
            select();
            Assert.False(properties.HasScreenOrientationMismatch);
            Assert.Equal("", properties.ScreenOrientationNote);
            Assert.False(properties.SwitchScreenOrientationCommand!.CanExecute(null));
            editor.Session.Select([]);
            Assert.True(properties.HasScreenOrientationMismatch);
        }
        properties.Detach();
        Assert.False(properties.HasScreenOrientationMismatch);
        Assert.Equal("", properties.ScreenOrientationNote);
        Assert.False(properties.SwitchScreenOrientationCommand!.CanExecute(null));
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.False(File.Exists(environment.ConfigFile));
    });

    [Fact]
    public void Opening_another_theme_updates_the_note_without_prompting() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("tall",
            "canvas: { orientation: portrait }\nwidgets: []\n"));
        var wide = environment.AddTheme("wide");
        Assert.Contains("mounted vertically", editor.Model.Properties.ScreenOrientationNote);
        File.WriteAllText(environment.ConfigFile, "orientation: portrait\n");

        editor.Model.OpenTheme(wide);

        Assert.Equal("wide", editor.Model.ThemeName);
        Assert.True(editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.Equal("This theme is landscape, but your screen is set up as portrait, so it will show small. Change the screen setting only if the screen is mounted horizontally.",
            editor.Model.Properties.ScreenOrientationNote);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal("orientation: portrait\n", File.ReadAllText(environment.ConfigFile));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Screen_changes_only_after_yes(bool yes) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string before = "# mounting\r\norientation: landscape # keep\r\ntheme: other\r\nring: off\r\n";
        File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = yes;

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        Assert.Equal(new[] { ("landscape", "portrait") }, environment.Dialogs.SwitchScreenQuestions);
        Assert.Contains("orientation: portrait", editor.Session.Document.Text);
        Assert.Equal(yes ? before.Replace("orientation: landscape", "orientation: portrait") : before,
            File.ReadAllText(environment.ConfigFile));
        Assert.Equal(!yes, editor.Model.ScreenMismatch);
        Assert.Equal(!yes, editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.Equal(!yes, editor.Model.Properties.SwitchScreenOrientationCommand!.CanExecute(null));
        if (yes) Assert.Equal($"Screen setting changed to {(editor.Session.Theme!.Spec.Canvas.Orientation == Marquee.Core.Themes.ThemeOrientation.Portrait ? "portrait" : "landscape")}.", editor.Model.Message);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Landscape_offer_preserves_quoted_orientation_and_other_config(bool yes) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string before = "# mounting\r\norientation: 'portrait' # keep\r\ntheme: \"other\"\r\nring: off\r\n";
        File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine",
            TestEnvironment.Layout.Replace("orientation: landscape", "orientation: portrait")));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = yes;

        editor.Model.Properties.SetChoice("canvas.orientation", "landscape");

        Assert.Equal(new[] { ("portrait", "landscape") }, environment.Dialogs.SwitchScreenQuestions);
        Assert.Contains("orientation: landscape", editor.Session.Document.Text);
        Assert.Equal(yes ? before.Replace("'portrait'", "'landscape'") : before,
            File.ReadAllText(environment.ConfigFile));
        Assert.Equal(!yes, editor.Model.ScreenMismatch);
        Assert.Equal(!yes, editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.Equal(!yes, editor.Model.Properties.SwitchScreenOrientationCommand!.CanExecute(null));
        if (yes) Assert.Equal($"Screen setting changed to {(editor.Session.Theme!.Spec.Canvas.Orientation == Marquee.Core.Themes.ThemeOrientation.Portrait ? "portrait" : "landscape")}.", editor.Model.Message);
    });

    [Theory]
    [InlineData("portrait-flipped", "portrait", "landscape")]
    [InlineData("landscape-flipped", "landscape", "portrait")]
    public void Flipped_mounts_match_by_shape_and_yes_selects_the_ordinary_orientation(
        string screen, string matching, string opposite) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var before = $"orientation: {screen}\n";
        File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine",
            TestEnvironment.Layout.Replace("orientation: landscape", $"orientation: {opposite}")));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = true;
        Assert.True(editor.Model.ScreenMismatch);
        Assert.Equal($"This theme is {opposite}, but your screen is set up as {screen}, so it will show small. Change the screen setting only if the screen is mounted {(opposite == "portrait" ? "vertically" : "horizontally")}.",
            editor.Model.Properties.ScreenOrientationNote);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);

        editor.Model.Properties.SetChoice("canvas.orientation", matching);

        Assert.False(editor.Model.ScreenMismatch);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(before, File.ReadAllText(environment.ConfigFile));

        editor.Model.Properties.SetChoice("canvas.orientation", opposite);

        Assert.Equal(new[] { (screen, opposite) }, environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal($"orientation: {opposite}\n", File.ReadAllText(environment.ConfigFile));
        Assert.False(editor.Model.ScreenMismatch);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Missing_orientation_defaults_to_landscape_and_writes_only_after_yes(bool fileExists, bool yes) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string before = "# settings\r\ntheme: other\r\nring: off\r\n";
        if (fileExists) File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = yes;

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        Assert.Equal(new[] { ("landscape", "portrait") }, environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(fileExists || yes, File.Exists(environment.ConfigFile));
        if (fileExists || yes)
            Assert.Equal((fileExists ? before : "") + (yes ? "orientation: portrait\r\n" : ""),
                File.ReadAllText(environment.ConfigFile));
        Assert.Equal(!yes, editor.Model.ScreenMismatch);
        Assert.Equal(!yes, editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.Equal(!yes, editor.Model.Properties.SwitchScreenOrientationCommand!.CanExecute(null));
        if (yes) Assert.Equal($"Screen setting changed to {(editor.Session.Theme!.Spec.Canvas.Orientation == Marquee.Core.Themes.ThemeOrientation.Portrait ? "portrait" : "landscape")}.", editor.Model.Message);
    });

    [Fact]
    public void Cancelling_rearrangement_keeps_theme_and_config_unchanged() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string config = "orientation: landscape\n";
        File.WriteAllText(environment.ConfigFile, config);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = null;
        environment.Dialogs.SwitchScreenAnswer = true;
        var before = editor.Session.Document.Text;

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        Assert.Single(environment.Dialogs.RearrangeQuestions);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(before, editor.Session.Document.Text);
        Assert.Equal(config, File.ReadAllText(environment.ConfigFile));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejected_edits_do_not_offer_a_screen_switch(bool readOnly) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string config = "orientation: landscape\n";
        File.WriteAllText(environment.ConfigFile, config);
        var folder = environment.AddTheme("mine", installed: readOnly);
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, folder);
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = true;
        if (!readOnly)
        {
            File.WriteAllText(Path.Combine(folder, "layout.yaml"), "widgets: [unclosed\n");
            Assert.True(Sta.PumpUntil(() => editor.Session.IsPaused));
        }
        Assert.False(editor.Model.Properties.CanEdit);
        var before = editor.Session.Document.Text;

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(before, editor.Session.Document.Text);
        Assert.Equal(config, File.ReadAllText(environment.ConfigFile));
    });

    [Fact]
    public void Reselecting_the_current_orientation_does_not_offer_even_with_a_mismatch() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string config = "orientation: portrait\n";
        File.WriteAllText(environment.ConfigFile, config);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = true;
        var before = editor.Session.Document.Text;

        editor.Model.Properties.SetChoice("canvas.orientation", "landscape");

        Assert.True(editor.Model.ScreenMismatch);
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(before, editor.Session.Document.Text);
        Assert.Equal(config, File.ReadAllText(environment.ConfigFile));
    });

    [Fact]
    public void Undo_and_redo_change_only_the_theme_and_refresh_the_mismatch() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, "orientation: landscape\n");
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        environment.Dialogs.SwitchScreenAnswer = true;
        var before = editor.Session.Document.Text;
        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");
        var after = editor.Session.Document.Text;
        Assert.False(editor.Model.ScreenMismatch);

        editor.Model.KeyDown(Key.Z, ModifierKeys.Control);

        Assert.Equal(before, editor.Session.Document.Text);
        Assert.True(editor.Model.ScreenMismatch);
        Assert.Single(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal("orientation: portrait\n", File.ReadAllText(environment.ConfigFile));

        editor.Model.KeyDown(Key.Y, ModifierKeys.Control);

        Assert.Equal(after, editor.Session.Document.Text);
        Assert.False(editor.Model.ScreenMismatch);
        Assert.Single(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal("orientation: portrait\n", File.ReadAllText(environment.ConfigFile));
    });

    [Fact]
    public void Unreadable_config_does_not_offer_a_switch() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string before = "orientation: landscape\n";
        File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        using (var held = new FileStream(environment.ConfigFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            editor.Model.Properties.SetChoice("canvas.orientation", "portrait");
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.False(editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.False(editor.Model.Properties.SwitchScreenOrientationCommand!.CanExecute(null));
        Assert.Equal(before, File.ReadAllText(environment.ConfigFile));
        Assert.Contains("orientation: portrait", editor.Session.Document.Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failed_switch_reports_the_error_without_replacing_an_existing_warning(bool button) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        const string before = "orientation: landscape\n";
        File.WriteAllText(environment.ConfigFile, before);
        using var editor = new OpenEditor(environment, environment.AddTheme("wide",
            "canvas: { orientation: landscape }\nwidgets:\n  - { type: shape, shape: rect, at: [0, 0], size: [600, 100] }\n"));
        environment.Dialogs.RearrangeAnswer = true;
        FileStream? held = null;
        environment.Dialogs.BeforeSwitchScreenAnswer = () =>
            held = new FileStream(environment.ConfigFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        environment.Dialogs.SwitchScreenAnswer = true;
        try
        {
            if (button)
            {
                environment.Dialogs.SwitchScreenAnswer = false;
                environment.Dialogs.BeforeSwitchScreenAnswer = null;
                editor.Model.Properties.SetChoice("canvas.orientation", "portrait");
                environment.Dialogs.SwitchScreenAnswer = true;
                environment.Dialogs.BeforeSwitchScreenAnswer = () =>
                    held = new FileStream(environment.ConfigFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                editor.Model.Properties.SwitchScreenOrientationCommand!.Execute(null);
            }
            else editor.Model.Properties.SetChoice("canvas.orientation", "portrait");
        }
        finally { held?.Dispose(); }
        Assert.Equal(before, File.ReadAllText(environment.ConfigFile));
        Assert.Contains("orientation: portrait", editor.Session.Document.Text);
        Assert.Equal(Strings.PartlyOffCanvas(1), editor.Model.Message);
        Assert.StartsWith(Strings.SwitchScreenOrientationFailed(""), Assert.Single(environment.Dialogs.Errors));
        Assert.True(editor.Model.Properties.HasScreenOrientationMismatch);
        Assert.True(editor.Model.Properties.SwitchScreenOrientationCommand!.CanExecute(null));
    });

    [Theory]
    [InlineData("portrait", "landscape", true)]
    [InlineData("landscape", "portrait", false)]
    public void The_offer_reads_current_config_after_opening(string initialScreen, string currentScreen, bool asks) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        File.WriteAllText(environment.ConfigFile, $"orientation: {initialScreen}\n");
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        environment.Dialogs.RearrangeAnswer = false;
        Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        var current = $"orientation: {currentScreen}\n";
        File.WriteAllText(environment.ConfigFile, current);

        editor.Model.Properties.SetChoice("canvas.orientation", "portrait");

        if (asks) Assert.Equal(("landscape", "portrait"), Assert.Single(environment.Dialogs.SwitchScreenQuestions));
        else Assert.Empty(environment.Dialogs.SwitchScreenQuestions);
        Assert.Equal(current, File.ReadAllText(environment.ConfigFile));
        Assert.Equal(asks, editor.Model.ScreenMismatch);
    });
}
