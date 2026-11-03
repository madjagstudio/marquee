using System.IO.Compression;
using Marquee.Cli.Tests.TestSupport;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Model;
using Marquee.Host;

namespace Marquee.Cli.Tests;

[Collection(nameof(ConsoleCapture))]
public class ThemeCommandTests
{
    const string Layout = "canvas: { orientation: portrait }\n";
    static readonly ThemeValidator Free = new((_, _, _) => TimeSpan.Zero,
        (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);

    static (int? Exit, string Out, string Error) Run(TempTheme root, string[] args,
        ThemeValidator? validator = null, Func<bool>? elevated = null)
    {
        using var console = new ConsoleCapture();
        var exit = ThemeCommand.Run(args, validator ?? Free, Path.Combine(root.Folder, "user themes"), root.Folder,
            elevated ?? (() => false));
        return (exit, console.Out, console.Error);
    }

    static string Zip(TempTheme root, string yaml = Layout, string name = "shared theme.zip")
    {
        var path = Path.Combine(root.Folder, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry("layout.yaml").Open());
        writer.Write(yaml);
        return path;
    }

    [Theory]
    [InlineData(ThemeSharingFailure.AccessDenied, null)]
    [InlineData(ThemeSharingFailure.AccessDenied, "")]
    [InlineData(ThemeSharingFailure.AccessDenied, @"C:\themes\staged: original OS reason")]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, null)]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, "")]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, @"C:\themes\staged: original OS reason")]
    public void Import_reports_distinct_filesystem_failures(ThemeSharingFailure failure, string? detail)
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var result = Run(root, ["import", "source.zip"],
            elevated: () => throw new ThemeSharingException(failure, detail));
        var message = failure == ThemeSharingFailure.AccessDenied
            ? Strings.ThemeAccessDenied : Strings.ThemeTemporarilyLocked;
        Assert.Equal(1, result.Exit);
        Assert.Empty(result.Out);
        Assert.Equal((string.IsNullOrEmpty(detail) ? message : Strings.ThemeFailureDetail(message, detail))
            + Environment.NewLine, result.Error);
        Assert.DoesNotContain(Strings.ThemeImportInUse, result.Error);
        Assert.DoesNotContain(Strings.ThemeImportRunning, result.Error);
    }

    [Theory]
    [InlineData(ThemeSharingFailure.AccessDenied)]
    [InlineData(ThemeSharingFailure.TemporarilyLocked)]
    public void Filesystem_failure_details_escape_terminal_controls(ThemeSharingFailure failure)
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var result = Run(root, ["import", "source.zip"],
            elevated: () => throw new ThemeSharingException(failure, "staged\u001B[2K\u202E: original OS reason"));
        Assert.Equal(1, result.Exit);
        Assert.Empty(result.Out);
        var message = failure == ThemeSharingFailure.AccessDenied
            ? Strings.ThemeAccessDenied : Strings.ThemeTemporarilyLocked;
        Assert.Equal(Strings.ThemeFailureDetail(message, "staged\\u001B[2K\\u202E: original OS reason")
            + Environment.NewLine, result.Error);
        Assert.Contains("staged\\u001B[2K\\u202E: original OS reason", result.Error);
        Assert.DoesNotContain('\u001B', result.Error);
        Assert.DoesNotContain('\u202E', result.Error);
    }

    [Theory]
    [InlineData]
    [InlineData("export")]
    [InlineData("import")]
    [InlineData("unknown", "source")]
    [InlineData("export", "source", "out.zip", "extra.zip")]
    [InlineData("import", "source.zip", "extra")]
    [InlineData("export", "source", "--name", "named")]
    [InlineData("export", "source", "--replace", "--replace")]
    [InlineData("import", "source.zip", "--replace", "--replace")]
    [InlineData("import", "source.zip", "--name")]
    [InlineData("import", "source.zip", "--name", "--replace")]
    [InlineData("import", "source.zip", "--name", "a", "--name", "b")]
    [InlineData("import", "source.zip", "--unknown")]
    [InlineData("export", "--replace")]
    public void Bad_syntax_returns_usage_before_elevation_or_filesystem_work(params string[] args)
    {
        using var root = new TempTheme(Layout);
        var result = Run(root, args, elevated: () => throw new InvalidOperationException("must parse first"));
        Assert.Null(result.Exit);
        Assert.Empty(result.Out);
        Assert.Empty(result.Error);
        Assert.Equal([Path.Combine(root.Folder, "layout.yaml")], Directory.GetFileSystemEntries(root.Folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Export_resolves_paths_with_spaces_against_the_supplied_directory(bool explicitOutput)
    {
        using var root = new TempTheme(Layout);
        root.AddFile("my theme/layout.yaml", Layout);
        root.AddFile("my theme/unused.txt", "private notes");
        var args = explicitOutput ? new[] { "export", "my theme", "chosen file.zip" } : ["export", "my theme"];
        var result = Run(root, args);
        var output = Path.Combine(root.Folder, explicitOutput ? "chosen file.zip" : "my theme.zip");
        Assert.Equal(0, result.Exit);
        Assert.Empty(result.Error);
        Assert.Contains(Strings.ThemeExportSucceeded(output), result.Out.Split(Environment.NewLine));
        using var zip = ZipFile.OpenRead(output);
        Assert.Equal(["layout.yaml"], zip.Entries.Select(e => e.FullName));
        Assert.Equal("private notes", File.ReadAllText(Path.Combine(root.Folder, "my theme", "unused.txt")));
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(root.Folder, "my theme", "layout.yaml")));
        Assert.False(Directory.Exists(Path.Combine(root.Folder, "user themes")));
    }

    [Fact]
    public void Export_requires_explicit_replace_and_preserves_old_output_on_validation_errors()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        root.AddFile("my-theme/layout.yaml", Layout);
        var output = Path.Combine(root.Folder, "shared.zip");
        File.WriteAllText(output, "old bytes");
        var refused = Run(root, ["export", "my-theme", "shared.zip"]);
        Assert.Equal(1, refused.Exit);
        Assert.Empty(refused.Out);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeExportExists, output) + Environment.NewLine, refused.Error);
        Assert.Equal("old bytes", File.ReadAllText(output));
        root.AddFile("my-theme/layout.yaml", Layout + "background:\n  - image: absent.png\n");
        var invalid = Run(root, ["export", "my-theme", "shared.zip", "--replace"]);
        Assert.Equal(1, invalid.Exit);
        var issue = Assert.Single(Free.Validate(Path.Combine(root.Folder, "my-theme")).Issues);
        Assert.Equal((IssueSeverity.Error, "absent.png", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Contains(Strings.ValidateError("absent.png", issue.Message), invalid.Out.Split(Environment.NewLine));
        Assert.Empty(invalid.Error);
        Assert.Equal("old bytes", File.ReadAllText(output));
        root.AddFile("my-theme/layout.yaml", Layout);
        Assert.Equal(0, Run(root, ["export", "my-theme", "shared.zip", "--replace"]).Exit);
        using var zip = ZipFile.OpenRead(output);
        Assert.Single(zip.Entries);
    }

    [Fact]
    public void Import_renames_and_replaces_only_with_explicit_choices()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        Zip(root);
        var installed = Path.Combine(root.Folder, "user themes", "shared theme");
        var first = Run(root, ["import", "shared theme.zip"]);
        Assert.Equal(0, first.Exit);
        Assert.Contains(Strings.ThemeImportSucceeded(installed), first.Out.Split(Environment.NewLine));
        Assert.Empty(first.Error);
        File.WriteAllText(Path.Combine(installed, "stale.txt"), "old");
        var before = File.ReadAllBytes(Path.Combine(installed, "layout.yaml"));
        var refused = Run(root, ["import", "shared theme.zip"]);
        Assert.Equal(1, refused.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeImportExists, installed) + Environment.NewLine, refused.Error);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(installed, "layout.yaml")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(installed, "stale.txt")));
        Assert.Equal(0, Run(root, ["import", "shared theme.zip", "--name", "my copy"]).Exit);
        Assert.True(File.Exists(Path.Combine(root.Folder, "user themes", "my copy", "layout.yaml")));
        Assert.Equal(0, Run(root, ["import", "shared theme.zip", "--replace"]).Exit);
        Assert.False(File.Exists(Path.Combine(installed, "stale.txt")));
        Assert.True(File.Exists(Path.Combine(root.Folder, "user themes", "my copy", "layout.yaml")));
    }

    [Fact]
    public void Invalid_archive_prints_all_problems_and_installs_nothing()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var zip = Zip(root, Layout + "background:\n  - image: a.png\n  - image: b.png\n");
        var result = Run(root, ["import", "shared theme.zip"]);
        Assert.Equal(1, result.Exit);
        Assert.Empty(result.Error);
        using var prepared = Free.OpenZip(zip);
        Assert.Equal(2, prepared.Report.Errors);
        Assert.Equal(0, prepared.Report.Warnings);
        Assert.Equal([(IssueSeverity.Error, "a.png", 0), (IssueSeverity.Error, "b.png", 0)],
            prepared.Report.Issues.Select(issue => (issue.Severity, issue.File, issue.Line)));
        Assert.Equal([
            Strings.ValidateError("a.png", prepared.Report.Issues[0].Message),
            Strings.ValidateError("b.png", prepared.Report.Issues[1].Message),
            Strings.ValidateSummary("shared theme", "portrait", 480, 1920, Strings.ManyErrors(2)),
        ], result.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.False(Directory.Exists(Path.Combine(root.Folder, "user themes")));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("../escape")]
    [InlineData(".hidden")]
    public void Invalid_names_are_refused_without_installing(string name)
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        Zip(root);
        var result = Run(root, ["import", "shared theme.zip", "--name", name]);
        Assert.Equal(1, result.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeInvalidName, name) + Environment.NewLine, result.Error);
        Assert.False(Directory.Exists(Path.Combine(root.Folder, "user themes")));
    }

    [Fact]
    public void An_open_editor_blocks_replacement_and_explains_close_or_rename()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        Zip(root);
        root.AddFile("user themes/mine/layout.yaml", "old bytes");
        var target = Path.Combine(root.Folder, "user themes", "mine");
        using var held = ThemeLock.TryTake(target);
        Assert.NotNull(held);
        var result = Run(root, ["import", "shared theme.zip", "--name", "mine", "--replace"]);
        Assert.Equal(1, result.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeImportInUse, target) + Environment.NewLine, result.Error);
        Assert.Equal("old bytes", File.ReadAllText(Path.Combine(target, "layout.yaml")));
    }

    [Theory]
    [InlineData("export")]
    [InlineData("import")]
    public void Elevation_refuses_before_reading_even_a_missing_input(string command)
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var result = Run(root, [command, "does-not-exist"], elevated: () => true);
        Assert.Equal(1, result.Exit);
        Assert.Empty(result.Out);
        Assert.Equal(Strings.ThemeElevated + Environment.NewLine, result.Error);
        Assert.Equal([Path.Combine(root.Folder, "layout.yaml")], Directory.GetFileSystemEntries(root.Folder));
    }

    [Fact]
    public void Output_io_failure_keeps_the_previous_zip()
    {
        using var root = new TempTheme(Layout);
        root.AddFile("source/layout.yaml", Layout);
        var output = Path.Combine(root.Folder, "out.zip");
        File.WriteAllText(output, "old bytes");
        using (File.Open(output, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = Run(root, ["export", "source", "out.zip", "--replace"]);
            Assert.Equal(1, result.Exit);
            Assert.NotEmpty(result.Error);
            Assert.Equal("old bytes", File.ReadAllText(output));
        }
    }

    [Theory]
    [InlineData("export")]
    [InlineData("import")]
    public void InUse_message_uses_the_resource_for_each_command(string command)
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var result = Run(root, [command, "source"],
            elevated: () => throw new ThemeSharingException(ThemeSharingFailure.InUse));
        Assert.Equal(1, result.Exit);
        Assert.Empty(result.Out);
        Assert.Equal((command == "export" ? Strings.ThemeExportInUse : Strings.ThemeImportInUse)
            + Environment.NewLine, result.Error);
    }

    [Fact]
    public void Root_lock_uses_import_running_message_without_rename_guidance()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        Zip(root);
        var themes = Path.Combine(root.Folder, "user themes");
        Directory.CreateDirectory(themes);
        using var held = Marquee.Core.Themes.ThemeImportRecovery.TryLockRoot(themes);
        Assert.NotNull(held);
        var result = Run(root, ["import", "shared theme.zip", "--name", "renamed"]);
        Assert.Equal(1, result.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeImportRunning, themes) + Environment.NewLine, result.Error);
        Assert.Empty(Directory.GetFileSystemEntries(themes));
    }

    [Fact]
    public void An_overlong_source_path_reports_an_unsafe_path_without_writing()
    {
        using var resources = SwappedResources.Pseudo();
        using var root = new TempTheme(Layout);
        var source = new string('x', 32768);
        var detail = Assert.Throws<PathTooLongException>(() => Path.GetFullPath(source, root.Folder)).Message;
        var result = Run(root, ["export", source]);
        Assert.Equal(1, result.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeUnsafePath, detail) + Environment.NewLine, result.Error);
        Assert.Empty(result.Out);
        Assert.Equal([Path.Combine(root.Folder, "layout.yaml")], Directory.GetFileSystemEntries(root.Folder));
    }

    [Fact]
    public void Warning_only_theme_exports_and_imports_successfully()
    {
        using var root = new TempTheme(Layout);
        root.AddFile("source/layout.yaml", Layout + "widgets:\n  - { type: text, at: [0, 0], size: [10, 10], text: hi, style: { font: NoSuchFamily123 } }\n");
        var exported = Run(root, ["export", "source"]);
        Assert.Equal(0, exported.Exit);
        var issue = Assert.Single(Free.Validate(Path.Combine(root.Folder, "source")).Issues);
        Assert.Equal((IssueSeverity.Warning, "layout.yaml", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Contains(Strings.ValidateWarning("layout.yaml", issue.Message), exported.Out.Split(Environment.NewLine));
        Assert.Empty(exported.Error);
        var imported = Run(root, ["import", "source.zip"]);
        Assert.Equal(0, imported.Exit);
        Assert.Contains(Strings.ValidateWarning("layout.yaml", issue.Message), imported.Out.Split(Environment.NewLine));
        Assert.Empty(imported.Error);
    }

    [Fact]
    public void Export_validate_import_round_trip_preserves_referenced_bytes_and_removes_stale_files()
    {
        using var root = new TempTheme(Layout);
        const string yaml = Layout + "background:\n  - shader: shaders/glow.sksl\n";
        const string shader = "half4 main(float2 p) { return half4(0, 0, 1, 1); }";
        root.AddFile("my-theme/layout.yaml", yaml);
        root.AddFile("my-theme/shaders/glow.sksl", shader);
        root.AddFile("my-theme/notes.txt", "do not share");
        root.AddFile("user themes/my-theme/layout.yaml", Layout);
        root.AddFile("user themes/my-theme/stale.txt", "remove on replacement");
        Assert.Equal(0, Run(root, ["export", @".\my-theme"]).Exit);
        using (var console = new ConsoleCapture())
        {
            Assert.Equal(0, ValidateCommand.Run([Path.Combine(root.Folder, "my-theme.zip")], Free,
                new ThemeLocator([], root.Folder), () => false));
            Assert.Equal(Strings.ValidateSummary("my-theme", "portrait", 480, 1920, Strings.NoProblemsFound)
                + Environment.NewLine, console.Out);
            Assert.Empty(console.Error);
        }
        Assert.Equal(0, Run(root, ["import", @".\my-theme.zip", "--replace"]).Exit);
        var target = Path.Combine(root.Folder, "user themes", "my-theme");
        Assert.Equal(yaml, File.ReadAllText(Path.Combine(target, "layout.yaml")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(root.Folder, "my-theme", "shaders", "glow.sksl")),
            File.ReadAllBytes(Path.Combine(target, "shaders", "glow.sksl")));
        Assert.False(File.Exists(Path.Combine(target, "notes.txt")));
        Assert.False(File.Exists(Path.Combine(target, "stale.txt")));
        Assert.Equal("do not share", File.ReadAllText(Path.Combine(root.Folder, "my-theme", "notes.txt")));
        Assert.Equal(yaml, File.ReadAllText(Path.Combine(root.Folder, "my-theme", "layout.yaml")));
    }

    [Fact]
    public void Imported_diagnostics_escape_controls_and_keep_invariant_numbers_in_another_culture()
    {
        using var culture = new CultureScope("de-DE");
        using var root = new TempTheme(Layout);
        var zip = Zip(root, Layout + "\"\\e[2K\\u202Ebad\\t\": 1\n");
        var result = Run(root, ["import", "shared theme.zip"]);
        Assert.Equal(1, result.Exit);
        using var prepared = Free.OpenZip(zip);
        var issue = Assert.Single(prepared.Report.Issues);
        Assert.Equal((IssueSeverity.Error, "layout.yaml", 2), (issue.Severity, issue.File, issue.Line));
        Assert.Contains(Strings.ValidateErrorOnLine("layout.yaml", 2,
            issue.Message.Replace("\u001B", "\\u001B").Replace("\u202E", "\\u202E").Replace("\t", "\\u0009")),
            result.Out.Split(Environment.NewLine));
        Assert.Contains("\\u001B[2K\\u202Ebad\\u0009", result.Out);
        Assert.DoesNotContain('\u001B', result.Out + result.Error);
        Assert.DoesNotContain('\u202E', result.Out + result.Error);
        Assert.Contains(Strings.ValidateSummary("shared theme", "portrait", 480, 1920, Strings.OneError),
            result.Out.Split(Environment.NewLine));
        Assert.Empty(result.Error);
    }

    [Fact]
    public void Success_paths_and_operational_error_details_escape_untrusted_characters()
    {
        using var root = new TempTheme(Layout);
        Zip(root, name: "safe\u202Ename.zip");
        var success = Run(root, ["import", "safe\u202Ename.zip"]);
        Assert.Equal(0, success.Exit);
        Assert.Contains(Strings.ThemeImportSucceeded(Path.Combine(root.Folder, "user themes", "safe\\u202Ename")),
            success.Out.Split(Environment.NewLine));
        Assert.Empty(success.Error);
        Assert.Contains("safe\\u202Ename", success.Out);
        Assert.DoesNotContain('\u202E', success.Out);
        var invalid = Run(root, ["import", "safe\u202Ename.zip", "--name", "\u001B[2K"]);
        Assert.Equal(1, invalid.Exit);
        Assert.Equal(Strings.ThemeFailureDetail(Strings.ThemeInvalidName, "\\u001B[2K") + Environment.NewLine, invalid.Error);
        Assert.Contains("\\u001B[2K", invalid.Error);
        Assert.DoesNotContain('\u001B', invalid.Error);
    }

    [Fact]
    public void Staged_validation_errors_are_printed_without_publishing()
    {
        using var root = new TempTheme(Layout);
        var zip = Zip(root, Layout + "background:\n  - shader: s.sksl\n");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(archive.CreateEntry("s.sksl").Open()))
            writer.Write("half4 main(float2 p) { return half4(0, 0, 1, 1); }");
        var calls = 0;
        var validator = new ThemeValidator((_, _, _) => ++calls == 1 ? TimeSpan.Zero : TimeSpan.FromSeconds(10),
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        var result = Run(root, ["import", "shared theme.zip"], validator);
        Assert.Equal(1, result.Exit);
        var slow = new ThemeValidator((_, _, _) => TimeSpan.FromSeconds(10),
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var prepared = slow.OpenZip(zip);
        var issue = Assert.Single(prepared.Report.Issues);
        Assert.Equal((IssueSeverity.Error, "s.sksl", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Contains(Strings.ValidateError("s.sksl", issue.Message), result.Out.Split(Environment.NewLine));
        Assert.Empty(result.Error);
        Assert.Equal(3, calls); // Preparation, then the staged slow probe and its confirmation retry.
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root.Folder, "user themes")));
    }

    [Fact]
    public void Naming_refusal_disposes_the_prepared_archive()
    {
        using var root = new TempTheme(Layout);
        var zip = Zip(root);
        var marker = Guid.NewGuid().ToString("N") + ".txt";
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update)) archive.CreateEntry(marker).Open().Dispose();
        Assert.Equal(1, Run(root, ["import", "shared theme.zip", "--name", "CON"]).Exit);
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetTempPath(), "marquee-validate-*"),
            folder => File.Exists(Path.Combine(folder, marker)));
        Assert.False(Directory.Exists(Path.Combine(root.Folder, "user themes")));
    }

    [Fact]
    public void Corrupt_archive_and_missing_layout_return_failures_without_installing()
    {
        using var root = new TempTheme(Layout);
        root.AddFile("corrupt.zip", "not a zip");
        var imported = Run(root, ["import", "corrupt.zip"]);
        Assert.Equal(1, imported.Exit);
        using var prepared = Free.OpenZip(Path.Combine(root.Folder, "corrupt.zip"));
        var issue = Assert.Single(prepared.Report.Issues);
        Assert.Equal((IssueSeverity.Error, "", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Contains(Strings.ValidateError("corrupt.zip", issue.Message), imported.Out.Split(Environment.NewLine));
        Assert.Empty(imported.Error);
        var exported = Run(root, ["export", "missing folder"]);
        Assert.Equal(1, exported.Exit);
        Assert.NotEmpty(exported.Error);
        Assert.False(Directory.Exists(Path.Combine(root.Folder, "user themes")));
        Assert.False(File.Exists(Path.Combine(root.Folder, "missing folder.zip")));
    }
}
