using Marquee.Editor.Resources;
using Marquee.Editor.Session;

namespace Marquee.Editor.Startup;

/// An imported folder, or the process exit code when startup ends without opening a window.
public sealed record ImportStartupResult(string? Folder, int ExitCode);

/// What the editor does before it shows a window: refuses to run elevated, works out the theme from its arguments,
/// and opens it (EditorWorkspace.Open). Kept out of App, so tests run it with a fake environment.
public static class EditorStartup
{
    public static async Task<ImportStartupResult> ImportAsync(EditorEnvironment environment)
    {
        if (environment.IsElevated())
        {
            environment.Dialogs.ShowError(Strings.RefuseElevated);
            return new(null, 1);
        }
        return new(await new ThemeImportFlow(environment).RunAsync(), 0);
    }

    /// The workspace to show; null when the editor should exit, after saying why where there is something to say.
    public static EditorWorkspace? Open(IReadOnlyList<string> args, EditorEnvironment environment, SynchronizationContext ui)
    {
        if (environment.IsElevated())
        {
            environment.Dialogs.ShowError(Strings.RefuseElevated);
            return null;
        }

        var target = EditorArguments.Resolve(args, environment.Locator, environment.ConfigFile);
        if (target.Folder is null)
        {
            environment.Dialogs.ShowError(Strings.ThemeNotFound(target.Error!));
            return null;
        }

        return EditorWorkspace.Open(target.Folder, environment, ui);
    }
}
