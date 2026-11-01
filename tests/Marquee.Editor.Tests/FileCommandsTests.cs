using Marquee.Core.Themes;
using System.IO.Compression;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Session;
using Marquee.Editor.Dialogs;
using Marquee.Editor.Model;
using Marquee.Editor.Resources;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

/// The toolbar's file commands: add an image or video from a file, clean up unused files (deleting only those ticked),
/// and "New from an example" under a name the user gives.
public class FileCommandsTests
{
    static void Finish(Task task)
    {
        Assert.True(Sta.PumpUntil(() => task.IsCompleted));
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void Export_is_in_the_theme_menu_and_cancel_changes_nothing() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine");
        using var editor = new OpenEditor(environment, folder);
        var choice = Assert.Single(editor.Model.ThemeActions(), item => item.Label == Strings.ExportThemeMenu);
        Assert.Same(editor.Model.ExportThemeCommand, choice.Command);
        Assert.True(choice.Command.CanExecute(null));
        var before = Directory.GetFiles(environment.Root, "*", SearchOption.AllDirectories).Order().ToArray();
        Finish(editor.Model.ExportThemeAsync());
        Assert.Equal(["mine.zip"], environment.Dialogs.ExportSuggestions);
        Assert.Equal(before, Directory.GetFiles(environment.Root, "*", SearchOption.AllDirectories).Order());
        Assert.Empty(environment.Dialogs.ThemeReports);
        Assert.Null(editor.Model.Message);
        Assert.True(choice.Command.CanExecute(null));
    });

    [Fact]
    public void Export_uses_unsaved_text_keeps_unused_assets_and_does_not_save_or_edit_history() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment(new FakeClock());
        var folder = environment.AddTheme("mine");
        TestEnvironment.WritePng(Path.Combine(folder, "unused.png"));
        var output = Path.Combine(environment.Root, "mine.zip");
        environment.Dialogs.ThemeExportAnswer = output;
        using var editor = new OpenEditor(environment, folder);
        editor.Session.Select([OpenEditor.P("widgets[1]")]);
        editor.Model.KeyDown(System.Windows.Input.Key.Right, System.Windows.Input.ModifierKeys.None);
        var current = editor.Session.Document.Text;
        var history = editor.Session.History.Count;
        Assert.NotEqual(TestEnvironment.Layout, current);
        Finish(editor.Model.ExportThemeAsync());
        using var archive = ZipFile.OpenRead(output);
        using var reader = new StreamReader(Assert.Single(archive.Entries).Open());
        Assert.Equal(current, reader.ReadToEnd());
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(Path.Combine(folder, "layout.yaml")));
        Assert.True(File.Exists(Path.Combine(folder, "unused.png")));
        Assert.Equal(history, editor.Session.History.Count);
        Assert.Empty(environment.Dialogs.UnusedOffered);
        Assert.Equal(Strings.ThemeExportSucceeded(output), editor.Model.Message);
        Assert.Empty(environment.Dialogs.Errors);
    });

    [Theory]
    [InlineData("readonly")]
    [InlineData("paused")]
    [InlineData("closed")]
    public void Export_is_disabled_and_guarded_when_editing_is_unavailable(string state) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        var folder = environment.AddTheme("mine", installed: state == "readonly");
        using var editor = new OpenEditor(environment, folder);
        if (state == "paused")
        {
            File.WriteAllText(Path.Combine(folder, "layout.yaml"), "canvas: [\n");
            Assert.True(Sta.PumpUntil(() => editor.Session.IsPaused));
        }
        if (state == "closed") editor.Model.Dispose();
        Assert.False(editor.Model.ExportThemeCommand.CanExecute(null));
        Finish(editor.Model.ExportThemeAsync());
        Assert.Empty(environment.Dialogs.ExportSuggestions);
    });

    [Fact]
    public void Invalid_export_shows_every_issue_and_preserves_old_output() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine", Layout + "background:\n  - image: images/background.png\n");
        TestEnvironment.WritePng(Path.Combine(folder, "images", "used.png"));
        TestEnvironment.WritePng(Path.Combine(folder, "images", "background.png"));
        using var editor = new OpenEditor(environment, folder);
        // The live session has already loaded the asset. Export must validate its own snapshot again.
        File.Delete(Path.Combine(folder, "images", "used.png"));
        File.Delete(Path.Combine(folder, "images", "background.png"));
        environment.Dialogs.ThemeExportAnswer = Path.Combine(environment.Root, "old.zip");
        File.WriteAllText(environment.Dialogs.ThemeExportAnswer, "old bytes");
        Finish(editor.Model.ExportThemeAsync());
        var report = Assert.Single(environment.Dialogs.ThemeReports);
        Assert.Equal(2, report.Errors);
        Assert.Contains(report.Issues, issue => issue.File == "images/used.png");
        Assert.Contains(report.Issues, issue => issue.File == "images/background.png");
        Assert.Equal("old bytes", File.ReadAllText(environment.Dialogs.ThemeExportAnswer));
        Assert.Equal(Strings.ThemeExportFailed, editor.Model.Message);
        Assert.True(editor.Model.ExportThemeCommand.CanExecute(null));
    });

    [Fact]
    public void Report_dialog_keeps_all_messages_severities_files_and_lines() => Sta.Run(() =>
    {
        var report = new ThemeReport("mine", null,
            Enumerable.Range(0, 80).Select(i => new ThemeIssue(i % 2 == 0 ? IssueSeverity.Error : IssueSeverity.Warning,
                $"images/file{i}.png", i, $"original diagnostic {i}" + new string('x', 300))).ToArray());
        var dialog = new ThemeReportDialog(report);
        Assert.Equal(report.Issues.Count, dialog.Rows.Count);
        for (var i = 0; i < report.Issues.Count; i++)
        {
            Assert.Equal(report.Issues[i].Message, dialog.Rows[i].Message);
            Assert.Equal(report.Issues[i].File, dialog.Rows[i].File);
            Assert.Equal(i == 0 ? "" : i.ToString(System.Globalization.CultureInfo.CurrentCulture), dialog.Rows[i].Line);
        }
        Assert.Equal(Strings.ThemeReportError, dialog.Rows[0].Severity);
        Assert.Equal(Strings.ThemeReportWarning, dialog.Rows[1].Severity);
        dialog.Close();
    });

    [Fact]
    public void Export_runs_probes_off_ui_thread_blocks_duplicates_and_preserves_warnings() => Sta.Run(() =>
    {
        var uiThread = Environment.CurrentManagedThreadId;
        var probeThread = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var validator = new ThemeValidator((_, _, _) =>
        {
            probeThread = Environment.CurrentManagedThreadId;
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        var folder = environment.AddTheme("mine", "canvas: { orientation: landscape }\nbackground:\n" +
            "  - shader: glow.sksl\n    uniforms: { unused: 1 }\n");
        File.WriteAllText(Path.Combine(folder, "glow.sksl"), "half4 main(float2 p) { return half4(0, 0, 0, 1); }");
        environment.Dialogs.ThemeExportAnswer = Path.Combine(environment.Root, "out.zip");
        using var editor = new OpenEditor(environment, folder);
        var snapshot = editor.Session.Document.Text;
        var task = editor.Model.ExportThemeAsync();
        try
        {
            Assert.True(Sta.PumpUntil(() => entered.IsSet));
            Assert.False(editor.Model.ExportThemeCommand.CanExecute(null));
            Assert.Equal(Strings.ThemeExportProgress, editor.Model.Message);
            editor.Session.Apply(new ReplaceDocument(snapshot + "# edited during export\n", "test edit"));
            Finish(editor.Model.ExportThemeAsync());
            Assert.Single(environment.Dialogs.ExportSuggestions);
        }
        finally { release.Set(); }
        Finish(task);
        Assert.NotEqual(uiThread, probeThread);
        Assert.All(environment.Dialogs.ThemeDialogThreads, thread => Assert.Equal(uiThread, thread));
        var report = Assert.Single(environment.Dialogs.ThemeReports);
        Assert.Equal(0, report.Errors);
        Assert.True(report.Warnings > 0);
        Assert.True(File.Exists(environment.Dialogs.ThemeExportAnswer));
        using var archive = ZipFile.OpenRead(environment.Dialogs.ThemeExportAnswer);
        using var reader = new StreamReader(archive.GetEntry("layout.yaml")!.Open());
        Assert.Equal(snapshot, reader.ReadToEnd());
        Assert.True(editor.Model.ExportThemeCommand.CanExecute(null));
    });

    [Fact]
    public void Write_failure_keeps_the_old_zip_and_reenables_the_command() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var output = Path.Combine(environment.Root, "old.zip");
        File.WriteAllText(output, "old bytes");
        environment.Dialogs.ThemeExportAnswer = output;
        using (var held = File.Open(output, FileMode.Open, FileAccess.Read, FileShare.Read))
            Finish(editor.Model.ExportThemeAsync());
        Assert.Single(environment.Dialogs.Errors);
        Assert.Equal("old bytes", File.ReadAllText(output));
        Assert.Equal(Strings.ThemeExportFailed, editor.Model.Message);
        Assert.True(editor.Model.ExportThemeCommand.CanExecute(null));
        Finish(editor.Model.ExportThemeAsync());
        using var archive = ZipFile.OpenRead(output);
        Assert.Single(archive.Entries);
    });

    [Fact]
    public void Relay_callback_observes_unexpected_worker_failures() => Sta.Run(() =>
    {
        var validator = new ThemeValidator((_, _, _) => throw new InvalidOperationException("injected probe failure"),
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        var folder = environment.AddTheme("mine", "canvas: { orientation: landscape }\nbackground:\n  - shader: glow.sksl\n");
        File.WriteAllText(Path.Combine(folder, "glow.sksl"), "half4 main(float2 p) { return half4(0, 0, 0, 1); }");
        environment.Dialogs.ThemeExportAnswer = Path.Combine(environment.Root, "out.zip");
        using var editor = new OpenEditor(environment, folder);
        editor.Model.ExportThemeCommand.Execute(null);
        Assert.True(Sta.PumpUntil(() => environment.Dialogs.Errors.Count > 0));
        Assert.Contains("injected probe failure", Assert.Single(environment.Dialogs.Errors));
        Assert.False(File.Exists(environment.Dialogs.ThemeExportAnswer));
        Assert.True(editor.Model.ExportThemeCommand.CanExecute(null));
        Assert.Equal(Strings.ThemeExportFailed, editor.Model.Message);
    });

    const string Layout =
        "canvas: { orientation: landscape }\n" +
        "widgets:\n" +
        "  - { type: image, at: [0, 0], size: [64, 64], src: images/used.png }\n";

    [Fact]
    public void Add_image_imports_the_file_and_adds_a_widget_showing_it() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine");
        var picture = Path.Combine(environment.Root, "outside", "logo.png");
        TestEnvironment.WritePng(picture);
        environment.Dialogs.ImportAnswers[AssetKind.Image] = picture;
        using var editor = new OpenEditor(environment, folder);

        Assert.True(editor.Model.AddImageCommand.CanExecute(null));
        editor.Model.AddImageCommand.Execute(null);

        Assert.True(File.Exists(Path.Combine(folder, "images", "logo.png")));
        Assert.Contains("src: images/logo.png", editor.Session.Document.Text);
        Assert.Equal(1, editor.Session.History.Count);
        Assert.Empty(environment.Dialogs.Errors);
    });

    [Fact]
    public void A_file_the_import_refuses_says_why_and_changes_nothing() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine");
        var notAPicture = Path.Combine(environment.Root, "notes.png");
        File.WriteAllText(notAPicture, "not a picture");
        environment.Dialogs.ImportAnswers[AssetKind.Image] = notAPicture;
        using var editor = new OpenEditor(environment, folder);

        editor.Model.AddFile(AssetKind.Image);

        var error = Assert.Single(environment.Dialogs.Errors);
        Assert.StartsWith(Strings.ImportRefused("notes.png", "").TrimEnd(), error);
        Assert.False(Directory.Exists(Path.Combine(folder, "images")));
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
    });

    [Fact]
    public void The_clean_up_dialog_lists_unused_files_ticked_with_their_sizes() => Sta.Run(() =>
    {
        var dialog = new CleanUpViewModel([new UnusedFile("images/a.png", 2048), new UnusedFile("video/b.mp4", 3 * 1024 * 1024)]);

        Assert.Equal(["images/a.png", "video/b.mp4"], dialog.Chosen);
        Assert.Equal(Strings.SizeKilobytes("2"), dialog.Files[0].SizeText);
        Assert.Equal(Strings.DeleteFiles("2", CleanUpViewModel.Size(2048 + 3 * 1024 * 1024)), dialog.DeleteText);

        dialog.Files[1].IsChecked = false;
        Assert.Equal(["images/a.png"], dialog.Chosen);
        dialog.SelectNoneCommand.Execute(null);
        Assert.False(dialog.CanDelete);
        dialog.SelectAllCommand.Execute(null);
        Assert.Equal(2, dialog.Chosen.Count);
    });

    [Fact]
    public void Clean_up_deletes_only_the_files_ticked() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine", Layout);
        foreach (var name in new[] { "used.png", "a.png", "b.png" }) TestEnvironment.WritePng(Path.Combine(folder, "images", name));
        environment.Dialogs.UnusedAnswer = files =>
        {
            var dialog = new CleanUpViewModel(files);
            dialog.Files.Single(file => file.Path == "images/b.png").IsChecked = false;
            return dialog.Chosen;
        };
        using var editor = new OpenEditor(environment, folder);

        editor.Model.CleanUpCommand.Execute(null);

        Assert.Equal(["images/a.png", "images/b.png"], environment.Dialogs.UnusedOffered.Single().Select(file => file.Path));
        Assert.False(File.Exists(Path.Combine(folder, "images", "a.png")));
        Assert.True(File.Exists(Path.Combine(folder, "images", "b.png")));
        Assert.True(File.Exists(Path.Combine(folder, "images", "used.png")));
        Assert.Equal(Strings.FilesDeleted("1"), editor.Model.Message);
    });

    [Fact]
    public void Clean_up_says_why_when_layout_yaml_is_locked_as_it_deletes() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine", Layout);
        TestEnvironment.WritePng(Path.Combine(folder, "images", "spare.png"));
        FileStream? locked = null;
        environment.Dialogs.UnusedAnswer = files =>
        {
            locked = new FileStream(Path.Combine(folder, "layout.yaml"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return files.Select(file => file.Path).ToList();
        };
        using var editor = new OpenEditor(environment, folder);

        try
        {
            editor.Model.CleanUp();
        }
        finally
        {
            locked?.Dispose();
        }

        Assert.Contains(environment.Dialogs.Errors, error => error.StartsWith(Strings.CleanUpFailed("").TrimEnd(), StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(folder, "images", "spare.png")));
    });

    [Fact]
    public void Clean_up_with_nothing_unused_says_so_and_a_cancel_deletes_nothing() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine", Layout);
        TestEnvironment.WritePng(Path.Combine(folder, "images", "used.png"));
        using var editor = new OpenEditor(environment, folder);

        editor.Model.CleanUp();
        Assert.Equal([Strings.NoUnusedFiles], environment.Dialogs.Infos);
        Assert.Empty(environment.Dialogs.UnusedOffered);

        TestEnvironment.WritePng(Path.Combine(folder, "images", "spare.png"));
        editor.Model.CleanUp();
        Assert.Single(environment.Dialogs.UnusedOffered);
        Assert.True(File.Exists(Path.Combine(folder, "images", "spare.png")));
    });

    [Fact]
    public void New_from_an_example_copies_it_under_the_name_given_and_opens_the_copy() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var example = environment.AddTheme("example-plain", installed: true);
        var mine = environment.AddTheme("mine");
        environment.Dialogs.CopyNameAnswer = "My dash";
        using var editor = new OpenEditor(environment, mine);

        editor.Model.NewFromExampleCommand.Execute(example);

        Assert.Equal([null, null], environment.Dialogs.CopyNameChecks);
        Assert.Equal(Path.Combine(environment.UserThemes, "My dash"), editor.Model.Workspace!.Session.Folder);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(Path.Combine(environment.UserThemes, "My dash", ThemeLoader.LayoutFileName)));

        // The same name again is refused by the check, and a cancel copies nothing.
        environment.Dialogs.CopyNameAnswer = null;
        editor.Model.NewFromExampleCommand.Execute(example);
        Assert.Null(environment.Dialogs.CopyNameChecks[^1]);
        Assert.Equal(2, Directory.GetDirectories(environment.UserThemes).Length);
        Assert.NotNull(environment.Environment.Opening.CopyNameProblem("my dash"));
    });

    [Fact]
    public void Revert_to_opened_version_is_in_the_theme_menu_and_asks_first() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", TestEnvironment.Layout));
        var revert = Assert.Single(editor.Model.ThemeActions(), choice => choice.Label == Strings.RevertMenu);
        Assert.Same(editor.Model.RevertCommand, revert.Command);
        editor.Session.Select([OpenEditor.P("widgets[1]")]);
        editor.Model.KeyDown(System.Windows.Input.Key.Right, System.Windows.Input.ModifierKeys.None);
        var edited = editor.Session.Document.Text;

        // Not paused, no banner: it is there all the same.
        Assert.False(editor.Model.HasBanner);
        Assert.True(revert.Command.CanExecute(null));

        environment.Dialogs.RevertAnswer = false;
        revert.Command.Execute(null);
        Assert.Equal(["mine"], environment.Dialogs.RevertQuestions);
        Assert.Equal(edited, editor.Session.Document.Text);

        environment.Dialogs.RevertAnswer = true;
        revert.Command.Execute(null);
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
        // Undo brings the edits back.
        Assert.True(editor.Session.Undo());
        Assert.Equal(edited, editor.Session.Document.Text);
    });

    [Fact]
    public void Keep_editing_doesnt_hide_revert_to_opened_version() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var mine = environment.AddTheme("mine", TestEnvironment.Layout);
        using var editor = new OpenEditor(environment, mine);
        File.WriteAllText(Path.Combine(mine, ThemeLoader.LayoutFileName), "widgets: [ { type: shape\n");
        Assert.True(Sta.PumpUntil(() => editor.Session.IsFileUnreadable));

        editor.Model.KeepEditingCommand.Execute(null);

        Assert.False(editor.Model.HasBanner);
        Assert.True(editor.Model.RevertCommand.CanExecute(null));
        editor.Model.RevertCommand.Execute(null);
        Assert.Single(environment.Dialogs.RevertQuestions);
        Assert.False(editor.Session.IsPaused);
        Assert.Equal(TestEnvironment.Layout, editor.Session.Document.Text);
    });
}
