using Marquee.Editor.Model;
using Marquee.Editor.Resources;
using Marquee.Editor.Startup;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

/// Before the window: the editor refuses to run elevated, then opens the theme its arguments name.
public class EditorStartupTests
{
    [Fact]
    public void Cancelled_import_exits_successfully() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var result = ThemeImportFlowTests.Finish(EditorStartup.ImportAsync(environment.Environment));
        Assert.Null(result.Folder);
        Assert.Equal(0, result.ExitCode);
    });

    [Fact]
    public void Elevated_import_refuses_before_opening_the_picker() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var task = EditorStartup.ImportAsync(environment.Environment with { IsElevated = () => true });
        Assert.True(Sta.PumpUntil(() => task.IsCompleted));
        Assert.Null(task.GetAwaiter().GetResult().Folder);
        Assert.Equal(1, task.GetAwaiter().GetResult().ExitCode);
        Assert.Equal(0, environment.Dialogs.ThemeImportPickerCalls);
        Assert.Equal([Strings.RefuseElevated], environment.Dialogs.Errors);
    });

    [Fact]
    public void Import_opens_without_config_current_theme_or_starter_templates() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var source = Path.Combine(environment.Root, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "layout.yaml"), TestEnvironment.Layout);
        var archive = Path.Combine(environment.Root, "imported.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(source, archive);
        environment.Dialogs.ThemeImportFile = archive;
        Directory.Delete(environment.InstalledThemes);
        var task = EditorStartup.ImportAsync(environment.Environment with
        {
            ValueSources = () => throw new InvalidOperationException("must not start sensors"),
        });
        Assert.True(Sta.PumpUntil(() => task.IsCompleted));
        Assert.Equal(0, task.GetAwaiter().GetResult().ExitCode);
        var folder = Assert.IsType<string>(task.GetAwaiter().GetResult().Folder);
        Assert.Equal(Path.Combine(environment.UserThemes, "imported"), folder);
        Assert.Empty(environment.Dialogs.ImportNameRequests);
        using var workspace = EditorStartup.Open([folder], environment.Environment, SynchronizationContext.Current!);
        Assert.NotNull(workspace);
        Assert.Equal(Path.GetFullPath(folder).ToLowerInvariant(), workspace.Session.Folder.ToLowerInvariant());
        Assert.False(File.Exists(environment.ConfigFile));
        Assert.Empty(environment.Dialogs.Errors);
    });

    [Fact]
    public void Elevated_it_says_why_and_opens_nothing() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var mine = environment.AddTheme("mine");
        var elevated = environment.Environment with { IsElevated = () => true };

        var workspace = EditorStartup.Open(["mine"], elevated, SynchronizationContext.Current!);

        Assert.Null(workspace);
        Assert.Equal([Strings.RefuseElevated], environment.Dialogs.Errors);
        // Nothing was taken or written: the theme isn't locked, and the editor's folder wasn't made.
        using (var themeLock = ThemeOpening.TryLock(mine)) Assert.NotNull(themeLock);
        Assert.False(Directory.Exists(environment.Environment.Folders.Root));
    });

    [Fact]
    public void Unelevated_it_opens_the_theme_named() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var mine = environment.AddTheme("mine");

        using var workspace = EditorStartup.Open(["mine"], environment.Environment, SynchronizationContext.Current!);

        Assert.NotNull(workspace);
        Assert.Equal(mine, workspace.Session.Folder);
        Assert.Empty(environment.Dialogs.Errors);
    });

    [Fact]
    public void A_theme_that_isnt_there_is_said_and_nothing_opens() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();

        var workspace = EditorStartup.Open(["nowhere"], environment.Environment, SynchronizationContext.Current!);

        Assert.Null(workspace);
        Assert.Contains("nowhere", Assert.Single(environment.Dialogs.Errors));
    });
}
