using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Dialogs;
using Marquee.Editor.Model;
using Marquee.Editor.Resources;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;
using System.Windows.Controls;

namespace Marquee.Editor.Tests;

public class ThemeImportFlowTests
{
    const string Layout = "canvas: { orientation: portrait }\n";
    const string ShaderLayout = Layout + "background:\n  - shader: glow.sksl\n    uniforms: { unused: 1 }\n";

    internal static string Zip(TestEnvironment environment, string name = "neon", string yaml = Layout, bool shader = false)
    {
        var path = Path.Combine(environment.Root, name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("layout.yaml").Open())) writer.Write(yaml);
        if (shader)
            using (var writer = new StreamWriter(zip.CreateEntry("glow.sksl").Open()))
                writer.Write("half4 main(float2 p) { return half4(0, 0, 0, 1); }");
        return path;
    }

    internal static T Finish<T>(Task<T> task)
    {
        Assert.True(Sta.PumpUntil(() => task.IsCompleted));
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void Skipped_archive_files_are_shown_in_the_import_report() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var zip = Zip(environment);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(archive.CreateEntry("shortcut.url").Open())) writer.Write("untrusted shortcut");
        ThemeIssue expectedIssue;
        using (var prepared = ThemeImport.Prepare(zip, environment.Environment.ThemeValidator,
            isElevated: () => false))
            expectedIssue = Assert.Single(prepared.Report.Issues, item => item.File == "shortcut.url");
        environment.Dialogs.ThemeImportFile = zip;
        var folder = Finish(new ThemeImportFlow(environment.Environment).RunAsync());
        Assert.NotNull(folder);
        Assert.False(File.Exists(Path.Combine(folder, "shortcut.url")));
        var issue = Assert.Single(Assert.Single(environment.Dialogs.ThemeReports).Issues);
        Assert.Equal("shortcut.url", issue.File);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(expectedIssue, issue);
    });

    [Fact]
    public void Picker_cancel_does_not_create_the_themes_root() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        Directory.Delete(environment.UserThemes);
        Assert.Null(Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.False(Directory.Exists(environment.UserThemes));
        Assert.Empty(environment.Dialogs.ImportNameRequests);
    });

    [Fact]
    public void Free_name_installs_without_prompt_and_preserves_orientation_and_config() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        Directory.Delete(environment.UserThemes);
        File.WriteAllText(environment.ConfigFile, "theme: elsewhere\norientation: landscape\n");
        var config = File.ReadAllBytes(environment.ConfigFile);
        environment.Dialogs.ThemeImportFile = Zip(environment);
        var folder = Finish(new ThemeImportFlow(environment.Environment).RunAsync());
        Assert.Equal(Path.Combine(environment.UserThemes, "neon"), folder);
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(folder!, "layout.yaml")));
        Assert.Equal(config, File.ReadAllBytes(environment.ConfigFile));
        Assert.Empty(environment.Dialogs.ImportNameRequests);
        Assert.Empty(environment.Dialogs.Errors);
        Assert.Single(Directory.GetDirectories(environment.UserThemes));
    });

    [Fact]
    public void Invalid_zip_shows_all_diagnostics_and_creates_nothing() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        Directory.Delete(environment.UserThemes);
        environment.Dialogs.ThemeImportFile = Zip(environment, yaml: Layout +
            "background:\n  - image: missing.png\n  - image: absent.png\n");
        Assert.Null(Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.True(Assert.Single(environment.Dialogs.ThemeReports).Errors >= 2);
        Assert.False(Directory.Exists(environment.UserThemes));
        Assert.Empty(environment.Dialogs.ImportNameRequests);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_suggestion_can_be_renamed_or_cancelled(bool cancel) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.ThemeImportFile = Zip(environment, ".hidden");
        environment.Dialogs.ThemeImportNameHandler = (name, exists, check) =>
        {
            Assert.Equal(".hidden", name);
            Assert.False(exists);
            Assert.NotNull(check(name));
            Assert.Null(check("renamed"));
            return cancel ? null : new("renamed", false);
        };
        var folder = Finish(new ThemeImportFlow(environment.Environment).RunAsync());
        if (cancel) { Assert.Null(folder); Assert.Empty(Directory.GetFileSystemEntries(environment.UserThemes)); }
        else Assert.Equal(Path.Combine(environment.UserThemes, "renamed"), folder);
    });

    [Theory]
    [InlineData("cancel")]
    [InlineData("rename")]
    [InlineData("replace")]
    public void Collision_requires_an_explicit_choice(string choice) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var old = environment.AddTheme("NEON");
        File.WriteAllText(Path.Combine(old, "old-only.txt"), "keep until replacement");
        var before = File.ReadAllBytes(Path.Combine(old, "layout.yaml"));
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (name, exists, check) =>
        {
            Assert.True(exists);
            Assert.Null(check(name));
            return choice switch { "rename" => new("new name", false), "replace" => new(name, true), _ => null };
        };
        var result = Finish(new ThemeImportFlow(environment.Environment).RunAsync());
        if (choice == "replace")
        {
            Assert.Equal(old, result);
            Assert.False(File.Exists(Path.Combine(old, "old-only.txt")));
            Assert.Equal(Layout, File.ReadAllText(Path.Combine(old, "layout.yaml")));
        }
        else
        {
            Assert.Equal(before, File.ReadAllBytes(Path.Combine(old, "layout.yaml")));
            Assert.True(File.Exists(Path.Combine(old, "old-only.txt")));
            Assert.Equal(choice == "rename" ? Path.Combine(environment.UserThemes, "new name") : null, result);
        }
        Assert.DoesNotContain(Directory.GetDirectories(environment.UserThemes), p => Path.GetFileName(p).StartsWith('.'));
    });

    [Fact]
    public void Replace_permission_does_not_follow_a_changed_name() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.AddTheme("neon");
        var other = environment.AddTheme("other");
        var before = File.ReadAllBytes(Path.Combine(other, "layout.yaml"));
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (_, _, _) => environment.Dialogs.ImportNameRequests.Count == 1
            ? new("other", true) : null;
        Assert.Null(Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(other, "layout.yaml")));
        Assert.Equal(2, environment.Dialogs.ImportNameRequests.Count);
    });

    [Fact]
    public void Plain_file_collision_disables_replacement_and_allows_rename() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var file = Path.Combine(environment.UserThemes, "neon");
        File.WriteAllText(file, "original");
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (name, exists, check) =>
        {
            Assert.True(exists);
            Assert.NotNull(check(name));
            Assert.Null(check("free"));
            return new("free", false);
        };
        Assert.Equal(Path.Combine(environment.UserThemes, "free"), Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.Equal("original", File.ReadAllText(file));
    });

    [Fact]
    public void Held_editor_lock_refuses_replace_then_allows_rename() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var old = environment.AddTheme("neon");
        var before = File.ReadAllBytes(Path.Combine(old, "layout.yaml"));
        using var held = ThemeLock.TryTake(old);
        Assert.NotNull(held);
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (name, exists, check) =>
        {
            if (environment.Dialogs.ImportNameRequests.Count == 1) return new(name, true);
            Assert.Equal(Strings.ThemeImportNameBlocked, check(name));
            Assert.Null(check("free"));
            return new("free", false);
        };
        Assert.Equal(Path.Combine(environment.UserThemes, "free"), Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.Equal(Strings.ThemeSharingWithDetail(Strings.ThemeImportNameBlocked, old), Assert.Single(environment.Dialogs.Errors));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(old, "layout.yaml")));
    });

    [Fact]
    public void Releasing_the_theme_lock_does_not_clear_the_blocked_name() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var old = environment.AddTheme("neon");
        using var held = ThemeLock.TryTake(old);
        Assert.NotNull(held);
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (name, _, check) =>
        {
            var prompt = environment.Dialogs.ImportNameRequests.Count;
            if (prompt == 1) return new(name, true);
            Assert.Equal(Strings.ThemeImportNameBlocked, check(name));
            if (prompt == 2)
            {
                held.Dispose();
                return new(name, true);
            }
            return null;
        };
        var flow = new ThemeImportFlow(environment.Environment);
        Assert.Null(Finish(flow.RunAsync()));
        Assert.Equal(3, environment.Dialogs.ImportNameRequests.Count);
        Assert.Equal(Strings.ThemeSharingWithDetail(Strings.ThemeImportNameBlocked, old), Assert.Single(environment.Dialogs.Errors));
        environment.Dialogs.ThemeImportNameHandler = (name, _, check) =>
        {
            Assert.Null(check(name));
            return new(name, true);
        };
        Assert.Equal(old, Finish(flow.RunAsync()));
    });

    [Fact]
    public void Root_lock_ends_the_flow_without_a_rename_prompt_and_allows_later_retry() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.ThemeImportFile = Zip(environment);
        var flow = new ThemeImportFlow(environment.Environment);
        using (var held = Marquee.Core.Themes.ThemeImportRecovery.TryLockRoot(environment.UserThemes))
        {
            Assert.NotNull(held);
            Assert.Null(Finish(flow.RunAsync()));
            Assert.Equal(Strings.ThemeSharingWithDetail(Strings.ThemeSharingImportRunning, environment.UserThemes),
                Assert.Single(environment.Dialogs.Errors));
            Assert.Empty(environment.Dialogs.ImportNameRequests);
            Assert.Empty(Directory.GetFileSystemEntries(environment.UserThemes));
        }
        Assert.Equal(Path.Combine(environment.UserThemes, "neon"), Finish(flow.RunAsync()));
    });

    [Fact]
    public void Denied_folder_enumeration_shows_permission_guidance_and_allows_later_retry() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var original = environment.AddTheme("original");
        var layout = Path.Combine(original, "layout.yaml");
        var before = File.ReadAllBytes(layout);
        environment.Dialogs.ThemeImportFile = Zip(environment);
        var flow = new ThemeImportFlow(environment.Environment);
        var folder = new DirectoryInfo(environment.UserThemes);
        var originalAcl = folder.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var deniedAcl = folder.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        deniedAcl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny));
        try
        {
            folder.SetAccessControl(deniedAcl);
            Assert.True(Directory.Exists(environment.UserThemes));
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFileSystemEntries(environment.UserThemes));
            Assert.Null(Finish(flow.RunAsync()));
            var message = Assert.Single(environment.Dialogs.Errors);
            Assert.Contains(Strings.ThemeSharingAccessDenied, message);
            Assert.Contains(environment.UserThemes, message);
            Assert.Empty(environment.Dialogs.ImportNameRequests);
        }
        finally
        {
            deniedAcl.SetSecurityDescriptorSddlForm(originalAcl, AccessControlSections.Access);
            folder.SetAccessControl(deniedAcl);
        }

        Assert.Equal(before, File.ReadAllBytes(layout));
        Assert.Equal(original, Assert.Single(Directory.GetFileSystemEntries(environment.UserThemes)));
        Assert.Equal(Path.Combine(environment.UserThemes, "neon"), Finish(flow.RunAsync()));
        Assert.Single(environment.Dialogs.Errors);
        Assert.Empty(environment.Dialogs.ImportNameRequests);
        Assert.Equal(before, File.ReadAllBytes(layout));
    });

    [Theory]
    [InlineData(ThemeSharingFailure.AccessDenied, false)]
    [InlineData(ThemeSharingFailure.AccessDenied, true)]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, false)]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, true)]
    public void Filesystem_failure_ends_attempt_without_blocking_name_and_allows_later_retry(
        ThemeSharingFailure failure, bool replacement) => Sta.Run(() =>
    {
        var ui = Environment.CurrentManagedThreadId;
        using var environment = new TestEnvironment();
        var original = environment.AddTheme(replacement ? "neon" : "original");
        var originalLayout = Path.Combine(original, "layout.yaml");
        var originalBytes = File.ReadAllBytes(originalLayout);
        var originalAsset = Path.Combine(original, "old-only.txt");
        File.WriteAllText(originalAsset, "keep until replacement");
        var assetBytes = File.ReadAllBytes(originalAsset);
        File.WriteAllText(environment.ConfigFile, "theme: original\norientation: landscape\n");
        var config = File.ReadAllBytes(environment.ConfigFile);
        environment.Dialogs.ThemeImportFile = Zip(environment);
        environment.Dialogs.ThemeImportNameHandler = (name, exists, check) =>
        {
            Assert.True(replacement);
            Assert.True(exists);
            Assert.Equal("neon", name);
            Assert.Null(check(name));
            return new(name, true);
        };
        var detail = Path.Combine(environment.UserThemes, "neon") + ": filesystem failure";
        var expected = ThemeSharingMessages.Describe(new ThemeSharingException(failure, detail));
        var flow = new ThemeImportFlow(environment.Environment);
        var attempts = 0;
        flow.Install = (prepared, root, name, replace) =>
        {
            Assert.NotEqual(ui, Environment.CurrentManagedThreadId);
            Assert.Equal(environment.UserThemes, root);
            Assert.Equal("neon", name);
            Assert.Equal(replacement, replace);
            return ++attempts == 1
                ? throw new ThemeSharingException(failure, detail)
                : prepared.Install(root, name, replace);
        };

        Assert.Null(Finish(flow.RunAsync()));
        Assert.Equal(expected, Assert.Single(environment.Dialogs.Errors));
        Assert.DoesNotContain(environment.Dialogs.Errors, message => message.Contains(Strings.ThemeImportNameBlocked));
        Assert.Equal(replacement ? 1 : 0, environment.Dialogs.ImportNameRequests.Count);
        Assert.Equal(originalBytes, File.ReadAllBytes(originalLayout));
        Assert.Equal(assetBytes, File.ReadAllBytes(originalAsset));
        Assert.Equal(config, File.ReadAllBytes(environment.ConfigFile));
        Assert.Equal(original, Assert.Single(Directory.GetFileSystemEntries(environment.UserThemes)));
        Assert.Equal(1, attempts);

        var installed = Finish(flow.RunAsync());
        Assert.Equal(expected, Assert.Single(environment.Dialogs.Errors));
        Assert.Equal(Path.Combine(environment.UserThemes, "neon"), installed);
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(installed!, "layout.yaml")));
        Assert.Equal(2, attempts);
        Assert.Equal(replacement ? 2 : 0, environment.Dialogs.ImportNameRequests.Count);
        Assert.Equal(config, File.ReadAllBytes(environment.ConfigFile));
        if (replacement) Assert.False(File.Exists(originalAsset));
        else
        {
            Assert.Equal(originalBytes, File.ReadAllBytes(originalLayout));
            Assert.Equal(assetBytes, File.ReadAllBytes(originalAsset));
        }
        Assert.All(environment.Dialogs.ThemeDialogThreads, thread => Assert.Equal(ui, thread));
    });

    [Fact]
    public void Publication_race_returns_to_conflict_prompt() => Sta.Run(() =>
    {
        TestEnvironment? env = null;
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            if (Interlocked.Increment(ref probes) == 2) env!.AddTheme("neon");
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = env = new TestEnvironment(themeValidator: validator);
        environment.Dialogs.ThemeImportFile = Zip(environment, yaml: ShaderLayout, shader: true);
        environment.Dialogs.ThemeImportNameHandler = (name, exists, _) =>
        {
            Assert.True(exists);
            return new("renamed", false);
        };
        Assert.Equal(Path.Combine(environment.UserThemes, "renamed"), Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.Single(environment.Dialogs.ImportNameRequests);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(Path.Combine(environment.UserThemes, "neon", "layout.yaml")));
        Assert.Equal(3, probes); // One preparation and two install attempts; no re-extraction for rename.
    });

    [Fact]
    public void Prepared_bytes_survive_source_deletion_and_warnings_do_not_block_install() => Sta.Run(() =>
    {
        var ui = Environment.CurrentManagedThreadId;
        var threads = new List<int>();
        var validator = new ThemeValidator((_, _, _) => { threads.Add(Environment.CurrentManagedThreadId); return TimeSpan.Zero; },
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        environment.AddTheme("neon");
        var zip = environment.Dialogs.ThemeImportFile = Zip(environment, yaml: ShaderLayout, shader: true);
        environment.Dialogs.ThemeImportNameHandler = (_, _, _) => { File.Delete(zip); return new("renamed", false); };
        var installed = Finish(new ThemeImportFlow(environment.Environment).RunAsync());
        Assert.NotNull(installed);
        Assert.Equal(ShaderLayout, File.ReadAllText(Path.Combine(installed, "layout.yaml")));
        var report = Assert.Single(environment.Dialogs.ThemeReports);
        Assert.Equal(0, report.Errors);
        Assert.True(report.Warnings > 0);
        Assert.Equal(2, threads.Count);
        Assert.All(threads, thread => Assert.NotEqual(ui, thread));
        Assert.All(environment.Dialogs.ThemeDialogThreads, thread => Assert.Equal(ui, thread));
    });

    [Fact]
    public void Conflict_dialog_validates_live_and_replace_applies_only_to_original_name() => Sta.Run(() =>
    {
        var dialog = new ThemeImportConflictDialog("mine", true,
            name => ThemeImport.NameProblem(name) is null ? null : "invalid");
        try
        {
            var name = (TextBox)dialog.FindName("NameBox");
            var rename = (Button)dialog.FindName("RenameButton");
            var replace = (Button)dialog.FindName("ReplaceButton");
            Assert.True(replace.IsEnabled);
            Assert.False(rename.IsEnabled);
            name.Text = "../bad";
            Assert.False(replace.IsEnabled);
            Assert.False(rename.IsEnabled);
            name.Text = "new name";
            Assert.False(replace.IsEnabled);
            Assert.True(rename.IsEnabled);
        }
        finally { dialog.Close(); }
        var fileCollision = new ThemeImportConflictDialog("mine", true, _ => "file exists");
        try { Assert.False(((Button)fileCollision.FindName("ReplaceButton")).IsEnabled); }
        finally { fileCollision.Close(); }
    });

    [Theory]
    [InlineData("cancel")]
    [InlineData("success")]
    [InlineData("failure")]
    public void Retained_extraction_is_disposed_on_every_exit(string outcome) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.AddTheme("neon");
        var before = File.ReadAllBytes(Path.Combine(environment.UserThemes, "neon", "layout.yaml"));
        var zip = environment.Dialogs.ThemeImportFile = Zip(environment);
        var marker = Guid.NewGuid().ToString("N") + ".txt";
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
            using (var writer = new StreamWriter(archive.CreateEntry(marker).Open())) writer.Write("owned extraction");
        string? extracted = null;
        var elevated = false;
        environment.Dialogs.ThemeImportNameHandler = (_, _, _) =>
        {
            extracted = Assert.Single(Directory.GetDirectories(Path.GetTempPath(), "marquee-validate-*"),
                folder => File.Exists(Path.Combine(folder, marker)));
            elevated = outcome == "failure";
            return outcome == "cancel" ? null : new("renamed", false);
        };
        var result = Finish(new ThemeImportFlow(environment.Environment with { IsElevated = () => elevated }).RunAsync());
        Assert.NotNull(extracted);
        Assert.False(Directory.Exists(extracted));
        Assert.Equal(outcome == "success" ? Path.Combine(environment.UserThemes, "renamed") : null, result);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(environment.UserThemes, "neon", "layout.yaml")));
        if (outcome == "failure") Assert.Equal([Strings.ThemeSharingElevated], environment.Dialogs.Errors);
    });

    [Fact]
    public void Unexpected_worker_failure_is_reported_and_same_flow_can_retry() => Sta.Run(() =>
    {
        var broken = true;
        var validator = new ThemeValidator((_, _, _) => broken ? throw new InvalidOperationException("probe failed") : TimeSpan.Zero,
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        environment.Dialogs.ThemeImportFile = Zip(environment, yaml: ShaderLayout, shader: true);
        var flow = new ThemeImportFlow(environment.Environment);
        Assert.Null(Finish(flow.RunAsync()));
        Assert.Contains("probe failed", Assert.Single(environment.Dialogs.Errors));
        Assert.Empty(Directory.GetFileSystemEntries(environment.UserThemes));
        broken = false;
        Assert.NotNull(Finish(flow.RunAsync()));
    });

    [Fact]
    public void Staged_validation_failure_shows_its_report_and_publishes_nothing() => Sta.Run(() =>
    {
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) => ++probes == 1 ? TimeSpan.Zero : TimeSpan.FromSeconds(10),
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        environment.Dialogs.ThemeImportFile = Zip(environment, yaml: ShaderLayout, shader: true);
        Assert.Null(Finish(new ThemeImportFlow(environment.Environment).RunAsync()));
        Assert.Equal(2, environment.Dialogs.ThemeReports.Count);
        Assert.Equal(0, environment.Dialogs.ThemeReports[0].Errors);
        Assert.True(environment.Dialogs.ThemeReports[1].Errors > 0);
        Assert.Empty(Directory.GetFileSystemEntries(environment.UserThemes));
    });
}
