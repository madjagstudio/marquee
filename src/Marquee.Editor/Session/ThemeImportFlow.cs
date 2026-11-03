using Marquee.Editor.Model;
using Marquee.Editor.Resources;

namespace Marquee.Editor.Session;

/// Keeps the validated extraction alive across naming prompts. Call on the UI thread: only preparation,
/// installation and disposal run on workers; every dialog resumes on the caller's UI context.
public sealed class ThemeImportFlow(EditorEnvironment environment)
{
    bool _busy;

    internal Func<ThemeImport, string, string, bool, string> Install { get; set; } =
        (prepared, root, name, replace) => prepared.Install(root, name, replace);

    public async Task<string?> RunAsync()
    {
        if (_busy) return null;
        _busy = true;
        ThemeImport? prepared = null;
        try
        {
            if (environment.IsElevated()) throw new ThemeSharingException(ThemeSharingFailure.Elevated);
            if (environment.Dialogs.PickThemeImportFile() is not { } zip) return null;
            prepared = await Task.Run(() => ThemeImport.Prepare(zip, environment.ThemeValidator, environment.IsElevated));
            if (prepared.Report.Issues.Count > 0) environment.Dialogs.ShowThemeReport(prepared.Report);
            if (prepared.Report.Errors > 0) return null;

            var name = prepared.SuggestedName;
            var prompt = ThemeImport.NameProblem(name) is not null || Existing(name) is not null;
            string? blockedName = null;
            while (true)
            {
                var replace = false;
                if (prompt)
                {
                    var offered = name.Trim();
                    var existing = Existing(offered);
                    var replaceable = existing is not null && Directory.Exists(existing)
                        && !File.GetAttributes(existing).HasFlag(FileAttributes.ReparsePoint)
                        && !SameName(offered, blockedName);
                    string? Problem(string candidate)
                    {
                        if (ThemeImport.NameProblem(candidate) is { } failure)
                            return ThemeSharingMessages.Describe(new ThemeSharingException(failure));
                        if (SameName(candidate, blockedName)) return Strings.ThemeImportNameBlocked;
                        var clash = Existing(candidate);
                        if (clash is null || SameName(candidate, offered) && replaceable) return null;
                        return Strings.ThemeImportNameExists;
                    }

                    var choice = environment.Dialogs.AskThemeImportName(offered, existing is not null, Problem);
                    if (choice is null) return null;
                    name = choice.Name.Trim();
                    // A replacement applies only to the existing name shown in this prompt. A renamed target
                    // gets its own conflict prompt, even if a caller returns Replace for that different name.
                    replace = choice.Replace && replaceable && SameName(name, offered) && Problem(name) is null;
                    if (ThemeImport.NameProblem(name) is not null || SameName(name, blockedName))
                    {
                        prompt = true;
                        continue;
                    }
                }

                try
                {
                    var installed = await Task.Run(() => Install(prepared, environment.UserThemes, name, replace));
                    if (prepared.RetainedBackupPath is { } backup)
                        environment.Dialogs.ShowInfo(ThemeSharingMessages.RetainedBackup(backup));
                    return installed;
                }
                catch (ThemeSharingException error) when (error.Failure == ThemeSharingFailure.AlreadyExists)
                {
                    prompt = true;
                }
                catch (ThemeSharingException error) when (error.Failure == ThemeSharingFailure.InUse)
                {
                    environment.Dialogs.ShowError(ThemeSharingMessages.ImportNameBlocked(error.Detail));
                    blockedName = name;
                    prompt = true;
                }
                catch (ThemeSharingException error) when (error.Failure == ThemeSharingFailure.InvalidTheme && prepared.Report.Errors > 0)
                {
                    environment.Dialogs.ShowThemeReport(prepared.Report);
                    return null;
                }
            }
        }
        catch (ThemeSharingException error)
        {
            // AccessDenied and TemporarilyLocked deliberately end this attempt without blocking the name.
            // Retrying means invoking import again after the permission or file-lock problem is resolved.
            environment.Dialogs.ShowError(ThemeSharingMessages.Describe(error));
            return null;
        }
        catch (Exception error)
        {
            environment.Dialogs.ShowError(ThemeSharingMessages.Describe(
                ThemeImport.FileFailure(error, environment.UserThemes)));
            return null;
        }
        finally
        {
            try { if (prepared is not null) await Task.Run(prepared.Dispose); }
            finally { _busy = false; }
        }
    }

    string? Existing(string name)
    {
        if (ThemeImport.NameProblem(name) is not null || !Directory.Exists(environment.UserThemes)) return null;
        return Directory.EnumerateFileSystemEntries(environment.UserThemes)
            .FirstOrDefault(path => SameName(Path.GetFileName(path), name));
    }

    static bool SameName(string left, string? right) =>
        right is not null && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}
